#!/usr/bin/env python3
"""Corpus acquisition for threshold calibration (SPEC §15).

Builds three classes of chapter-length prose in a gitignored cache:

  human/   pre-1930 fiction from Project Gutenberg (42 works, 28 authors)
  modern/  post-1999 CC-licensed fiction, professionally edited (docs/corpus-sources.md)
  ai/      unedited LLM narratives from the StoryScope dataset (5 models)

The two human tiers are kept SEPARATE, not merged. The era split is itself a
finding: a rule whose density is the same in 1880 and 2010 is register-neutral,
and one that moves is not, and only the modern tier can set a gate for the
second kind.

No corpus is ever committed. What gets committed is the manifests (the input
lists) and corpus-lock.json (derived sha256, word counts and the license
actually found), which together make a run reproducible and tamper-evident.

StoryScope note: the published dataset deliberately EXCLUDES the human source
stories (Books3 copyright) and ships only AI-generated text plus metadata. This
script therefore reads the `story_*` columns and nothing else — the human
baseline comes from Gutenberg and the modern tier.

Usage:
    python3 fetch_corpus.py --all          # fetch everything (idempotent)
    python3 fetch_corpus.py --gutenberg    # historical human baseline only
    python3 fetch_corpus.py --modern       # modern human baseline only
    python3 fetch_corpus.py --storyscope   # AI positive class only
    python3 fetch_corpus.py --verify       # re-check cached hashes, fetch nothing

Manually supplied works (the `manual` section of modern_manifest.json) are not
downloadable. Put each one, under the file name its `local_file` gives, in
tools/corpus-cache/manual/, or point DESLOPIFY_MANUAL_CORPUS at the folder that
holds them. The manifest records only the file name and its sha256, never a
path on anyone's machine.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import sys
import time
from pathlib import Path

import requests

HERE = Path(__file__).resolve().parent
CACHE = HERE.parent / "corpus-cache"
HUMAN_DIR = CACHE / "human"
MODERN_DIR = CACHE / "modern"
AI_DIR = CACHE / "ai"
MANIFEST = HERE / "gutenberg_manifest.json"
MODERN_MANIFEST = HERE / "modern_manifest.json"
LOCK = HERE / "corpus-lock.json"

GUTENBERG_URL = "https://www.gutenberg.org/cache/epub/{id}/pg{id}.txt"
STORYSCOPE_PARQUET = (
    "https://huggingface.co/datasets/jjrussell10/storyscope"
    "/resolve/main/stories_test.parquet"
)
# Held-out split, so nothing here was used to fit the StoryScope taxonomy.
STORYSCOPE_LOCAL = CACHE / "stories_test.parquet"
# Where manually supplied works are looked for. See the module docstring.
MANUAL_DIR = Path(os.environ.get("DESLOPIFY_MANUAL_CORPUS") or CACHE / "manual")

# Courteous to a free service: identify ourselves, fetch serially, cache forever.
USER_AGENT = "Deslopify-Editor calibration harness (one-off corpus fetch; cached locally)"
FETCH_DELAY_SECONDS = 1.5

MODEL_COLUMNS = ["story_gpt", "story_claude", "story_deepseek", "story_kimi", "story_gemini"]
PROMPTS_SAMPLED = 60          # x 5 models = 300 AI stories, ~5k words each
SAMPLE_SEED = 20260731        # fixed: resampling must not silently change the numbers

START_MARKER = re.compile(r"\*\*\*\s*START OF (THE|THIS) PROJECT GUTENBERG EBOOK.*?\*\*\*", re.I)
END_MARKER = re.compile(r"\*\*\*\s*END OF (THE|THIS) PROJECT GUTENBERG EBOOK.*?\*\*\*", re.I)
RESIDUE = re.compile(r"project gutenberg|gutenberg\.org|www\.gutenberg|produced by|transcriber", re.I)
WORD = re.compile(r"[A-Za-z0-9À-ɏ']+")


def words(text: str) -> int:
    return len(WORD.findall(text))


def sha256(text: str) -> str:
    return hashlib.sha256(text.encode("utf-8")).hexdigest()


def strip_boilerplate(raw: str, label: str) -> str:
    """Cut Gutenberg's licence wrapper, then prove the cut worked.

    Silent failure here would poison every density in the report — legal
    boilerplate is not prose and would drag the whole corpus baseline around.
    So the residue check is an assertion, not a warning.
    """
    start = START_MARKER.search(raw)
    end = END_MARKER.search(raw, start.end() if start else 0)
    if not start:
        raise SystemExit(f"{label}: no Gutenberg START marker — refusing to guess where the text begins")
    body = raw[start.end(): end.start() if end else len(raw)]

    # A handful of works carry a transcriber's note or a licence echo inside the
    # markers. Drop those lines individually rather than trusting the markers alone.
    kept = [line for line in body.splitlines() if not RESIDUE.search(line)]
    cleaned = "\n".join(kept).strip()

    if RESIDUE.search(cleaned):
        raise SystemExit(f"{label}: boilerplate survived stripping — fix before trusting any density")
    if words(cleaned) < 5000:
        raise SystemExit(f"{label}: only {words(cleaned)} words after stripping — markers likely mismatched")
    return cleaned


def fetch_gutenberg(verify_only: bool) -> list[dict]:
    HUMAN_DIR.mkdir(parents=True, exist_ok=True)
    manifest = json.loads(MANIFEST.read_text())["works"]
    session = requests.Session()
    session.headers["User-Agent"] = USER_AGENT
    records, fetched = [], 0

    for i, work in enumerate(manifest, 1):
        gid = work["id"]
        dest = HUMAN_DIR / f"pg{gid}.txt"

        if not dest.exists():
            if verify_only:
                raise SystemExit(f"--verify: {dest.name} is missing; run --gutenberg first")
            if fetched:
                time.sleep(FETCH_DELAY_SECONDS)
            print(f"  [{i:2d}/{len(manifest)}] fetching {gid} — {work['title']}", flush=True)
            response = session.get(GUTENBERG_URL.format(id=gid), timeout=90)
            response.raise_for_status()
            response.encoding = response.apparent_encoding or "utf-8"
            dest.write_text(strip_boilerplate(response.text, f"pg{gid}"), encoding="utf-8")
            fetched += 1
        else:
            print(f"  [{i:2d}/{len(manifest)}] cached   {gid} — {work['title']}", flush=True)

        text = dest.read_text(encoding="utf-8")
        records.append({**work, "words": words(text), "sha256": sha256(text)})

    return records


# ---------------------------------------------------------------- modern tier

CC_URL = re.compile(r"creativecommons\.org/licenses/([a-z-]+)/([0-9.]+)(?:/([a-z]{2}))?", re.I)
CC_PHRASE = re.compile(
    r"Attribution[-\s](?:Non[Cc]ommercial|NonCommercial)?[-\s]?"
    r"(?:Share\s?Alike|ShareAlike|No\s?Deriv\w*)?[^\n.]{0,20}?([0-9]\.[0-9])",
    re.I)
SCRIPT_STYLE = re.compile(r"<(script|style)\b.*?</\1>", re.I | re.S)


def normalize_license(text: str) -> tuple[str | None, list[str]]:
    """(primary, all) CC license strings a page or file actually carries.

    Recorded rather than assumed: docs/corpus-sources.md was compiled on
    2026-07-31 and authors do change terms. A work whose license cannot be found
    is skipped, never fetched on the strength of a stale note.

    Several works cite more than one license — Down and Out carries both BY-NC-SA
    1.0 and the old BY-ND-NC 1.0, and Someone Comes to Town cites the retired
    Developing Nations license alongside its actual BY-NC-ND 2.0. Taking the
    first regex hit would record whichever happened to appear earlier, so the
    standard `by-*` grant wins and everything found is kept for the record.
    """
    found: list[str] = []
    for code, version, port in CC_URL.findall(text):
        label = f"CC {code.upper()} {version}" + (f" {port.upper()}" if port else "")
        if label not in found:
            found.append(label)
    if "creative commons" in text.lower():
        phrase = CC_PHRASE.search(text)
        if phrase:
            label = f"CC {' '.join(phrase.group(0).split())} (prose)"
            if label not in found:
                found.append(label)

    if not found:
        return None, []
    standard = [f for f in found if f.startswith("CC BY")]
    return (standard[0] if standard else found[0]), found


def get_verified(session: requests.Session, url: str, timeout: int) -> requests.Response:
    """GET with certificate verification, falling back to the OS trust store.

    Some of these sites (antipope.org) serve an incomplete certificate chain:
    curl validates them against the macOS keychain, Python's bundled `certifi`
    cannot find the missing intermediate and refuses. The fallback shells out to
    curl WITHOUT `-k`, so the certificate is still fully verified — just against
    a different, equally real trust store. Verification is never disabled; a work
    whose certificate genuinely fails both stores is skipped and reported.
    """
    try:
        return session.get(url, timeout=timeout)
    except requests.exceptions.SSLError:
        import subprocess

        result = subprocess.run(
            ["curl", "-sSL", "--max-time", str(timeout), "-H", f"User-Agent: {USER_AGENT}", url],
            capture_output=True, check=True)
        response = requests.Response()
        response.status_code = 200
        response._content = result.stdout
        response.url = url
        response.encoding = "utf-8"
        print("      (chain incomplete for certifi; verified via OS trust store instead)", flush=True)
        return response


BLOCK_TAGS = ("p", "div", "h1", "h2", "h3", "h4", "blockquote", "li")


def html_to_text(raw: str) -> str:
    """Block-aware HTML → text. Paragraph structure must survive.

    Several rules are paragraph-scoped (fic.paragraph-punch counts paragraphs
    ending on a short sentence), so flattening the markup to a single line would
    silently zero them out.

    Only LEAF blocks contribute. A <div> wrapping <p> elements also yields its
    children's text from text_content(), so counting both emits the whole book
    twice — which is exactly what MOBI's nested markup does. The flat <p> markup
    the fetched HTML sources happen to use hid this until a MOBI was extracted;
    the fix leaves those sources byte-identical.
    """
    from lxml import html as lxml_html

    cleaned = SCRIPT_STYLE.sub(" ", raw)
    tree = lxml_html.fromstring(cleaned)
    for bad in tree.xpath("//script|//style|//nav|//header|//footer"):
        bad.getparent().remove(bad)

    blocks: list[str] = []
    for node in tree.iter(*BLOCK_TAGS):
        if any(child.tag in BLOCK_TAGS for child in node.iterdescendants()):
            continue
        text = node.text_content().strip()
        if text:
            blocks.append(" ".join(text.split()))
    if not blocks:
        blocks = [" ".join(tree.text_content().split())]

    deduped = [b for i, b in enumerate(blocks) if i == 0 or b != blocks[i - 1]]
    return "\n\n".join(deduped)


def _palmdoc_decompress(data: bytes) -> bytes:
    out = bytearray()
    i, n = 0, len(data)
    while i < n:
        b = data[i]; i += 1
        if b == 0:
            out.append(0)
        elif b <= 8:
            out.extend(data[i:i + b]); i += b
        elif b <= 0x7F:
            out.append(b)
        elif b <= 0xBF:
            if i >= n:
                break
            value = ((b << 8) | data[i]) & 0x3FFF; i += 1
            distance, length = value >> 3, (value & 7) + 3
            if distance == 0 or distance > len(out):
                break
            for _ in range(length):
                out.append(out[-distance])
        else:
            out.append(0x20); out.append(b ^ 0x80)
    return bytes(out)


def _trailing_size(flags: int, data: bytes) -> int:
    def varint_backwards(end: int) -> int:
        value, shift = 0, 0
        for pos in range(end - 1, max(end - 5, -1), -1):
            byte = data[pos]
            value |= (byte & 0x7F) << shift
            shift += 7
            if byte & 0x80:
                break
        return value

    size, test = 0, flags >> 1
    while test:
        if test & 1:
            size += varint_backwards(len(data) - size)
        test >>= 1
    if flags & 1:
        size += (data[len(data) - size - 1] & 0x3) + 1
    return size


def mobi_to_text(payload: bytes) -> str:
    """MOBI → text. HTML compressed with PalmDOC LZ77 inside a Palm database.

    Reading the MOBI directly rather than a converted intermediate keeps
    punctuation untouched, which is the whole reason the format matters here.
    """
    import struct

    count = struct.unpack_from(">H", payload, 76)[0]
    offsets = [struct.unpack_from(">I", payload, 78 + 8 * i)[0] for i in range(count)]
    offsets.append(len(payload))

    record0 = payload[offsets[0]:offsets[1]]
    compression, _, text_length, text_records = struct.unpack_from(">HHIH", record0, 0)

    extra_flags, encoding = 0, 1252
    if record0[16:20] == b"MOBI":
        header_length = struct.unpack_from(">I", record0, 0x14)[0]
        encoding = struct.unpack_from(">I", record0, 28)[0]
        # 0xF2 is an offset into RECORD 0, not into the MOBI header at byte 16.
        if header_length >= 0xE4 and len(record0) >= 0xF4:
            extra_flags = struct.unpack_from(">H", record0, 0xF2)[0]

    parts = []
    for i in range(1, text_records + 1):
        chunk = payload[offsets[i]:offsets[i + 1]]
        if extra_flags:
            chunk = chunk[:len(chunk) - _trailing_size(extra_flags, chunk)]
        parts.append(_palmdoc_decompress(chunk) if compression == 2 else chunk)

    html = b"".join(parts)[:text_length].decode(
        "utf-8" if encoding == 65001 else "cp1252", "replace")
    return html_to_text(html)


def strip_matter(text: str, start_marker: str | None, end_marker: str | None, label: str) -> str:
    """Cut front and back matter by exact block markers.

    Book files carry more than the book: a copyright page, the CC licence itself
    (legal prose), acknowledgements, an appendix of bare terms and numbers, and —
    in Warbreaker's case — sample chapters of three OTHER novels, 40k words that
    would otherwise be measured as this author's craft. Markers are asserted so a
    reissue that renames a heading fails loudly instead of silently admitting ads.
    """
    blocks = text.split("\n\n")
    start = 0
    end = len(blocks)

    if start_marker:
        matches = [i for i, b in enumerate(blocks) if b.strip() == start_marker]
        if not matches:
            raise SystemExit(f"{label}: start marker {start_marker!r} not found")
        start = matches[0]
    if end_marker:
        matches = [i for i, b in enumerate(blocks) if b.strip() == end_marker and i > start]
        if not matches:
            raise SystemExit(f"{label}: end marker {end_marker!r} not found")
        end = matches[0]

    return "\n\n".join(blocks[start:end]).strip()


def docx_to_text(payload: bytes) -> str:
    """.docx is a zip of XML — no dependency needed, and no PDF-style artifacts."""
    import io
    import zipfile
    from xml.etree import ElementTree

    ns = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
    with zipfile.ZipFile(io.BytesIO(payload)) as archive:
        xml = archive.read("word/document.xml")
    root = ElementTree.fromstring(xml)
    paragraphs = []
    for para in root.iter(f"{ns}p"):
        text = "".join(node.text or "" for node in para.iter(f"{ns}t"))
        if text.strip():
            paragraphs.append(" ".join(text.split()))
    return "\n\n".join(paragraphs)


def epub_to_text(payload: bytes) -> str:
    """.epub is a zip of XHTML — same reasoning as .docx."""
    import io
    import zipfile

    parts = []
    with zipfile.ZipFile(io.BytesIO(payload)) as archive:
        for name in sorted(archive.namelist()):
            if name.lower().endswith((".xhtml", ".html", ".htm")):
                parts.append(html_to_text(archive.read(name).decode("utf-8", "replace")))
    return "\n\n".join(p for p in parts if p.strip())


def rtf_to_text(raw: str) -> str:
    body = re.sub(r"\\par[d]?\b", "\n\n", raw)
    body = re.sub(r"\{\\\*.*?\}", " ", body, flags=re.S)
    body = re.sub(r"\\[a-z]+-?[0-9]*\s?", " ", body)
    body = body.replace("{", " ").replace("}", " ")
    return "\n\n".join(" ".join(p.split()) for p in body.split("\n\n") if p.strip())


def extract(fmt: str, response: requests.Response) -> str:
    if fmt == "txt":
        return response.text
    if fmt == "html":
        return html_to_text(response.text)
    if fmt == "docx":
        return docx_to_text(response.content)
    if fmt == "epub":
        return epub_to_text(response.content)
    if fmt == "rtf":
        return rtf_to_text(response.text)
    # PDF is deliberately unsupported: extraction normalises dashes and quotes,
    # drops ligatures and soft hyphens, and bleeds running heads into the prose.
    # gen.em-dash-density is the reason this corpus exists; a threshold derived
    # from extracted PDF would measure the extractor.
    raise SystemExit(f"unsupported format '{fmt}' (PDF is excluded by policy)")


def load_manual(verify_only: bool) -> tuple[list[dict], list[dict]]:
    """Read locally-supplied works. Nothing is downloaded.

    A manual source breaks the property that `fetch_corpus.py --all` reproduces
    the corpus on another machine, so it is kept in its own manifest section, is
    never attempted as a download, and is reported as manually supplied every
    run. The reproducibility guarantee is allowed to be partial — it is not
    allowed to be quietly untrue.
    """
    MODERN_DIR.mkdir(parents=True, exist_ok=True)
    entries = json.loads(MODERN_MANIFEST.read_text()).get("manual", [])
    records: list[dict] = []
    missing: list[dict] = []

    for work in entries:
        dest = MODERN_DIR / f"{work['id']}.txt"
        source = MANUAL_DIR / work["local_file"]

        if dest.exists():
            text = dest.read_text(encoding="utf-8")
            print(f"  cached   {work['title']} — manually supplied", flush=True)
        elif verify_only:
            raise SystemExit(f"--verify: {dest.name} is missing; run --modern first")
        elif not source.exists():
            missing.append(work)
            print(f"  MISSING  {work['title']} — expected at {source}", flush=True)
            continue
        else:
            payload = source.read_bytes()
            supplied_sha = hashlib.sha256(payload).hexdigest()
            expected = work.get("source_sha256")
            if expected and expected != supplied_sha:
                missing.append({**work, "reason": f"source file sha256 {supplied_sha} != manifest {expected}"})
                print(f"  MISMATCH {work['title']} — source file is not the one recorded", flush=True)
                continue

            text = mobi_to_text(payload) if work["format"] == "mobi" else extract_local(work, payload)
            text = strip_matter(text, work.get("body_start_marker"),
                                work.get("body_end_marker"), work["id"])
            text = text.replace("\r\n", "\n").replace("\r", "\n")
            dest.write_text(text, encoding="utf-8")
            print(f"  supplied {work['title']} — {words(text):,} words "
                  f"(front/back matter stripped), source sha {supplied_sha[:12]}…", flush=True)

        # A manual source's licence cannot be re-verified from a live page, so it is
        # recorded as declared in the manifest and labelled as such — never presented
        # alongside the fetched works as though it had been checked the same way.
        records.append({
            **work,
            "words": words(text),
            "sha256": sha256(text),
            "license_as_found": work.get("license", "(declared in manifest)"),
            "license_source": "manifest (manually supplied source, not re-verified online)",
        })

    return records, missing


def extract_local(work: dict, payload: bytes) -> str:
    if work["format"] == "docx":
        return docx_to_text(payload)
    if work["format"] == "epub":
        return epub_to_text(payload)
    if work["format"] in ("txt", "html"):
        decoded = payload.decode("utf-8", "replace")
        return html_to_text(decoded) if work["format"] == "html" else decoded
    raise SystemExit(f"{work['id']}: unsupported manual format {work['format']!r}")


def fetch_modern(verify_only: bool) -> tuple[list[dict], list[dict]]:
    """Returns (records, skipped). Never substitutes one work for another."""
    MODERN_DIR.mkdir(parents=True, exist_ok=True)
    manifest = json.loads(MODERN_MANIFEST.read_text())
    works = manifest["works"]
    session = requests.Session()
    session.headers["User-Agent"] = USER_AGENT
    records: list[dict] = []
    skipped: list[dict] = []
    fetched = 0

    for i, work in enumerate(works, 1):
        dest = MODERN_DIR / f"{work['id']}.txt"
        meta_path = MODERN_DIR / f"{work['id']}.license"

        if dest.exists() and meta_path.exists():
            print(f"  [{i:2d}/{len(works)}] cached   {work['title']}", flush=True)
            text = dest.read_text(encoding="utf-8")
            records.append({**work, "words": words(text), "sha256": sha256(text),
                            **json.loads(meta_path.read_text())})
            continue

        if verify_only:
            raise SystemExit(f"--verify: {dest.name} is missing; run --modern first")
        if fetched:
            time.sleep(FETCH_DELAY_SECONDS)
        print(f"  [{i:2d}/{len(works)}] fetching {work['title']}", flush=True)

        try:
            response = get_verified(session, work["text_url"], timeout=180)
            response.raise_for_status()
            if work["format"] in ("txt", "html", "rtf"):
                response.encoding = response.apparent_encoding or "utf-8"
            body = extract(work["format"], response)
        except SystemExit:
            raise
        except Exception as error:
            skipped.append({**work, "reason": f"fetch failed: {error}"})
            print(f"      SKIP — fetch failed: {error}", flush=True)
            continue
        fetched += 1

        # License check, in order of authority: the page that offers the work,
        # then the artifact itself (Doctorow's texts carry the license in their
        # own front matter while the download page no longer states it).
        license_found, license_source, license_all = None, None, []
        if work["source_page"] != work["text_url"]:
            try:
                page = get_verified(session, work["source_page"], timeout=90)
                page.encoding = page.apparent_encoding or "utf-8"
                license_found, license_all = normalize_license(page.text)
                license_source = "source page"
            except Exception:
                pass
        if not license_found:
            probe = response.text if work["format"] in ("txt", "html", "rtf") else body[:200_000]
            license_found, license_all = normalize_license(probe)
            license_source = "work front matter"

        if not license_found:
            skipped.append({**work, "reason": "no Creative Commons license found on the source "
                                              "page or in the work itself"})
            print("      SKIP — no CC license found (not assuming the source list is current)",
                  flush=True)
            continue

        # Normalise line endings BEFORE hashing. Several sources ship CRLF, and Python's
        # read_text() applies universal-newline translation, so a CRLF file would hash one
        # way when written and another way when read back — making --verify fail against an
        # untouched cache. Densities are unaffected (the segmenter treats \r as whitespace);
        # reproducibility is not.
        body = body.replace("\r\n", "\n").replace("\r", "\n")

        if words(body) < 5_000:
            skipped.append({**work, "reason": f"only {words(body)} words after extraction"})
            print(f"      SKIP — only {words(body)} words extracted", flush=True)
            continue

        dest.write_text(body, encoding="utf-8")
        meta = {"license_as_found": license_found, "license_source": license_source,
                "licenses_seen": license_all}
        meta_path.write_text(json.dumps(meta))
        print(f"      {words(body):,} words · {license_found} (from {license_source})", flush=True)
        records.append({**work, "words": words(body), "sha256": sha256(body), **meta})

    return records, skipped


def fetch_storyscope(verify_only: bool) -> list[dict]:
    import pandas as pd

    AI_DIR.mkdir(parents=True, exist_ok=True)

    if not STORYSCOPE_LOCAL.exists():
        if verify_only:
            raise SystemExit("--verify: stories_test.parquet is missing; run --storyscope first")
        print(f"  downloading {STORYSCOPE_PARQUET}", flush=True)
        with requests.get(STORYSCOPE_PARQUET, stream=True, timeout=600,
                          headers={"User-Agent": USER_AGENT}) as response:
            response.raise_for_status()
            with STORYSCOPE_LOCAL.open("wb") as handle:
                for chunk in response.iter_content(chunk_size=1 << 20):
                    handle.write(chunk)
        print(f"  downloaded {STORYSCOPE_LOCAL.stat().st_size / 1e6:.0f} MB", flush=True)

    frame = pd.read_parquet(STORYSCOPE_LOCAL)
    missing = [c for c in MODEL_COLUMNS if c not in frame.columns]
    if missing:
        raise SystemExit(f"StoryScope schema changed — missing columns: {missing}")

    # Stratified by construction: every sampled prompt contributes one story per
    # model, so no single model's habits can dominate the calibration.
    sample = frame.sample(n=min(PROMPTS_SAMPLED, len(frame)), random_state=SAMPLE_SEED)
    records = []

    for _, row in sample.iterrows():
        for column in MODEL_COLUMNS:
            story = row[column]
            if not isinstance(story, str) or words(story) < 500:
                continue
            model = column.removeprefix("story_")
            dest = AI_DIR / f"{model}_{int(row['prompt_id'])}.txt"
            dest.write_text(story, encoding="utf-8")
            records.append({
                "model": model,
                "prompt_id": int(row["prompt_id"]),
                "words": words(story),
                "sha256": sha256(story),
            })

    return records


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--gutenberg", action="store_true")
    parser.add_argument("--modern", action="store_true")
    parser.add_argument("--storyscope", action="store_true")
    parser.add_argument("--all", action="store_true")
    parser.add_argument("--verify", action="store_true", help="re-hash the cache, fetch nothing")
    args = parser.parse_args()

    do_human = args.all or args.gutenberg or args.verify
    do_modern = args.all or args.modern or args.verify
    do_ai = args.all or args.storyscope or args.verify
    if not (do_human or do_modern or do_ai):
        parser.error("pick one of --all / --gutenberg / --modern / --storyscope / --verify")

    lock = json.loads(LOCK.read_text()) if LOCK.exists() else {}

    if do_human:
        print("Project Gutenberg (human baseline)")
        human = fetch_gutenberg(args.verify)
        lock["human"] = human
        print(f"  {len(human)} works, {sum(w['words'] for w in human):,} words, "
              f"{len({w['author'] for w in human})} authors, "
              f"{min(w['year'] for w in human)}–{max(w['year'] for w in human)}")

    if do_modern:
        print("\nModern human fiction (CC, professionally edited)")
        modern, skipped = fetch_modern(args.verify)
        manual, missing_manual = load_manual(args.verify)
        modern = modern + manual
        lock["modern"] = modern
        by_author: dict[str, int] = {}
        for w in modern:
            by_author[w["author_key"]] = by_author.get(w["author_key"], 0) + w["words"]
        print(f"  {len(modern)} works, {sum(w['words'] for w in modern):,} words, "
              f"{len(by_author)} authors, "
              f"{min((w['year'] for w in modern), default=0)}–{max((w['year'] for w in modern), default=0)}")
        for author, count in sorted(by_author.items(), key=lambda kv: -kv[1]):
            print(f"    {author:16s} {count:>9,} words")
        licenses = sorted({w["license_as_found"] for w in modern})
        print(f"  licenses found: {licenses}")

        if manual:
            print(f"\n  MANUALLY SUPPLIED ({len(manual)}) — NOT reproducible by fetch alone:")
            for w in manual:
                print(f"    {w['title']} ({w['author']}) — {MANUAL_DIR / w['local_file']}")
                if w.get("draft_provenance"):
                    print(f"       provenance: {w['draft_provenance']}")
                if w.get("excluded_from"):
                    print(f"       excluded from: {', '.join(w['excluded_from'])}")
            print("    NOTE: `fetch_corpus.py --all` reproduces every OTHER source, but not")
            print("    these. Another machine needs the file(s) above to rebuild this corpus.")

        if missing_manual:
            print(f"\n  MANUAL SOURCES UNAVAILABLE ({len(missing_manual)}):")
            for w in missing_manual:
                print(f"    {w['title']} — {w.get('reason', f'file not present at {MANUAL_DIR / w["local_file"]}')}")

        if skipped:
            print(f"\n  SKIPPED ({len(skipped)}) — reported, never substituted:")
            for w in skipped:
                print(f"    {w['title']} ({w['author']}) — {w['reason']}")

        unavailable = json.loads(MODERN_MANIFEST.read_text()).get("unavailable", [])
        if unavailable:
            print(f"\n  MANUAL DOWNLOAD NEEDED ({len(unavailable)}) — not fetchable in an "
                  f"allowed format (PDF is excluded by policy):")
            for w in unavailable:
                print(f"    {w['title']} ({w['author']})")
                print(f"       {w['source_page']}")
                print(f"       why:  {w['why']}")
                print(f"       cost: {w['cost']}")

    if do_ai:
        print("\nStoryScope (AI positive class)")
        ai = fetch_storyscope(args.verify)
        lock["ai"] = ai
        by_model = {m: sum(1 for r in ai if r["model"] == m) for m in sorted({r["model"] for r in ai})}
        print(f"  {len(ai)} stories, {sum(r['words'] for r in ai):,} words, by model: {by_model}")

    if args.verify:
        previous = json.loads(LOCK.read_text()) if LOCK.exists() else {}
        drift = [
            f"{side}: {len(changed)} file(s) changed"
            for side in ("human", "modern", "ai")
            if (changed := [
                new for new, old in zip(lock.get(side, []), previous.get(side, []))
                if new["sha256"] != old["sha256"]
            ])
        ]
        if drift:
            raise SystemExit("VERIFY FAILED — " + "; ".join(drift))
        print("VERIFY OK — every cached file matches corpus-lock.json")
        return

    LOCK.write_text(json.dumps(lock, indent=2, ensure_ascii=False) + "\n")
    print(f"\nWrote {LOCK.relative_to(HERE.parent.parent)}")
    print(f"Cache: {CACHE} (gitignored, never committed)")


if __name__ == "__main__":
    sys.exit(main())
