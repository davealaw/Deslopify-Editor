<!--
  SEED ISSUE — paste the body below into a new GitHub issue.
  Title:  Findings tab: add the group-by-rule view (SPEC §8.3)
  Labels: enhancement, ui, spec
-->

SPEC §8.3 specifies two views for the Findings tab. Only one is built.

Today the tab is a **flat list in document order**. §8.3 also asks for a **group-by-rule**
view that "doubles as the density report" — collapsing repeated findings under their rule
and showing per-rule counts in place. That is still missing, and it is recorded as open in
SPEC §15 ("Still open", item 2).

## Why the flat list isn't this

The per-row category swatch added in the §8.6 usability pass made the flat list legible,
and it is easy to mistake that for the same feature. It isn't. Grouping changes what the
list *is*:

- A flat list answers "what's next to look at?" — one row per finding, in reading order.
- A grouped list answers "**what am I doing wrong, and how often?**" — one row per rule, with
  its count, expandable to the instances.

The second question is the one a writer has after the first pass, and it is the same
question the SDI breakdown answers numerically. §8.3's phrase "doubles as the density
report" is the point: the grouped view *is* the breakdown, made clickable.

## Sketch

```
▾ Autonomous body parts            fic.body-parts-acting · narration        13
    her chest tightened                                          line 14
    Her heart hammered                                           line 41
    his breath caught                                            line 88
▸ Stock dialogue beats             fic.dialogue-beats-stock · dialogue       6
▸ Em-dash density                  gen.em-dash-density · typography          4   ⚠ provisional
```

Worth considering while designing it:

- **Sort order.** By count descending is the density report; by document order is the
  reading pass. Count-descending is probably the right default *for this view* — the flat
  list already serves document order.
- **Show the density, not just the count.** "13" is meaningless without length; "13 —
  3.2 per 1,000 words, gate 1.5" is the actual density report and connects the view to why
  the rule fired at all.
- **Below-threshold findings.** With "show below-threshold" on, a grouped row needs to say
  how many of its instances are suppressed, or the count contradicts the legend and the
  status bar.
- **Suppressed and dismissed rows.** A rule with every instance dismissed should probably
  still appear, collapsed, showing what was decided — that is a useful record on a second
  pass.
- **Document-level findings** (§4.1) score without marking the text. They are excluded from
  the category legend for exactly that reason. Decide deliberately whether they appear here;
  unlike the legend, this view is not a key to the highlight layer, so including them may be
  right.

## Constraints that already exist

- **The Findings list and the highlights are one dataset in two views**, and selection runs
  both ways. A third view must join that arrangement rather than owning its own copy of the
  data.
- **Filtering and dismissal are display-side** (architecture rule 6): this view re-groups
  the findings that are already computed. It must not re-run analysis.
- `FindingsViewHint` is the sentence that tells the reader selection is two-way. It probably
  needs to change if the tab gains a mode switch.

## Open question

How does the user switch views? A segmented control inside the Findings tab is the obvious
answer, but the inspector tab strip is already carrying two orthogonal groupings (by cost
across two rows, and an unencoded one by scope — see the layout notes), so adding a control
there needs care rather than a spare corner.

## References

- SPEC §8.3 (inspector tabs), §15 "Still open" item 2
- SPEC §7 — the SDI breakdown this view should agree with
