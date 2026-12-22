#!/usr/bin/env python3
"""rexplayer's shared to-do list: one file per task in `todo/`, claimed atomically.

Several agents (Claude sessions in their own worktrees, people) work on this repository at
once. The list is built so they never trip over each other:

* Each task is its own file, `todo/<id>.md`, so adding tasks on different branches never
  conflicts. A task is finished by deleting its file in the change that does it.
* Who is working on what is not written into the branch (other worktrees would not see it
  until a merge). A claim is a file in the repository's shared git folder, made with an
  exclusive create, so two agents claiming the same task at the same moment cannot both win,
  and every worktree on this machine sees it at once.
* `list` shows the tasks on `main` as well as the ones this branch adds, so an agent on an
  old branch still sees what was added since; a task deleted on `main` is done. `main` is
  `origin/main` when the clone has one (a local `main` nobody pulls goes stale), and a task
  another unmerged branch deletes is shown as being finished there.
* A claim ends by itself: when its branch is merged or gone, when its worktree is gone, when
  its task is done, or after a week.

Run `python scripts/todo.py --help`. Standard library only.
"""

from __future__ import annotations

import argparse
import datetime as dt
import functools
import json
import os
import re
import subprocess
import sys
import threading
from dataclasses import dataclass, field
from pathlib import Path

# `later` is parked: on the list so it is not forgotten, never handed out until someone sets it
# back to `open`.
STATUSES = ("open", "blocked", "later")
FIELDS = ("id", "title", "status", "priority", "area", "files", "depends", "added")
REQUIRED = ("id", "title", "status", "priority", "area", "added")
LISTS = ("files", "depends")
ID = re.compile(r"^[a-z0-9]+(-[a-z0-9]+)*$")
MAIN = "main"
REMOTE_MAIN = "origin/main"
# A claim whose worktree is gone, or older than this, is stale: shown as such and free to take.
STALE_DAYS = 7


@dataclass
class Task:
    id: str
    title: str
    status: str
    priority: int
    area: str
    added: str
    files: list[str] = field(default_factory=list)
    depends: list[str] = field(default_factory=list)
    body: str = ""
    # Where it was read from: "main", "branch" (added on this branch) or "both".
    source: str = "branch"


class TodoError(Exception):
    """A problem to tell the user about, exit status 1."""


# --- git ------------------------------------------------------------------------------


def git(root: Path, *args: str, check: bool = True) -> str:
    done = subprocess.run(
        ["git", *args], cwd=root, capture_output=True, text=True, encoding="utf-8"
    )
    if check and done.returncode != 0:
        raise TodoError(f"git {' '.join(args)}: {done.stderr.strip()}")
    return done.stdout if done.returncode == 0 else ""


def git_ok(root: Path, *args: str) -> bool:
    return subprocess.run(["git", *args], cwd=root, capture_output=True).returncode == 0


def rev(root: Path, name: str) -> str:
    """The commit `name` points at, or nothing when there is no such ref."""
    return git(root, "rev-parse", "--verify", "--quiet", f"{name}^{{commit}}", check=False).strip()


@functools.lru_cache(maxsize=None)
def base_ref(root: Path) -> str | None:
    """What "main" is here: `$REXPLAYER_TODO_BASE`, else `origin/main`, else the local `main`.

    A worktree clone rarely pulls its local `main`, so the one fetched from the remote is the
    truth; the local one wins only when it is ahead (commits made on it and not pushed yet)."""
    chosen = os.environ.get("REXPLAYER_TODO_BASE")
    if chosen:
        if not rev(root, chosen):
            raise TodoError(f"REXPLAYER_TODO_BASE is {chosen}, which is not a branch here")
        return chosen
    local, remote = rev(root, MAIN), rev(root, REMOTE_MAIN)
    if local and remote:
        ahead = git_ok(root, "merge-base", "--is-ancestor", remote, local)
        return MAIN if ahead else REMOTE_MAIN
    if remote:
        return REMOTE_MAIN
    return MAIN if local else None


