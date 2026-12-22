#!/usr/bin/env python3
"""rexplayer's try-out cards: what a person checks by hand on real hardware (`tryout/*.md`).

Untested try-out cards never gate or hide features in rexplayer; they give the
owner an organized checklist grouped by hardware session and gear, plus
pass/needs-fix logging and optional follow-up todo creation.

Run `python scripts/tryout.py --help`. Standard library only.
"""

from __future__ import annotations

import argparse
import datetime as dt
import json
import re
import subprocess
import sys
from dataclasses import dataclass, field
from pathlib import Path

STATUSES = ("untested", "passed", "needs-fix", "skipped")
PRIORITIES = (1, 2, 3)
GEAR_CHOICES = (
    "any-computer", "windows-pc", "mac", "graphics-card", "speakers",
    "second-display", "high-dpi-display", "webcam", "cast-device", "optical-drive",
)
SESSION_CHOICES = (
    "desk-5min", "windows-desk", "mac-desk",
    "sound-check", "displays", "network-and-cast", "library-evening",
)
SESSION_TITLES = {
    "desk-5min": "Five minutes at any computer",
    "windows-desk": "A Windows PC with a graphics card",
    "mac-desk": "A Mac",
    "sound-check": "Real speakers or headphones",
    "displays": "Displays: scaling, contrast, a second screen",
    "network-and-cast": "The network: updates, lookups, casting",
    "library-evening": "An evening with a real library",
}
FIELDS = ("id", "title", "status", "priority", "area", "gear", "session", "todos", "added", "last_tested")
REQUIRED = ("id", "title", "status", "priority", "area", "gear", "session", "added")
LISTS = ("gear", "todos")
REQUIRED_SECTIONS = ("Setup", "Steps to try", "What good looks like", "Edge cases to poke")
ID_RE = re.compile(r"^[a-z0-9]+(-[a-z0-9]+)*$")
MAX_LINES = 1000
IGNORED_DOCS = {"STRATEGY.md", "README.md"}


@dataclass
class Card:
    id: str
    title: str
    status: str
    priority: int
    area: str
    gear: list[str]
    session: str
    todos: list[str] = field(default_factory=list)
    added: str = ""
    last_tested: str = ""
    body: str = ""


class TryoutError(Exception):
    """A problem to report to the user with exit code 1."""


def find_root(start: Path) -> Path:
    resolved = start.resolve()
    if (resolved / "tryout").is_dir():
        return resolved
    done = subprocess.run(
        ["git", "rev-parse", "--show-toplevel"],
        cwd=resolved, capture_output=True, text=True, encoding="utf-8",
    )
    return Path(done.stdout.strip()) if done.returncode == 0 and done.stdout.strip() else resolved


def card_files(root: Path) -> list[Path]:
    folder = root / "tryout"
    if not folder.is_dir():
        return []
    return [p for p in sorted(folder.glob("*.md")) if p.name not in IGNORED_DOCS]


def strip_quotes(val: str) -> str:
    return val[1:-1] if len(val) >= 2 and val[0] == val[-1] and val[0] in ('"', "'") else val


def parse_sections(body: str) -> dict[str, str]:
    sections: dict[str, str] = {}
    current: str | None = None
    buf: list[str] = []
    for line in body.replace("\r\n", "\n").split("\n"):
        if line.startswith("## "):
            if current is not None:
                sections[current] = "\n".join(buf).strip()
            current, buf = line[3:].strip(), []
        elif current is not None:
            buf.append(line)
    if current is not None:
        sections[current] = "\n".join(buf).strip()
    return sections


