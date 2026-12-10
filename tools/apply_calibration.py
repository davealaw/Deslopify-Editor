#!/usr/bin/env python3
"""Write the calibrated thresholds from docs/calibration-data.json into the rule packs.

Applying by script rather than by hand is the point: 45 of 51 rules change, and a
hand-edited pack would drift from the report that justifies it. Re-running this after a
fresh calibration reproduces the packs exactly.

    python3 tools/apply_calibration.py --check   # report the diff, write nothing
    python3 tools/apply_calibration.py

Group A (provenance tells) and Group B (structural analyzers) are NOT gated here — see
docs/calibration.md. Group B's internal parameters come from the sweeps and are listed
below, because a sweep recommends a parameter but cannot pick the operating point for you.
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DATA = ROOT / "docs" / "calibration-data.json"
PACKS = {"gen": ROOT / "src" / "rulepacks" / "general.json",
         "fic": ROOT / "src" / "rulepacks" / "fiction.json"}

# Structural analyzer parameters, chosen from the sweeps in docs/calibration-data.json at
# roughly a 10% human false-positive budget — the same budget the Group C gates use.
# Each comment records what the change buys, human -> AI firing rate on the corpora.
STRUCTURAL = {
    # Gutenberg put minRepeats=5 at 8.8% human firing; MODERN prose repeats sentence
    # openers far more and fires 17.3% at the same setting, well over the ~10% budget.
    # 6 brings modern to 4.6% while AI still fires 20.5% (discrimination 2.5x -> 4.5x).
    "gen.repeated-opener": {"minRepeats": 6},
    # 22.8% -> 3.7% human, 42.5% -> 8.3% AI. The density lever separates better than
    # minOccurrences, which loses all discrimination by the time it is quiet enough.
    "gen.dead-metaphor": {"minPer1000Words": 8.0},
    # maxWords=4 came from Gutenberg, where minConsecutive=4 landed at 10.3% human firing.
    # MODERN prose uses short punchy paragraph endings far more: the same setting fires on
    # 29.6% of modern chapters. minConsecutive=6 brings that back to 7.7%.
    #
    # The era gap is the real finding, not the parameter. On Victorian prose this rule
    # discriminated 4.0x; on modern prose only 1.4x (7.7% human vs 10.8% AI), because the
    # short-dramatic-ending beat is now ordinary craft rather than a tell.
    "fic.paragraph-punch": {"maxWords": 4, "minConsecutive": 6},
    # 32.8% -> 6.0% human. Note this rule does NOT discriminate (AI fires less often than
    # human at every setting); the change is purely to stop it nagging.
    "fic.echo-name": {"minOccurrences": 4},
    # Was inert: no chunk in either corpus has MATTR below 0.62, so the rule never fired.
    # At 0.68 it becomes the best-separating structural signal: 2.7% human vs 13.5% AI.
    "gen.vocab-diversity": {"minMattr": 0.68},
    # gen.sentence-uniformity is deliberately absent: the signal is INVERTED on this corpus
    # (human CV median 0.62 < AI 0.68), so no threshold improves it. Left at maxCv 0.28,
    # its quietest setting, pending modern human data.
}

KEY_ORDER = ["id", "name", "category", "severity", "matcher", "frequency", "doc", "saturationDensity"]


def reorder(rule: dict) -> dict:
    return {k: rule[k] for k in KEY_ORDER if k in rule}


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--check", action="store_true", help="print changes, write nothing")
    args = parser.parse_args()

    if not DATA.exists():
        sys.exit(f"{DATA} missing — run: dotnet run --project tools/Deslopify.Calibration -c Release")

    recs = {r["RuleId"]: r for r in json.loads(DATA.read_text())["recommendations"]}
    changes: list[str] = []

    for prefix, path in PACKS.items():
        pack = json.loads(path.read_text())

        for rule in pack["rules"]:
            rec = recs[rule["id"]]
            before = json.dumps(reorder(rule), sort_keys=True)

            if rec["Group"] == "A":
                # Never gated. The low saturation is the other half of the fix: without it
                # a single "As an AI language model" normalises to 0.33/5.0 = 0.07 and the
                # score barely twitches for the most conclusive finding the tool can make.
                rule.pop("frequency", None)
                rule["saturationDensity"] = rec["RecommendedSaturation"]

            elif rec["Group"] == "B":
                # No frequency gate on an already-thresholded signal; tune the analyzer.
                rule.pop("frequency", None)
                for key, value in STRUCTURAL.get(rule["id"], {}).items():
                    rule["matcher"].setdefault("parameters", {})[key] = value

            else:
                rule["frequency"] = {
                    "per1000Words": rec["RecommendedGate"],
                    "minCount": rec["RecommendedMinCount"],
                }
                rule["saturationDensity"] = rec["RecommendedSaturation"]

            after = json.dumps(reorder(rule), sort_keys=True)
            if before != after:
                changes.append(
                    f"  {rule['id']:32s} gate {fmt(rec.get('CurrentGate'), rec.get('CurrentMinCount'))}"
                    f" -> {fmt(rec.get('RecommendedGate'), rec.get('RecommendedMinCount'))}"
                    f"   sat {rec['CurrentSaturation']:g} -> {rec['RecommendedSaturation']:g}")

        pack["rules"] = [reorder(r) for r in pack["rules"]]

        if not args.check:
            path.write_text(json.dumps(pack, indent=2, ensure_ascii=False) + "\n")

    print(f"{len(changes)} rules changed:")
    print("\n".join(changes))
    print("\n(--check: nothing written)" if args.check else f"\nWrote {len(PACKS)} packs.")
    return 0


def fmt(gate, min_count) -> str:
    return f"{gate:g}/{min_count}" if gate is not None else "none"


if __name__ == "__main__":
    sys.exit(main())