def repo_root(start: Path) -> Path:
    return Path(git(start, "rev-parse", "--show-toplevel").strip())


@functools.lru_cache(maxsize=None)
def claims_dir(root: Path) -> Path:
    common = Path(git(root, "rev-parse", "--git-common-dir").strip())
    if not common.is_absolute():
        common = root / common
    return common / "rexplayer-todo" / "claims"


# --- the task file --------------------------------------------------------------------


def parse(text: str, name: str) -> Task:
    """Reads a task file: a `---` header of `key: value` lines, then the description."""
    lines = text.replace("\r\n", "\n").split("\n")
    if not lines or lines[0] != "---" or "---" not in lines[1:]:
        raise TodoError(f"{name}: must start with a --- header and close it with ---")
    end = lines.index("---", 1)
    meta: dict[str, object] = {}
    for n, line in enumerate(lines[1:end], start=2):
        key, sep, value = line.partition(":")
        key, value = key.strip(), value.strip()
        if not sep or key not in FIELDS:
            raise TodoError(f"{name}:{n}: expected one of {', '.join(FIELDS)} as `key: value`")
        if key in meta:
            raise TodoError(f"{name}:{n}: {key} given twice")
        if key in LISTS:
            if not (value.startswith("[") and value.endswith("]")):
                raise TodoError(f"{name}:{n}: {key} is a list: [a, b]")
            meta[key] = [v.strip() for v in value[1:-1].split(",") if v.strip()]
        else:
            meta[key] = value
    missing = [k for k in REQUIRED if not meta.get(k)]
    if missing:
        raise TodoError(f"{name}: missing {', '.join(missing)}")
    try:
        priority = int(str(meta["priority"]))
    except ValueError:
        raise TodoError(f"{name}: priority is 1 (first), 2 or 3") from None
    task = Task(
        id=str(meta["id"]),
        title=str(meta["title"]),
        status=str(meta["status"]),
        priority=priority,
        area=str(meta["area"]),
        added=str(meta["added"]),
        files=list(meta.get("files", [])),  # type: ignore[arg-type]
        depends=list(meta.get("depends", [])),  # type: ignore[arg-type]
        body="\n".join(lines[end + 1 :]).strip(),
    )
    problems = problems_of(task, name)
    if problems:
        raise TodoError("; ".join(problems))
    return task


def problems_of(task: Task, name: str) -> list[str]:
    out = []
    stem = Path(name).stem
    if not ID.match(task.id):
        out.append(f"{name}: id is lower-case words joined by -")
    elif task.id != stem:
        out.append(f"{name}: id {task.id} does not match the file name")
    if task.status not in STATUSES:
        out.append(f"{name}: status is {' or '.join(STATUSES)} (a done task is deleted)")
    if task.priority not in (1, 2, 3):
        out.append(f"{name}: priority is 1 (first), 2 or 3")
    try:
        dt.date.fromisoformat(task.added)
    except ValueError:
        out.append(f"{name}: added is a date, YYYY-MM-DD")
    if not task.body:
        out.append(f"{name}: say what is wanted and what done looks like, under the header")
    if not task.title.isascii() or not task.body.isascii():
        out.append(f"{name}: keep it to ASCII")
    return out


def render(task: Task) -> str:
    head = [
        "---",
        f"id: {task.id}",
        f"title: {task.title}",
        f"status: {task.status}",
        f"priority: {task.priority}",
        f"area: {task.area}",
        f"files: [{', '.join(task.files)}]",
        f"depends: [{', '.join(task.depends)}]",
        f"added: {task.added}",
        "---",
        "",
    ]
    return "\n".join(head) + task.body.strip() + "\n"


# --- reading the list -----------------------------------------------------------------