def parse_card(text: str, name: str) -> Card:
    norm = text.replace("\r\n", "\n")
    lines = norm.split("\n")
    if not lines or lines[0] != "---" or "---" not in lines[1:]:
        raise TryoutError(f"{name}: must start with --- and close frontmatter with ---")
    end = lines.index("---", 1)
    meta: dict[str, object] = {}
    for n, line in enumerate(lines[1:end], start=2):
        key, sep, value = line.partition(":")
        key, value = key.strip(), value.strip()
        if not sep or key not in FIELDS:
            raise TryoutError(f"{name}:{n}: expected one of {', '.join(FIELDS)}")
        if key in meta:
            raise TryoutError(f"{name}:{n}: duplicate field {key}")
        if key in LISTS:
            if not (value.startswith("[") and value.endswith("]")):
                raise TryoutError(f"{name}:{n}: {key} must be a bracket list [a, b]")
            meta[key] = [strip_quotes(v.strip()) for v in value[1:-1].split(",") if v.strip()]
        else:
            meta[key] = strip_quotes(value)
    missing = [k for k in REQUIRED if not meta.get(k)]
    if missing:
        raise TryoutError(f"{name}: missing {', '.join(missing)}")
    if "todos" not in meta or "last_tested" not in meta:
        raise TryoutError(f"{name}: frontmatter must include todos and last_tested keys")
    try:
        priority = int(str(meta["priority"]))
    except ValueError:
        raise TryoutError(f"{name}: priority must be 1, 2, or 3") from None
    card = Card(
        id=str(meta["id"]), title=str(meta["title"]), status=str(meta["status"]),
        priority=priority, area=str(meta["area"]),
        gear=list(meta.get("gear", [])), session=str(meta["session"]),  # type: ignore[arg-type]
        todos=list(meta.get("todos", [])), added=str(meta["added"]),  # type: ignore[arg-type]
        last_tested=str(meta.get("last_tested", "")), body="\n".join(lines[end + 1 :]).strip(),
    )
    problems = problems_of(card, name, raw_text=norm)
    if problems:
        raise TryoutError("; ".join(problems))
    return card


def problems_of(card: Card, name: str, raw_text: str | None = None) -> list[str]:
    out: list[str] = []
    stem = Path(name).stem
    if not ID_RE.match(card.id):
        out.append(f"{name}: id must be kebab-case")
    elif card.id != stem:
        out.append(f"{name}: id {card.id} does not match filename {stem}")
    if card.status not in STATUSES:
        out.append(f"{name}: status must be one of {', '.join(STATUSES)}")
    if card.priority not in PRIORITIES:
        out.append(f"{name}: priority must be 1, 2, or 3")
    if not card.area or " " in card.area:
        out.append(f"{name}: area must be a single non-empty token")
    if not card.gear:
        out.append(f"{name}: gear must contain at least one entry")
    for g in card.gear:
        if g not in GEAR_CHOICES:
            out.append(f"{name}: unknown gear {g!r}")
    if card.session not in SESSION_CHOICES:
        out.append(f"{name}: unknown session {card.session!r}")
    for label, val in (("added", card.added), ("last_tested", card.last_tested)):
        if val:
            try:
                dt.date.fromisoformat(val)
            except ValueError:
                out.append(f"{name}: {label} must be YYYY-MM-DD")
    text = raw_text if raw_text is not None else render_card(card)
    if not text.isascii():
        out.append(f"{name}: must contain ASCII characters only (use -/-- and \"/')")
    if len(text.splitlines()) > MAX_LINES:
        out.append(f"{name}: exceeds {MAX_LINES} lines")
    sections = parse_sections(card.body)
    for sec in REQUIRED_SECTIONS:
        if not sections.get(sec):
            out.append(f"{name}: missing or empty section '## {sec}'")
    return out


def render_card(card: Card) -> str:
    last_val = card.last_tested if card.last_tested else '""'
    head = [
        "---",
        f"id: {card.id}", f"title: {card.title}", f"status: {card.status}",
        f"priority: {card.priority}", f"area: {card.area}",
        f"gear: [{', '.join(card.gear)}]", f"session: {card.session}",
        f"todos: [{', '.join(card.todos)}]", f"added: {card.added}",
        f"last_tested: {last_val}", "---", "",
    ]
    return "\n".join(head) + card.body.strip() + "\n"


def load_cards(root: Path) -> dict[str, Card]:
    return {
        c.id: c
        for p in card_files(root)
        for c in [parse_card(p.read_text(encoding="utf-8"), f"tryout/{p.name}")]
    }


def split_items(values: list[str] | None) -> list[str]:
    out: list[str] = []
    for raw in values or []:
        for part in raw.split(","):
            item = part.strip()
            if item and item not in out:
                out.append(item)
    return out


def matches_filters(
    card: Card, *, status: str | None = None, area: str | None = None,
    gear: str | None = None, session: str | None = None,
) -> bool:
    if status and card.status != status:
        return False
    if area and card.area != area:
        return False
    if session and card.session != session:
        return False
    if gear:
        wanted = split_items([gear])
        for g in wanted:
            if g not in GEAR_CHOICES:
                raise TryoutError(f"unknown gear {g!r}; choose from {', '.join(GEAR_CHOICES)}")
        if not any(g in card.gear for g in wanted):
            return False
    return True


