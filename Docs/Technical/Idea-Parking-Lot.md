# Idea Parking Lot

Feature ideas from brainstorms and design sessions, written down **without** committing to
build them. An idea here is not an issue and is not on the work order. The rules are in
CLAUDE.md → *Brainstorm and design sessions*. The work order is
[Open-Issue Development Sequence](Open-Issue-Development-Sequence.md).

- **Capture:** one card per idea, using the template below. No `gh issue create` until the
  user says "promote".
- **Promote:** only when a WIP slot is open (sequence doc §9.4), the overlap check is done,
  the sources are read and prior art is checked, and the cost is estimated. A frontier idea
  is promoted as one time-boxed spike first. On go, file only the next one or two slices.
  Then move the card to *Promoted* with its issue numbers.
- **Prune:** review when an epic closes, or monthly. Promote at most one card per review.
  Cards untouched for 60 days move to *Archived*. Cards are never deleted, and any
  bibliography credit a card added stays (source citation contract).
- **Bugs are not ideas.** File bugs as issues straight away.

## Card template

```markdown
### <Short name>
- **Added:** YYYY-MM-DD · **Last touched:** YYYY-MM-DD · **Session:** <brainstorm topic>
- **Hook:** one line on what it is and why it is interesting.
- **Attaches to:** existing issue / epic (as a follow-up) / foundation F-x (sequence doc §4) / new.
- **Smallest slice:** the least work that would show the idea working.
- **Sources to read first:** author, title, year, URL (credited in
  `Docs/Resources-Bibliography.md`; unread ones under *Citations awaiting verification*).
- **Prior art:** checked or not yet; what FF would build on.
- **Cost guess:** number of batches · recommended effort.
- **Kill criterion:** what result or finding would drop it.
```

## Parked

_No cards yet._

## Promoted

| Card | Promoted on | Issues |
|---|---|---|
| - | - | - |

## Archived

_None._