def task_files(root: Path) -> list[Path]:
    folder = root / "todo"
    if not folder.is_dir():
        return []
    return [p for p in sorted(folder.glob("*.md")) if p.name != "README.md"]


def tasks_here(root: Path) -> dict[str, Task]:
    out = {}
    for path in task_files(root):
        task = parse(path.read_text(encoding="utf-8"), f"todo/{path.name}")
        out[task.id] = task
    return out


def tasks_on_main(root: Path) -> dict[str, Task]:
    base = base_ref(root)
    if base is None:
        return {}
    names = [
        n
        for n in git(root, "ls-tree", "--name-only", base, "todo/").split()
        if n.endswith(".md") and not n.endswith("README.md")
    ]
    if not names:
        return {}
    # One git for every file: `cat-file --batch` answers each name with a header and its text.
    done = subprocess.run(
        ["git", "cat-file", "--batch"],
        cwd=root,
        input="".join(f"{base}:{n}\n" for n in names).encode(),
        capture_output=True,
        check=True,
    )
    data, out = done.stdout, {}
    for name in names:
        head, _, data = data.partition(b"\n")
        size = int(head.split()[-1])
        text, data = data[:size].decode("utf-8"), data[size + 1 :]
        task = parse(text, name)
        task.source = "main"
        out[task.id] = task
    return out


def finished_on_main(root: Path, task_id: str) -> bool:
    """True when `main` once had the task and deleted it: it was done there."""
    return task_id in finished(root)


def finished(root: Path) -> set[str]:
    """The tasks `main` once had and deleted, in one look at its history."""
    base = base_ref(root)
    if base is None:
        return set()
    log = git(
        root, "log", base, "--no-renames", "--diff-filter=D", "--name-only", "--format=", "--", "todo/"
    )
    return {Path(n).stem for n in log.split() if n.endswith(".md")}


def finishing(root: Path) -> dict[str, str]:
    """Tasks a branch that is not merged yet has deleted: task id -> that branch.

    This is how work in another clone (another machine, the cloud) shows here: its claim cannot
    be seen, its pushed branch can. This checkout's own branch is left out."""
    base = base_ref(root)
    if base is None:
        return {}
    # One look at every commit that is on some branch and not on `main` or here: the ones
    # that delete a task file, each with the branch it was reached from.
    log = git(
        root, "log", "--no-renames", "--diff-filter=D", "--name-only", "--source", "--format=@%S",
        "--branches", "--remotes", "--not", base, "HEAD", "--", "todo/", check=False,
    )
    out: dict[str, str] = {}
    branch = ""
    for line in log.splitlines():
        if line.startswith("@"):
            branch = re.sub(r"^(refs/)?(heads/|remotes/)?", "", line[1:])
        elif line.endswith(".md"):
            out.setdefault(Path(line).stem, branch)
    return out


def all_tasks(root: Path) -> dict[str, Task]:
    """The tasks on `main` and on this branch; this branch's copy wins where both have one,
    and a task `main` has finished is left out even if this branch is older."""
    main = tasks_on_main(root)
    here = tasks_here(root)
    out = dict(main)
    done = finished(root) if set(here) - set(main) else set()
    for tid, task in here.items():
        if tid in main:
            task.source = "both"
            out[tid] = task
        elif tid not in done:
            out[tid] = task
    return out


# --- claims ---------------------------------------------------------------------------


def read_claim(root: Path, task_id: str) -> dict | None:
    return read_claim_at(claims_dir(root) / f"{task_id}.json")


def read_claim_at(path: Path) -> dict | None:
    try:
        return json.loads(path.read_text(encoding="utf-8"))
    except FileNotFoundError:
        return None
    except (OSError, ValueError):
        return {"owner": "?", "stale": True}