def ordered_cards(cards: list[Card]) -> list[Card]:
    sess_idx = {s: i for i, s in enumerate(SESSION_CHOICES)}
    rank = {"needs-fix": 0, "untested": 1, "skipped": 2, "passed": 3}
    return sorted(cards, key=lambda c: (c.priority, rank[c.status], sess_idx[c.session], c.id))


def write_card(root: Path, card: Card) -> Path:
    path = root / "tryout" / f"{card.id}.md"
    path.parent.mkdir(parents=True, exist_ok=True)
    rendered = render_card(card)
    problems = problems_of(card, f"tryout/{card.id}.md", raw_text=rendered)
    if problems:
        raise TryoutError("; ".join(problems))
    path.write_text(rendered, encoding="utf-8", newline="\n")
    return path


def append_test_log(card: Card, verdict: str, note: str | None, now: dt.datetime) -> None:
    stamp = now.strftime("%Y-%m-%d %H:%MZ")
    entry = f"- {stamp}: {verdict}" + (f" - {note.strip()}" if note and note.strip() else "")
    body = card.body.rstrip()
    card.body = f"{body}\n{entry}" if "## Test log" in body else f"{body}\n\n## Test log\n\n{entry}"


def get_card(root: Path, card_id: str) -> Card:
    cards = load_cards(root)
    if card_id not in cards:
        raise TryoutError(f"no try-out card '{card_id}'")
    return cards[card_id]


