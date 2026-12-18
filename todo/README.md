# The to-do list

rexplayer's shared list of work to do, made for several agents (sessions in their own
worktrees, and people) working at once. Every task is one file here; who is on what is a claim
kept outside the branches, so it is seen everywhere at once. `scripts/todo.py` does all of it.

## Using it

```text
python scripts/todo.py sync            # fetch main, so the list is the one everybody sees
python scripts/todo.py list            # every task, first things first, and who has it
python scripts/todo.py list --free     # only the ones free to take
python scripts/todo.py list --mine     # only the ones you hold
python scripts/todo.py next --claim    # take the first free task (and print it)
python scripts/todo.py claim <id>      # take a given task; refused if someone has it
python scripts/todo.py show <id>       # one task in full, with its claim
python scripts/todo.py release <id>    # give it back, unfinished
python scripts/todo.py done <id>       # delete its file (commit that with the work)
python scripts/todo.py add <id> --title "..." --area tv --priority 2 --body "..."
python scripts/todo.py set <id> --priority 1      # or --status later, --area ui, --title "..."
python scripts/todo.py note <id> "what I learned" # a dated line at the end of the task
python scripts/todo.py areas           # the areas in use
python scripts/todo.py prune           # drop claims whose task is done or that went stale
python scripts/todo.py check           # what CI runs
```

`list` says one thing about each task:

| It says | It means |
| --- | --- |
| `open` | free to take |
| `taken by <owner>` | someone on this machine holds it |
| `being finished on <branch>` | a branch that is not merged yet deletes it: the work exists |
| `waits for <ids>` | tasks it depends on are still on the list |
| `blocked` | it cannot go on; the task says why |
| `later` | parked: kept so it is not forgotten, handed to nobody |
| `stale claim by <owner> (why)` | free to take; the claim ended by itself |

and ends with the count of each.

Claims are made in your name: `--owner`, else `$REXPLAYER_TODO_OWNER`, else your branch. Set
`REXPLAYER_TODO_OWNER` to something a person can recognise (a session's name).

## The rules

1. **Claim before you start.** `claim` is atomic: when two agents ask for the same task at the
   same moment, one gets it and the other is told who has it. Do not work on a task someone
   else holds; pick another (`next --claim` does that for you).
2. **Finish it in the change that does it.** `done <id>` deletes `todo/<id>.md` and takes
   it out of other tasks' `depends`; commit all of that with the work, so the task closes when
   that change reaches `main`. Do not keep done tasks around: git history is the record.
3. **Add what you find.** Work you notice and will not do now becomes a task (`add`), in the
   change you are making. One task per file means two branches adding tasks never conflict.
4. **Give back what you drop.** `release` a task you stop on, and say in its file what you
   learned, if anything (`note <id> "..."`), in the same commit.
5. **Read before you take.** A task names the files it touches; if another task you can see
   is claimed and touches the same files, coordinate with whoever holds it first.
6. **Keep a task one piece of work.** A task that one change cannot finish stays on the list
   half done forever. Split it: `add` the parts, make the later ones `depends` on the first,
   and `done` the original in the same change.
7. **Park, do not delete.** Work that is wanted but not now is `set <id> --status later`;
   `next` and `claim` leave it alone until someone sets it back to `open`.

## A task file

```markdown
---
id: tv-hdr-tone-map
title: Honour HDR metadata when streaming media to Fire TV
status: open
priority: 2
area: tv
files: [src/Rex.Media.AppCore/Remote/RemoteRouter.cs]
depends: []
added: 2026-12-18
---
What is wanted and why, and what done looks like (tests, docs).

## Docs & ADRs to update

- Capability matrix: update `docs/capability-matrix.json` if user-facing.
- Architecture Decision Record: none expected.
- Release notes & try-out cards: add a `tryout/` card for HDR TV playback.
```

- `id`: lower-case words joined by `-`, the same as the file's name. Never reused.
- `status`: `open`, `blocked` (say why in the text), or `later` (parked until asked for).
  There is no `done`: a done task is deleted.
- `priority`: 1 (do first), 2, or 3. `next` goes by it, then by age, so keep 1 for the few
  things that really come first.
- `area`: a word to filter by (`tv`, `remote`, `playback`, `library`, `ui`, `mac`, ...).
  `check` refuses near twins such as `control` and `controls`.
- `files`: paths that exist, so CI catches a task that went stale.
- `depends`: tasks that must be done first; a task waiting on one cannot be claimed.
- ASCII only.
- `## Docs & ADRs to update`: every task ends with a checklist naming capability matrix,
  ADR, changelog, and `tryout/` updates that belong with the change.