def branch_tips(root: Path) -> dict[str, tuple[str, bool]]:
    """Every local branch: its commit, and whether `main` has all of it."""
    listed = git(root, "for-each-ref", "--format=%(objectname) %(refname:short)", "refs/heads")
    tips = dict(reversed(line.split(" ", 1)) for line in listed.splitlines())
    base = base_ref(root)
    merged = (
        set(git(root, "for-each-ref", "--format=%(refname:short)", f"--merged={base}", "refs/heads").split("\n"))
        if base
        else set()
    )
    return {name: (tip, name in merged) for name, tip in tips.items()}


def stale(claim: dict, now: dt.datetime, root: Path | None = None) -> bool:
    return stale_why(claim, now, root) is not None


def stale_why(
    claim: dict,
    now: dt.datetime,
    root: Path | None = None,
    tips: dict[str, tuple[str, bool]] | None = None,
) -> str | None:
    """Why a claim no longer holds its task, or None while it does. With `root`, git is asked
    too: a claim whose branch is gone, or has been merged since the claim, is over. `tips` is
    `branch_tips(root)` when the caller has many claims to look at."""
    if claim.get("stale"):
        return "it cannot be read"
    worktree = claim.get("worktree")
    if worktree and not Path(worktree).exists():
        return "its worktree is gone"
    try:
        at = dt.datetime.fromisoformat(claim["at"])
    except (KeyError, ValueError, TypeError):
        return "it has no time"
    if now - at > dt.timedelta(days=STALE_DAYS):
        return f"older than {STALE_DAYS} days"
    branch = claim.get("branch")
    if root is None or not branch or branch == MAIN:
        return None
    tip, merged = (tips if tips is not None else branch_tips(root)).get(branch, ("", False))
    if not tip:
        return "its branch is gone"
    if merged and moved(root, claim, tip, at):
        return "its branch is merged"
    return None


def moved(root: Path, claim: dict, tip: str, at: dt.datetime) -> bool:
    """True when the branch has had work since the claim was made. A branch just cut from
    `main` is "merged" too, and its claim must hold until it has commits of its own."""
    head = claim.get("head")
    if head:
        return tip != head
    # A claim from before `head` was written down: go by the time of the branch's last commit.
    try:
        return dt.datetime.fromisoformat(git(root, "show", "-s", "--format=%cI", tip).strip()) > at
    except (TodoError, ValueError):
        return False


def take(root: Path, task_id: str, owner: str, now: dt.datetime) -> dict:
    """Claims a task: refused when someone else holds a live claim on it."""
    tasks = all_tasks(root)
    if task_id not in tasks:
        raise TodoError(f"no task {task_id}: `todo.py list` shows them")
    task = tasks[task_id]
    if task.status == "blocked":
        raise TodoError(f"{task_id} is blocked: read it first (`todo.py show {task_id}`)")
    if task.status == "later":
        raise TodoError(
            f"{task_id} is for later: `todo.py set {task_id} --status open` when it is wanted"
        )
    waiting = [d for d in task.depends if d in tasks]
    if waiting:
        raise TodoError(f"{task_id} waits for {', '.join(waiting)}")
    folder = claims_dir(root)
    folder.mkdir(parents=True, exist_ok=True)
    path = folder / f"{task_id}.json"
    record = {
        "task": task_id,
        "owner": owner,
        "branch": git(root, "branch", "--show-current", check=False).strip(),
        "worktree": str(root),
        "head": rev(root, "HEAD"),
        "at": now.isoformat(timespec="seconds"),
    }
    # The claim is written whole to a file of its own, then linked into place: the link fails
    # when a claim is there, and nobody ever reads a claim half written.
    mine = folder / f".{task_id}.{os.getpid()}.{threading.get_ident()}.tmp"
    mine.write_text(json.dumps(record, indent=2), encoding="utf-8")
    try:
        if place(mine, path):
            return record
        held = read_claim(root, task_id) or {}
        if stale(held, now, root) and take_over(root, task_id, path, mine, now):
            return record
        held = read_claim(root, task_id) or {}
        raise TodoError(
            f"{task_id} is taken by {held.get('owner', '?')} "
            f"(branch {held.get('branch', '?')}, since {held.get('at', '?')})"
        )
    finally:
        mine.unlink(missing_ok=True)