def cmd_list(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    cards = [
        c for c in ordered_cards(list(load_cards(root).values()))
        if matches_filters(c, status=args.status, area=args.area, gear=args.gear, session=args.session)
    ]
    if args.json:
        print(json.dumps([c.__dict__ for c in cards], indent=2))
        return 0
    if not cards:
        print("no matching try-out cards")
        return 0
    for c in cards:
        print(f"P{c.priority}  {c.id:<42} [{c.status}] ({c.session}) [{c.area}] [{', '.join(c.gear)}]")
        print(f"    {c.title}")
    counts = {s: sum(1 for c in cards if c.status == s) for s in STATUSES}
    print(f"{len(cards)} cards: " + ", ".join(f"{counts[s]} {s}" for s in STATUSES if counts[s]))
    return 0


def cmd_next(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    for c in ordered_cards(list(load_cards(root).values())):
        if c.status in ("needs-fix", "untested") and matches_filters(c, gear=args.gear, session=args.session):
            print(render_card(c), end="")
            return 0
    print("nothing left to test for these filters")
    return 1


def cmd_show(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    print(render_card(get_card(root, args.id)), end="")
    return 0


def cmd_plan(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    cards = [c for c in load_cards(root).values() if matches_filters(c, gear=args.gear)]
    if not cards:
        print("no matching try-out cards")
        return 0
    by_session: dict[str, list[Card]] = {s: [] for s in SESSION_CHOICES}
    for c in ordered_cards(cards):
        by_session[c.session].append(c)
    for sess in SESSION_CHOICES:
        group = by_session[sess]
        if not group:
            continue
        gear_needed = [g for g in GEAR_CHOICES if any(g in c.gear for c in group)]
        counts = ", ".join(f"{sum(1 for c in group if c.status == s)} {s}" for s in STATUSES if any(c.status == s for c in group))
        print(f"== {SESSION_TITLES[sess]} ({sess}) ==")
        print(f"   Gear: {', '.join(gear_needed)} | Cards: {len(group)} ({counts})")
        for c in group:
            print(f"   - P{c.priority} [{c.status:<9}] {c.id}: {c.title}")
        print()
    return 0


def cmd_add(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    if not ID_RE.match(args.id):
        raise TryoutError("id must be kebab-case, e.g. hardware-decoding-on-windows")
    if (root / "tryout" / f"{args.id}.md").exists():
        raise TryoutError(f"tryout/{args.id}.md already exists")
    body = (
        "## Setup\n\n- Prepare the required hardware and launch rexplayer.\n\n"
        "## Steps to try\n\n1. Walk through the target workflow end to end.\n\n"
        "## What good looks like\n\n- Behavior matches the design without UI stalls or visual glitches.\n\n"
        "## Edge cases to poke\n\n- Test rapid toggles, disconnect/reconnect, and boundary values."
    )
    card = Card(
        id=args.id, title=args.title, status="untested", priority=args.priority,
        area=args.area, gear=split_items(args.gear), session=args.session,
        todos=split_items(args.todos), added=now.date().isoformat(), last_tested="", body=body,
    )
    write_card(root, card)
    print(f"wrote tryout/{args.id}.md")
    return 0


def cmd_pass(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    card = get_card(root, args.id)
    card.status, card.last_tested = "passed", now.date().isoformat()
    append_test_log(card, "PASSED", args.note, now)
    write_card(root, card)
    print(f"tryout/{card.id}.md: marked passed ({card.last_tested})")
    return 0


def write_fix_todo(root: Path, card: Card, note: str, now: dt.datetime) -> tuple[Path, bool]:
    todo_id = f"fix-{card.id}"
    todo_path = root / "todo" / f"{todo_id}.md"
    if todo_path.exists():
        return todo_path, False
    todo_path.parent.mkdir(parents=True, exist_ok=True)
    title = f"Fix {card.title}"
    # The list's own check refuses a task without this checklist, so a fix task carries one.
    body = (
        f"Found during manual try-out `tryout/{card.id}.md`:\n\n{note.strip()}\n\n"
        "## Docs & ADRs to update\n\n"
        "- `CHANGELOG.md`: an entry if a user would notice the fix.\n"
        f"- `tryout/{card.id}.md`: `reset` the card in the change that fixes this, and try it again.\n"
        "- Implementer note: add any other docs found while fixing.\n"
    )
    if not title.isascii() or not body.isascii():
        raise TryoutError("note and title must be ASCII to generate a todo file")
    lines = [
        "---", f"id: {todo_id}", f"title: {title}", "status: open",
        f"priority: {card.priority}", f"area: {card.area}", "files: []",
        "depends: []", f"added: {now.date().isoformat()}", "---", "", body,
    ]
    todo_path.write_text("\n".join(lines), encoding="utf-8", newline="\n")
    return todo_path, True


def cmd_fail(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    if not args.note.strip():
        raise TryoutError("--note cannot be empty when recording a failure")
    card = get_card(root, args.id)
    card.status, card.last_tested = "needs-fix", now.date().isoformat()
    append_test_log(card, "NEEDS-FIX", args.note, now)
    write_card(root, card)
    print(f"tryout/{card.id}.md: marked needs-fix ({card.last_tested})")
    if args.make_todo:
        todo_path, created = write_fix_todo(root, card, args.note, now)
        print(f"{'created' if created else 'already exists'}: {todo_path.relative_to(root).as_posix()}")
    return 0


def cmd_skip(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    card = get_card(root, args.id)
    card.status, card.last_tested = "skipped", now.date().isoformat()
    append_test_log(card, "SKIPPED", args.note, now)
    write_card(root, card)
    print(f"tryout/{card.id}.md: marked skipped ({card.last_tested})")
    return 0


def cmd_reset(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    card = get_card(root, args.id)
    card.status, card.last_tested = "untested", ""
    write_card(root, card)
    print(f"tryout/{card.id}.md: reset to untested")
    return 0


def cmd_check(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    files, problems, seen_ids = card_files(root), [], set()
    for path in files:
        try:
            card = parse_card(path.read_text(encoding="utf-8"), f"tryout/{path.name}")
            if card.id in seen_ids:
                problems.append(f"tryout/{path.name}: duplicate id {card.id}")
            seen_ids.add(card.id)
        except TryoutError as exc:
            problems.append(str(exc))
    for p in problems:
        print(p, file=sys.stderr)
    if problems:
        return 1
    print(f"==> tryout cards are well formed ({len(files)} cards)")
    return 0


HTML_TEMPLATE = """<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>rexplayer try-out checklist</title>
<style>
  :root { --bg:#0b0b0e; --panel:#14141a; --panel-2:#1c1c24; --line:#2b2b38; --ink:#ececf2; --muted:#a0a0b4; --accent:#7aa2ff; --pass:#4cc38a; --fail:#ff6b6b; --skip:#b095ff; --todo:#f5b942; }
  * { box-sizing: border-box; }
  body { margin:0; padding:24px; background:var(--bg); color:var(--ink); font:15px/1.5 system-ui,-apple-system,Segoe UI,sans-serif; }
  header, main { max-width:1120px; margin:0 auto; }
  h1 { margin:0 0 6px; font-size:26px; }
  .sub, .stats { color:var(--muted); margin:0 0 14px; }
  .bar { display:flex; flex-wrap:wrap; gap:8px; margin:10px 0 14px; align-items:center; }
  .chip { background:var(--panel); color:var(--ink); border:1px solid var(--line); border-radius:999px; padding:6px 12px; cursor:pointer; font:inherit; }
  .chip.active { background:var(--accent); color:#09090d; border-color:var(--accent); font-weight:600; }
  .search { background:var(--panel); color:var(--ink); border:1px solid var(--line); border-radius:8px; padding:8px 12px; min-width:240px; font:inherit; }
  .card { background:var(--panel); border:1px solid var(--line); border-radius:12px; padding:14px 16px; margin-bottom:12px; }
  .row { display:flex; flex-wrap:wrap; gap:8px; align-items:center; }
  .badge { font-size:12px; padding:2px 9px; border-radius:999px; background:var(--panel-2); border:1px solid var(--line); color:var(--muted); }
  .st-untested { border-color:var(--todo); color:var(--todo); }
  .st-passed { border-color:var(--pass); color:var(--pass); }
  .st-needs-fix { border-color:var(--fail); color:var(--fail); }
  .st-skipped { border-color:var(--skip); color:var(--skip); }
  .title { font-size:16px; font-weight:600; margin:6px 0; }
  details { margin-top:8px; }
  summary { cursor:pointer; color:var(--accent); }
  pre { white-space:pre-wrap; word-break:break-word; background:var(--bg); border:1px solid var(--line); border-radius:8px; padding:12px; color:var(--ink); font:13px/1.45 ui-monospace,Consolas,monospace; }
</style>
</head>
<body>
<header>
  <h1>rexplayer try-out checklist</h1>
  <p class="sub">Untested cards never hide features in rexplayer. Filter by session or gear to plan a test pass.</p>
  <div class="bar"><input id="q" class="search" type="search" placeholder="Filter by id, title, area, or todo..." aria-label="Search cards"></div>
  <div id="session-bar" class="bar" role="group" aria-label="Session filters"></div>
  <div id="gear-bar" class="bar" role="group" aria-label="Gear filters"></div>
  <div id="status-bar" class="bar" role="group" aria-label="Status filters"></div>
  <div id="stats" class="stats"></div>
</header>
<main id="cards"></main>
<script>
const DATA = __DATA__;
const SESSIONS = __SESSIONS__;
const GEARS = __GEARS__;
const STATUSES = __STATUSES__;
const state = { session: "all", gear: "all", status: "all", q: "" };
function makeChip(label, value, key, host) {
  const b = document.createElement("button");
  b.type = "button"; b.className = "chip" + (state[key] === value ? " active" : "");
  b.textContent = label; b.addEventListener("click", () => { state[key] = value; render(); });
  host.appendChild(b);
}
function badge(text, cls) {
  const s = document.createElement("span");
  s.className = cls ? "badge " + cls : "badge"; s.textContent = text; return s;
}
function renderFilters() {
  const sb = document.getElementById("session-bar"), gb = document.getElementById("gear-bar"), tb = document.getElementById("status-bar");
  sb.replaceChildren(); gb.replaceChildren(); tb.replaceChildren();
  makeChip("All sessions", "all", "session", sb); SESSIONS.forEach(s => makeChip(s, s, "session", sb));
  makeChip("All gear", "all", "gear", gb); GEARS.forEach(g => makeChip(g, g, "gear", gb));
  makeChip("All statuses", "all", "status", tb); STATUSES.forEach(st => makeChip(st, st, "status", tb));
}
function renderCards() {
  const host = document.getElementById("cards"); host.replaceChildren();
  const q = state.q.trim().toLowerCase();
  const visible = DATA.filter(c =>
    (state.session === "all" || c.session === state.session) &&
    (state.gear === "all" || c.gear.includes(state.gear)) &&
    (state.status === "all" || c.status === state.status) &&
    (!q || [c.id, c.title, c.area, c.session, c.todos.join(" "), c.body].join(" ").toLowerCase().includes(q))
  );
  document.getElementById("stats").textContent = "Showing " + visible.length + " of " + DATA.length + " try-out cards";
  visible.forEach(c => {
    const card = document.createElement("article"); card.className = "card";
    const row = document.createElement("div"); row.className = "row";
    row.append(badge("P" + c.priority), badge(c.status, "st-" + c.status), badge(c.session), badge(c.area));
    c.gear.forEach(g => row.appendChild(badge(g)));
    const title = document.createElement("div"); title.className = "title"; title.textContent = c.title + " (" + c.id + ")";
    const details = document.createElement("details"), sum = document.createElement("summary"), pre = document.createElement("pre");
    sum.textContent = "Steps, setup & edge cases"; pre.textContent = c.body;
    details.append(sum, pre); card.append(row, title, details); host.appendChild(card);
  });
}
function render() { renderFilters(); renderCards(); }
document.getElementById("q").addEventListener("input", e => { state.q = e.target.value; renderCards(); });
render();
</script>
</body>
</html>
"""


def cmd_export_html(root: Path, args: argparse.Namespace, now: dt.datetime) -> int:
    cards = ordered_cards(list(load_cards(root).values()))
    html = (
        HTML_TEMPLATE.replace("__DATA__", json.dumps([c.__dict__ for c in cards]).replace("</", "<\\/"))
        .replace("__SESSIONS__", json.dumps(list(SESSION_CHOICES)))
        .replace("__GEARS__", json.dumps(list(GEAR_CHOICES)))
        .replace("__STATUSES__", json.dumps(list(STATUSES)))
    )
    out_path = Path(args.output_path)
    if not out_path.is_absolute():
        out_path = root / out_path
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_text(html, encoding="utf-8", newline="\n")
    print(f"exported {len(cards)} try-out cards to {out_path}")
    return 0


COMMANDS = {
    "list": cmd_list, "next": cmd_next, "show": cmd_show, "plan": cmd_plan,
    "add": cmd_add, "pass": cmd_pass, "fail": cmd_fail, "skip": cmd_skip,
    "reset": cmd_reset, "check": cmd_check, "export-html": cmd_export_html,
}


def build_parser() -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(prog="tryout.py", description=(__doc__ or "").splitlines()[0])
    p.add_argument("-C", dest="where", default=".", help="run as if in this folder")
    sub = p.add_subparsers(dest="cmd", required=True)
    s = sub.add_parser("list", help="list try-out cards")
    s.add_argument("--status", choices=STATUSES); s.add_argument("--area")
    s.add_argument("--gear"); s.add_argument("--session", choices=SESSION_CHOICES)
    s.add_argument("--json", action="store_true")
    s = sub.add_parser("next", help="show highest-priority needs-fix or untested card")
    s.add_argument("--gear"); s.add_argument("--session", choices=SESSION_CHOICES)
    sub.add_parser("show", help="show one try-out card in full").add_argument("id")
    sub.add_parser("plan", help="grouped session-by-session test plan").add_argument("--gear")
    s = sub.add_parser("add", help="create a new try-out card")
    s.add_argument("id"); s.add_argument("--title", required=True); s.add_argument("--area", required=True)
    s.add_argument("--gear", nargs="+", required=True); s.add_argument("--session", choices=SESSION_CHOICES, required=True)
    s.add_argument("--priority", type=int, choices=PRIORITIES, default=2); s.add_argument("--todos", nargs="*", default=[])
    s = sub.add_parser("pass", help="mark a card passed and append a timestamped note")
    s.add_argument("id"); s.add_argument("--note", default="")
    s = sub.add_parser("fail", help="mark a card needs-fix and optionally create a todo")
    s.add_argument("id"); s.add_argument("--note", required=True); s.add_argument("--make-todo", action="store_true")
    s = sub.add_parser("skip", help="mark a card skipped and append a timestamped note")
    s.add_argument("id"); s.add_argument("--note", default="")
    sub.add_parser("reset", help="reset a card to untested and clear last_tested").add_argument("id")
    sub.add_parser("check", help="validate all tryout/*.md cards")
    sub.add_parser("export-html", help="write the cards as one HTML checklist").add_argument("output_path")
    return p


def main(argv: list[str] | None = None, now: dt.datetime | None = None) -> int:
    args = build_parser().parse_args(argv)
    now = now or dt.datetime.now(dt.timezone.utc)
    try:
        return COMMANDS[args.cmd](find_root(Path(args.where)), args, now)
    except TryoutError as exc:
        print(f"tryout: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
