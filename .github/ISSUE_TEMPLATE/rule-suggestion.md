---
name: Rule suggestion or correction
about: A pattern the packs should catch — or one that fired on prose that was fine
title: ''
labels: rule
assignees: ''
---

<!--
  Two kinds of report belong here, and both are welcome:
    (a) a pattern that should be flagged and isn't
    (b) a rule that flagged prose you're happy with

  (b) is the most valuable report this project can get. A tool that nags about good writing
  gets its highlights switched off and then gets closed, so a false positive is a serious
  bug, not a nitpick. Thirteen rules currently ship with thresholds the calibration corpus
  couldn't settle — they are listed in the README — and they are waiting on exactly this.
-->

**Which is this?**

- [ ] A pattern that should be flagged but isn't
- [ ] A rule that fired on prose that was fine (false positive)
- [ ] A rule's explanation, `whenItsFine` or suggested fixes are wrong or unhelpful

**Existing rule id, if this is about one:** <!-- e.g. fic.dialogue-beats-stock — shown
under the rule name in the Rule tab -->

---

## The pattern

<!-- Describe it in plain words. "Body parts doing things on their own — her heart
     hammered, his breath caught." A regex is welcome but not remotely required. -->

## Text that SHOULD match

```text

```

<!-- Real examples beat invented ones. Two or three is plenty. -->

## Text that should NOT match — near misses

```text

```

<!--
  This is the half that people skip and it is the half that decides whether a rule is
  usable. What looks like the pattern but is legitimate? What would a good writer do on
  purpose that this must leave alone?

  These become tests/fixtures/rules/<rule-id>/must-not-match.txt more or less verbatim.
-->

## When is it fine?

<!--
  Every rule in this project ships a mandatory `whenItsFine` note, and the loader rejects a
  blank one. If a pattern is never acceptable in any context, it's usually a sign the rule
  is drawn too broadly — or that it's a genre convention about to be flagged as a defect.

  For a false-positive report: this is where you say why your passage was right.
-->

## How often is too often?

<!--
  Rules gate on DENSITY, not presence — occurrences per 1,000 words. One em-dash is
  punctuation; nine per thousand words is a tell.

  Roughly how often does this have to appear before it reads as a tic rather than a choice?
  A guess is fine; thresholds get measured against a corpus before anything ships.
-->

## For a false positive, please add

- **The passage, verbatim:** <!-- quoted above is fine -->
- **Roughly how long was the document?** <!-- word count. Density is per 1,000 words, so
  the same passage in a 500-word scene and a 5,000-word chapter are different reports. -->
- **Genre:** <!-- Romance, thriller and mystery are absent from every corpus available, so
  reports from those genres carry extra weight. -->
- **Was the prose entirely your own, or AI-assisted?** <!-- Both are useful and neither is
  a wrong answer — it just changes what the report tells us. -->

## Where did the pattern come from?

<!-- Optional. Your own reading, a published list, a paper? If word lists or patterns come
     from an outside source, say which so it can be credited in NOTICE. -->