def place(mine: Path, path: Path) -> bool:
    """Links the written claim `mine` in as `path`; false when a claim is there already."""
    try:
        os.link(mine, path)
    except FileExistsError:
        return False
    return True


#: A takeover lock older than this was left by an agent that died mid-takeover.
LOCK_SECONDS = 30


def take_over(root: Path, task_id: str, path: Path, mine: Path, now: dt.datetime) -> bool:
    """Replaces a stale claim with `mine`, one agent at a time: two agents that both found it
    stale cannot both win, as the second finds the first's fresh claim once it has the lock."""
    lock = path.parent / f".{task_id}.lock"
    try:
        os.close(os.open(lock, os.O_CREAT | os.O_EXCL | os.O_WRONLY))
    except FileExistsError:
        try:
            age = dt.datetime.now().timestamp() - lock.stat().st_mtime
        except OSError:
            return False
        if age < LOCK_SECONDS:
            return False
        lock.unlink(missing_ok=True)
        return take_over(root, task_id, path, mine, now)
    try:
        held = read_claim_at(path)
        if held is not None and not stale(held, now, root):
            return False
        path.unlink(missing_ok=True)
        return place(mine, path)
    finally:
        lock.unlink(missing_ok=True)


def give_back(root: Path, task_id: str, owner: str | None, force: bool) -> None:
    held = read_claim(root, task_id)
    if held is None:
        raise TodoError(f"{task_id} is not claimed")
    if not force and owner is not None and held.get("owner") != owner:
        raise TodoError(f"{task_id} is {held.get('owner')}'s: --force to take the claim away")
    (claims_dir(root) / f"{task_id}.json").unlink(missing_ok=True)


def default_owner(root: Path) -> str:
    return (
        os.environ.get("REXPLAYER_TODO_OWNER")
        or git(root, "branch", "--show-current", check=False).strip()
        or root.name
    )


# --- commands -------------------------------------------------------------------------


def ordered(tasks: dict[str, Task]) -> list[Task]:
    return sorted(tasks.values(), key=lambda t: (t.priority, t.added, t.id))


def waiting(t: Task, tasks: dict[str, Task]) -> list[str]:
    return [d for d in t.depends if d in tasks]


def state_of(
    root: Path,
    t: Task,
    tasks: dict[str, Task],
    elsewhere: dict[str, str],
    tips: dict[str, tuple[str, bool]],
    now: dt.datetime,
) -> tuple[str, str]:
    """What to say about a task, and its kind: free, taken, waiting, or its status."""
    held = read_claim(root, t.id)
    why = stale_why(held, now, root, tips) if held else None
    if held and why is None:
        return f"taken by {held.get('owner')}", "taken"
    if t.id in elsewhere:
        return f"being finished on {elsewhere[t.id]}", "taken"
    waits = waiting(t, tasks)
    if waits:
        return f"waits for {', '.join(waits)}", "waiting"
    if t.status != "open":
        return t.status, t.status
    if held:
        return f"stale claim by {held.get('owner')} ({why})", "free"
    return "open", "free"


