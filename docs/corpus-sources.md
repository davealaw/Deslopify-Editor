# Modern human-fiction corpus — vetted source list

Candidate sources for re-deriving the 18 **provisional** rules in `docs/calibration.md`,
which currently rest on pre-1930 Gutenberg text.

## Why this list is curated rather than exhaustive

A calibration corpus defines what "normal human prose" means to the tool. If it contains
unedited work, the gates learn unedited habits and the tool stops flagging things a
professional editor would have cut. Aggregate CC lists (Goodreads, Feedbooks) mix
professionally edited novels with self-published work indiscriminately, so they are not
usable as-is.

**Inclusion criteria — all four must hold:**

1. **Editorial gatekeeping.** Published by a major house or a small press with a
   demonstrable editorial reputation. Self-published work is excluded regardless of
   quality, because the vetting cannot be verified at corpus scale.
2. **Independent quality signal.** Award, award shortlisting, or substantial professional
   review coverage — corroborating the gatekeeping rather than relying on it alone.
3. **Pre-2022 publication.** Guarantees human authorship. This is the strongest
   provenance guarantee available and the main reason to prefer these over recent work.
4. **Creative Commons licensed** by the author or publisher, with full text available for
   download.

**Licensing must be re-verified at fetch time.** Licenses listed below were correct when
compiled (2026-07-31) but authors do change terms. `fetch_corpus.py` should record the
license string it actually finds, and skip anything that no longer carries a CC license.
As with the other corpora: fetch locally, gitignore the text, commit only statistics.

---

## Tier 1 — major-house published, award-recognised

| Work | Author | Publisher / year | Register | Quality signal |
|---|---|---|---|---|
| **Warbreaker** | Brandon Sanderson | Tor, 2009 | Commercial epic fantasy | Bestselling author; the single closest match to commercial genre register in this list |
| Blindsight | Peter Watts | Tor, 2006 | Hard SF | Hugo nominee |
| Starfish / Maelstrom / Behemoth | Peter Watts | Tor, 1999–2004 | Hard SF | Rifters trilogy; author's breakout work |
| Accelerando | Charles Stross | Ace/Orbit, 2005 | SF | Locus Award winner; Hugo nominee |
| Down and Out in the Magic Kingdom | Cory Doctorow | Tor, 2003 | SF | Locus Award, Best First Novel |
| Little Brother | Cory Doctorow | Tor, 2008 | YA technothriller | NYT bestseller; Prometheus Award; Hugo nominee |
| Homeland | Cory Doctorow | Tor, 2013 | YA technothriller | Prometheus Award |
| Makers / For the Win / Pirate Cinema / Walkaway | Cory Doctorow | Tor, 2009–2017 | SF | Established author, major house |
| Eastern Standard Tribe · Someone Comes to Town… | Cory Doctorow | Tor, 2004–2005 | SF | " |
| The Rapture of the Nerds | Doctorow & Stross | Tor, 2012 | SF | " |
| Ware tetralogy (Software · Wetware · Freeware · Realware) | Rudy Rucker | Avon/Eos, 1982–2000 | SF | *Software* and *Wetware* both won the Philip K. Dick Award |
| Postsingular | Rudy Rucker | Tor, 2007 | SF | Major house |
| Ventus | Karl Schroeder | Tor, 2000 | SF | Major house |
| The Prize in the Game | Jo Walton | Tor, 2002 | Mythic fantasy | Author later won Hugo + Nebula (*Among Others*) |
| **Nevada** | Imogen Binnie | Topside 2013; reissued FSG 2022 | Contemporary literary, first person | The FSG reissue is the quality signal; important modern literary voice |
| Q · 54 · Manituana | Luther Blissett / Wu Ming | Einaudi; Harcourt/Verso (Eng.) | Historical literary | Major European literary novels — **but see translation caveat** |

## Tier 2 — respected small press (Small Beer Press, CC BY-NC-SA 3.0)

Short fiction rather than novels, but professionally edited and strongly awarded. Adds a
contemporary *literary* register the novel list lacks.

| Work | Author | Year | Quality signal |
|---|---|---|---|
| Stranger Things Happen | Kelly Link | 2001 | Salon/Village Voice best-of-year; author later a Pulitzer finalist and MacArthur Fellow |
| Mothers and Other Monsters | Maureen McHugh | 2005 | Story Prize finalist; author a Hugo and Tiptree winner |
| The Baum Plan for Financial Independence | John Kessel | 2008 | Author a Nebula winner |
| The Ant King and Other Stories | Benjamin Rosenbaum | 2008 | Small Beer editorial vetting |

---

## Excluded, and why

- **Self-published CC works** (e.g. *The Honour of the Knights*) — criterion 1 fails. No
  reflection on the books; the vetting simply can't be verified.
- **Move Under Ground** (Nick Mamatas) — Bram Stoker nominee and properly published, but
  it is deliberate Kerouac pastiche. A stylistic performance cannot define baseline
  normal prose.
- **Everyone in Silico** (Jim Munroe) — deliberately released outside the trade system;
  gatekeeping signal too weak for criterion 1.

## Exception on record: Warbreaker is a pre-copyedit draft

The only Warbreaker text Sanderson released is **draft 6 of ~8, explicitly labelled
"before copy editing."** It therefore fails criterion 1 as written. It is admitted anyway,
with restrictions, because the alternative is a corpus containing no commercial genre
fiction at all.

The justification is that copy editing is a **line-level** pass. It normalises dashes,
quotes, and house style; it does not rewrite dialogue beats, somatic emotion narration, or
paragraph rhythm. So the draft is untrustworthy for exactly the rules it must be excluded
from, and trustworthy for the rules it was fetched to inform.

- **Excluded** from all punctuation and typography rules — `gen.em-dash-density`,
  `gen.curly-artifacts`, and anything else measuring dash, quote, or ellipsis characters.
  Uncopyedited punctuation measures the author's typing, not published practice.
- **Included** for craft and narration rules — `fic.dialogue-beats-stock`,
  `fic.body-parts-acting`, `fic.emotion-narration`, `fic.paragraph-punch`,
  `fic.participial-tail`, and the lexical rules.
- **Tagged `draft-provenance`** in the manifest, and it may never be the sole basis for
  promoting a rule off provisional. One pre-copyedit draft by one author is not validation.

## Per-rule usage rules

- **Translations** (the three Wu Ming novels) must be **excluded from punctuation and
  typography rules**, `gen.em-dash-density` above all. Dash frequency in a translation
  reflects the translator's house style and Italian typographic convention, not an English
  novelist's habits. Keep them for lexical and phrase-level rules.
- **Cap per-author contribution.** Doctorow alone would otherwise be roughly a third of the
  corpus by word count and his voice would become the definition of "human." The harness
  already supports author-level handling (Austen is excluded that way).
- **Record per-source metadata** — author, publisher, year, genre, language of composition,
  license as found — so `docs/calibration.md` can state which rules rest on which subset.

## What this still does not cover

**Romance, thriller, and mystery remain absent, and no CC corpus will fix that.** CC
adoption in fiction came from one movement — tech-literate SF/fantasy authors and the
podcast-novel scene, roughly 2003–2012. Those genres give away enormous quantities of free
fiction, but as series funnels under ordinary copyright. Free is common there; CC is not.

This matters because romance and thriller are the densest legitimate users of exactly the
beats `fic.body-parts-acting`, `fic.emotion-narration`, and `fic.dialogue-beats-stock`
police. *Warbreaker* narrows the gap; it does not close it.

Those three rules should stay marked provisional even after this corpus lands, until
either the author's own manuscripts join the corpus or per-user calibration ships.
