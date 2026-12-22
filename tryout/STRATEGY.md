# Try-outs: what a person checks by hand

Tests prove what a machine can see. Some of rexplayer can only be judged by a person at real
hardware: whether sound is clean through real speakers, whether a film decodes on a real graphics
card, whether the window reads well at 150 % scaling, whether an installed copy really updates
itself. Each of those is a card here, one file per check, and `scripts/tryout.py` plans them.

A card is not a gate. **A feature is never hidden or switched off because its card is untested.**
The cards exist so the owner can see what has never been tried by a person, what gear and time
each check needs, how to try it properly, and where to write down what happened.

## Where a try-out sits

| Layer | What | Where |
|---|---|---|
| 1 | The pure suite and the coverage gate: every engine decision, on every push | `./dev.ps1 test`, `./dev.ps1 gate` |
| 2 | The adapter, window, performance and site suites on CI's own machines | `./dev.ps1 adapters`, `ui`, `perf`, `site` |
| 3 | Recorded hardware runs: a suite run once on real gear, written down | `docs/hardware-runs/` |
| 4 | Try-outs: a person, real gear, a card | `tryout/` |

A capability row is `verified` only by layers 1 and 2, and `verified-hardware` by layer 3. A passed
card proves nothing in the matrix by itself; it tells you the thing worked when someone looked.
When a card keeps mattering, turn it into a test or a recorded run, and say so in a task.

## Sessions

Cards are grouped by what you need in front of you, so each piece of gear is set up once.

| Session | You need |
|---|---|
| `desk-5min` | Any computer and five minutes |
| `windows-desk` | A Windows PC with a graphics card |
| `mac-desk` | A Mac |
| `sound-check` | Real speakers or headphones, ideally a second output device |
| `displays` | A scaled display, contrast themes, a second screen |
| `network-and-cast` | The network: updates, lookups, model downloads, casting |
| `library-evening` | A real library and an evening |

## Using it

```text
python scripts/tryout.py plan                         # every session, what it needs, its cards
python scripts/tryout.py plan --gear mac              # only what the gear on hand can try
python scripts/tryout.py next --session desk-5min     # the next card to try, in full
python scripts/tryout.py show <id>                    # one card
python scripts/tryout.py pass <id> --note "what I saw"
python scripts/tryout.py fail <id> --note "what went wrong" --make-todo   # also writes todo/fix-<id>.md
python scripts/tryout.py skip <id> --note "no second display today"
python scripts/tryout.py reset <id>                   # back to untested, after the thing changed
python scripts/tryout.py add <id> --title "..." --area video --gear windows-pc --session windows-desk
python scripts/tryout.py export-html tryouts.html     # one page to keep open while you try
python scripts/tryout.py check                        # what CI runs
```

`pass`, `fail` and `skip` write the date and your note into the card; commit that, so the list of
what a person has seen is in the repository and not in someone's head.

## A card

```markdown
---
id: hardware-decoding-on-windows
title: H.264 and HEVC decode on the graphics card and look as software decoding does
status: untested
priority: 1
area: video
gear: [windows-pc, graphics-card]
session: windows-desk
todos: [hardware-decoding-has-a-recorded-run]
added: 2026-12-22
last_tested: ""
---

## Setup
## Steps to try
## What good looks like
## Edge cases to poke
```

- `status`: `untested`, `passed`, `needs-fix` or `skipped`.
- `gear`: what must be on the desk; `check` knows the list (`scripts/tryout.py`, `GEAR_CHOICES`).
- `todos`: tasks in `todo/` this card belongs with: the work that would replace it with a test,
  or the fix a failure asked for.
- All four sections are required, and say what to do and what to expect in plain words, so that
  someone who did not write the feature can try it.
- ASCII only.

## When to add a card

In the change that makes the thing, when any of these is true:

- CI cannot run it (no audio device, no graphics card, no scaled desktop, no second machine).
- Its test skips where CI runs, or proves less than a person would notice.
- It crosses the network to a service that cannot be stood in for (a real update, a real download).
- It is about how something looks, sounds or feels.

And `reset` a passed card in the change that alters what it checks.