def cmd_list(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    tasks = all_tasks(root)
    elsewhere, tips = finishing(root), branch_tips(root)
    me = args.owner or default_owner(root)
    rows = []
    for t in ordered(tasks):
        state, kind = state_of(root, t, tasks, elsewhere, tips, now)
        if args.area and t.area != args.area:
            continue
        if args.free and kind != "free":
            continue
        if args.mine and state != f"taken by {me}":
            continue
        rows.append((t, state, kind))
    if args.json:
        print(json.dumps([{**t.__dict__, "state": s, "kind": k} for t, s, k in rows], indent=2))
        return 0
    if not rows:
        print("nothing to do")
        return 0
    for t, state, _ in rows:
        new = " (new on this branch)" if t.source == "branch" else ""
        print(f"P{t.priority}  {t.id:<40} [{t.area}] {state}{new}\n    {t.title}")
    counts: dict[str, int] = {}
    for _, _, kind in rows:
        counts[kind] = counts.get(kind, 0) + 1
    print(f"{len(rows)} tasks: " + ", ".join(f"{n} {k}" for k, n in counts.items()))
    return 0


def cmd_show(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    tasks = all_tasks(root)
    if args.id not in tasks:
        raise TodoError(f"no task {args.id}")
    t = tasks[args.id]
    print(render(t), end="")
    held = read_claim(root, t.id)
    if held:
        why = stale_why(held, now, root)
        print(f"\nclaim: {json.dumps(held)}{f' (stale: {why})' if why else ''}")
    branch = finishing(root).get(t.id)
    if branch:
        print(f"\nbeing finished on {branch}, which is not merged yet")
    return 0


def cmd_add(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    if not ID.match(args.id):
        raise TodoError("the id is lower-case words joined by -, e.g. lab-preview-route")
    if args.id in all_tasks(root) or finished_on_main(root, args.id):
        raise TodoError(f"{args.id} is taken: choose another id")
    body = args.body
    if "## Docs & ADRs to update" not in body:
        body = (
            body.rstrip()
            + "\n\n## Docs & ADRs to update\n\n"
            + "- `CHANGELOG.md`: an entry if a user would notice (none if internal).\n"
            + "- `docs/capability-matrix.json`: the rows this changes, with their `[Capability]` tests; regenerate the matrix and `docs/parity.md`.\n"
            + "- `docs/adr/`: a record if this decides something about architecture, dependencies or formats (else none expected).\n"
            + "- `tryout/`: a card if a person has to check this on real hardware.\n"
            + "- Implementer note: add any other docs found while building."
        )
    task = Task(
        id=args.id,
        title=args.title,
        status="open",
        priority=args.priority,
        area=args.area,
        added=now.date().isoformat(),
        files=args.files or [],
        depends=args.depends or [],
        body=body,
    )
    problems = problems_of(task, f"todo/{args.id}.md")
    if problems:
        raise TodoError("; ".join(problems))
    path = root / "todo" / f"{args.id}.md"
    path.parent.mkdir(exist_ok=True)
    path.write_text(render(task), encoding="utf-8", newline="\n")
    print(f"wrote todo/{args.id}.md: commit it with your change")
    return 0


def cmd_claim(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    record = take(root, args.id, args.owner or default_owner(root), now)
    print(f"claimed {args.id} for {record['owner']}")
    branch = finishing(root).get(args.id)
    if branch:
        print(f"note: {branch} already deletes this task and is not merged yet: look there first")
    return 0


def cmd_next(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    tasks = all_tasks(root)
    elsewhere, tips = finishing(root), branch_tips(root)
    for t in ordered(tasks):
        if args.area and t.area != args.area:
            continue
        if state_of(root, t, tasks, elsewhere, tips, now)[1] != "free":
            continue
        if args.claim:
            try:
                take(root, t.id, args.owner or default_owner(root), now)
            except TodoError:
                continue  # Someone took it a moment ago: the next one.
            print(f"claimed {t.id}")
        print(render(t), end="")
        return 0
    print("nothing free to do")
    return 1


def cmd_release(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    give_back(root, args.id, args.owner or default_owner(root), args.force)
    print(f"released {args.id}")
    return 0


def cmd_done(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    path = root / "todo" / f"{args.id}.md"
    if not path.exists():
        raise TodoError(f"todo/{args.id}.md is not in this checkout")
    path.unlink()
    # A finished task no longer holds anyone up: take it out of every other task's depends.
    for other in task_files(root):
        text = other.read_text(encoding="utf-8")
        lines = text.split("\n")
        for i, line in enumerate(lines):
            if line.startswith("depends:") and args.id in line:
                kept = [d.strip() for d in line[len("depends:"):].strip(" []").split(",")]
                kept = [d for d in kept if d and d != args.id]
                lines[i] = "depends: [" + ", ".join(kept) + "]"
                other.write_text("\n".join(lines), encoding="utf-8", newline="\n")
                break
    if read_claim(root, args.id):
        give_back(root, args.id, None, True)
    print(f"deleted todo/{args.id}.md: commit that with the change that does it")
    return 0


def task_here(root: Path, task_id: str) -> tuple[Path, Task]:
    path = root / "todo" / f"{task_id}.md"
    if not path.exists():
        raise TodoError(f"todo/{task_id}.md is not in this checkout")
    return path, parse(path.read_text(encoding="utf-8"), f"todo/{task_id}.md")


def write_task(path: Path, task: Task) -> None:
    problems = problems_of(task, f"todo/{path.name}")
    if problems:
        raise TodoError("; ".join(problems))
    path.write_text(render(task), encoding="utf-8", newline="\n")


def cmd_set(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    path, task = task_here(root, args.id)
    changes = {
        k: getattr(args, k) for k in ("priority", "status", "area", "title") if getattr(args, k)
    }
    if not changes:
        raise TodoError("nothing to set: --priority, --status, --area or --title")
    for key, value in changes.items():
        setattr(task, key, value)
    write_task(path, task)
    said = ", ".join(f"{k} {v}" for k, v in changes.items())
    print(f"todo/{args.id}.md: {said}: commit it with your change")
    return 0


def cmd_note(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    path, task = task_here(root, args.id)
    who = args.owner or default_owner(root)
    task.body += f"\n\nNote ({now.date().isoformat()}, {who}): {args.text.strip()}"
    write_task(path, task)
    print(f"todo/{args.id}.md: note added: commit it with your change")
    return 0


def cmd_prune(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    """Deletes the claims that hold nothing: their task is done, or they are stale."""
    # A claim on a task that is not on this branch is not an orphan: another branch may have
    # added the task. Only a task `main` has deleted is done for sure.
    done, tips = finished(root), branch_tips(root)
    folder = claims_dir(root)
    gone = 0
    for path in sorted(folder.glob("*.json")) if folder.is_dir() else []:
        held = read_claim_at(path) or {}
        why = "its task is done" if path.stem in done else stale_why(held, now, root, tips)
        if why is None:
            continue
        gone += 1
        print(f"{'would drop' if args.dry_run else 'dropped'} {path.stem} ({held.get('owner', '?')}): {why}")
        if not args.dry_run:
            path.unlink(missing_ok=True)
    if not gone:
        print("no claims to drop")
    return 0


def cmd_areas(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    counts: dict[str, int] = {}
    for t in all_tasks(root).values():
        counts[t.area] = counts.get(t.area, 0) + 1
    for area, n in sorted(counts.items(), key=lambda kv: (-kv[1], kv[0])):
        print(f"{n:>3}  {area}")
    return 0


def cmd_sync(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    """Fetches `main` from the remote, so the list is the one everybody else sees."""
    git(root, "fetch", "--quiet", "origin", MAIN)
    base_ref.cache_clear()
    print(f"the list is read from {base_ref(root)} ({len(tasks_on_main(root))} tasks there)")
    return 0


def cmd_check(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    problems = []
    tasks = {}
    for path in task_files(root):
        try:
            task = parse(path.read_text(encoding="utf-8"), f"todo/{path.name}")
        except TodoError as e:
            problems.append(str(e))
            continue
        tasks[task.id] = task
    for t in tasks.values():
        if "## Docs & ADRs to update" not in t.body:
            problems.append(f"todo/{t.id}.md: add a '## Docs & ADRs to update' section")
        for d in t.depends:
            if d not in tasks:
                problems.append(f"todo/{t.id}.md: depends on {d}, which is not a task")
        for f in t.files:
            if not (root / f).exists():
                problems.append(f"todo/{t.id}.md: {f} does not exist")
    # `control` and `controls` filter as two areas and mean one: say so before both stick.
    areas = {t.area for t in tasks.values()}
    for a in sorted(areas):
        if a + "s" in areas:
            problems.append(f"todo/: areas {a} and {a}s are both used: choose one")
    for p in problems:
        print(p, file=sys.stderr)
    if problems:
        return 1
    print(f"==> todo list is well formed ({len(tasks)} tasks)")
    return 0


COMMANDS = {
    "list": cmd_list,
    "show": cmd_show,
    "add": cmd_add,
    "claim": cmd_claim,
    "next": cmd_next,
    "release": cmd_release,
    "done": cmd_done,
    "set": cmd_set,
    "note": cmd_note,
    "prune": cmd_prune,
    "areas": cmd_areas,
    "sync": cmd_sync,
    "check": cmd_check,
}


def parser() -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(prog="todo.py", description=(__doc__ or "").splitlines()[0])
    p.add_argument("-C", dest="where", default=".", help="run as if in this folder")
    sub = p.add_subparsers(dest="cmd", required=True)
    s = sub.add_parser("list", help="the tasks, first things first, and who has them")
    s.add_argument("--area")
    s.add_argument("--free", action="store_true", help="only tasks free to take")
    s.add_argument("--mine", action="store_true", help="only tasks you hold")
    s.add_argument("--owner", help="who --mine means; default: $REXPLAYER_TODO_OWNER, else the branch")
    s.add_argument("--json", action="store_true")
    s = sub.add_parser("show", help="one task in full")
    s.add_argument("id")
    s = sub.add_parser("add", help="write a new task file")
    s.add_argument("id")
    s.add_argument("--title", required=True)
    s.add_argument("--area", required=True)
    s.add_argument("--priority", type=int, default=2)
    s.add_argument("--files", nargs="*")
    s.add_argument("--depends", nargs="*")
    s.add_argument("--body", required=True, help="what is wanted and what done looks like")
    for name, text in (("claim", "take a task"), ("release", "give a task back")):
        s = sub.add_parser(name, help=text)
        s.add_argument("id")
        s.add_argument("--owner", help="default: $REXPLAYER_TODO_OWNER, else the branch")
        if name == "release":
            s.add_argument("--force", action="store_true")
    s = sub.add_parser("next", help="the first free task; --claim takes it")
    s.add_argument("--area")
    s.add_argument("--claim", action="store_true")
    s.add_argument("--owner")
    s = sub.add_parser("done", help="delete a finished task's file and its claim")
    s.add_argument("id")
    s = sub.add_parser("set", help="change a task's priority, status, area or title")
    s.add_argument("id")
    s.add_argument("--priority", type=int)
    s.add_argument("--status", choices=STATUSES)
    s.add_argument("--area")
    s.add_argument("--title")
    s = sub.add_parser("note", help="add a dated note to a task: what you learned, where you stopped")
    s.add_argument("id")
    s.add_argument("text")
    s.add_argument("--owner")
    s = sub.add_parser("prune", help="drop the claims whose task is done or that are stale")
    s.add_argument("--dry-run", action="store_true")
    sub.add_parser("areas", help="the areas in use, and how many tasks each has")
    sub.add_parser("sync", help="fetch main from the remote, so the list is current")
    sub.add_parser("check", help="check every task file (CI runs this)")
    return p


def main(argv: list[str] | None = None, now: dt.datetime | None = None) -> int:
    args = parser().parse_args(argv)
    now = now or dt.datetime.now(dt.timezone.utc)
    try:
        root = repo_root(Path(args.where))
        return COMMANDS[args.cmd](root, args, now)
    except TodoError as e:
        print(f"todo: {e}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
