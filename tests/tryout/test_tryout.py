"""Tests for scripts/tryout.py on isolated temporary directories."""

from __future__ import annotations

import contextlib
import datetime as dt
import io
import json
import shutil
import sys
import tempfile
import unittest
from pathlib import Path

SCRIPTS_DIR = Path(__file__).resolve().parents[2] / "scripts"
sys.path.insert(0, str(SCRIPTS_DIR))
import todo  # noqa: E402
import tryout  # noqa: E402

NOW = dt.datetime(2026, 12, 18, 14, 30, tzinfo=dt.timezone.utc)

CARD_TEMPLATE = """---
id: {id}
title: {title}
status: {status}
priority: {priority}
area: {area}
gear: [{gear}]
session: {session}
todos: [{todos}]
added: 2026-12-18
last_tested: {last_tested}
---

## Setup

- Launch rexplayer.

## Steps to try

1. Exercise the feature end to end.

## What good looks like

- Feature responds smoothly.

## Edge cases to poke

- Rapidly toggle and disconnect mid-use.
"""


def make_card(
    cid: str,
    *,
    title: str = "Verify feature",
    status: str = "untested",
    priority: int = 2,
    area: str = "ui",
    gear: str = "any-computer",
    session: str = "desk-5min",
    todos: str = "controls-top-bar",
    last_tested: str = '""',
) -> str:
    return CARD_TEMPLATE.format(
        id=cid,
        title=title,
        status=status,
        priority=priority,
        area=area,
        gear=gear,
        session=session,
        todos=todos,
        last_tested=last_tested,
    )


class TryoutTempEnv(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = Path(tempfile.mkdtemp())
        self.tryout_dir = self.tmp / "tryout"
        self.tryout_dir.mkdir()
        (self.tryout_dir / "STRATEGY.md").write_text("# Strategy\n\nIgnored doc.\n", encoding="utf-8")
        (self.tryout_dir / "alpha-smoke.md").write_text(
            make_card("alpha-smoke", title="Alpha smoke", priority=2, area="ui", gear="any-computer", session="desk-5min"),
            encoding="utf-8",
        )
        (self.tryout_dir / "beta-windows.md").write_text(
            make_card("beta-windows", title="Beta on Windows", priority=1, area="library", gear="windows-pc", session="windows-desk"),
            encoding="utf-8",
        )
        (self.tryout_dir / "gamma-mac.md").write_text(
            make_card("gamma-mac", title="Gamma on a Mac", status="needs-fix", priority=1, area="remote", gear="mac, windows-pc", session="mac-desk"),
            encoding="utf-8",
        )

    def tearDown(self) -> None:
        shutil.rmtree(self.tmp, ignore_errors=True)

    def run_cli(self, *args: str, now: dt.datetime = NOW) -> tuple[int, str, str]:
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = tryout.main(["-C", str(self.tmp), *args], now=now)
        return code, out.getvalue(), err.getvalue()


class TestListNextPlanShow(TryoutTempEnv):
    def test_list_filters_and_json(self) -> None:
        code, out, _ = self.run_cli("list")
        self.assertEqual(code, 0)
        self.assertIn("alpha-smoke", out)
        self.assertIn("beta-windows", out)
        self.assertIn("gamma-mac", out)

        code, out, _ = self.run_cli("list", "--status", "needs-fix")
        self.assertEqual(code, 0)
        self.assertIn("gamma-mac", out)
        self.assertNotIn("alpha-smoke", out)

        code, out, _ = self.run_cli("list", "--gear", "windows-pc", "--json")
        self.assertEqual(code, 0)
        data = json.loads(out)
        self.assertEqual([d["id"] for d in data], ["gamma-mac", "beta-windows"])

        code, out, _ = self.run_cli("list", "--area", "audio")
        self.assertEqual(code, 0)
        self.assertIn("no matching try-out cards", out)

    def test_next_prioritizes_needs_fix_and_respects_filters(self) -> None:
        code, out, _ = self.run_cli("next")
        self.assertEqual(code, 0)
        self.assertIn("id: gamma-mac", out)

        code, out, _ = self.run_cli("next", "--gear", "any-computer")
        self.assertEqual(code, 0)
        self.assertIn("id: alpha-smoke", out)

        code, out, _ = self.run_cli("next", "--session", "sound-check")
        self.assertEqual(code, 1)
        self.assertIn("nothing left to test", out)

    def test_show_and_plan(self) -> None:
        code, out, _ = self.run_cli("show", "beta-windows")
        self.assertEqual(code, 0)
        self.assertIn("title: Beta on Windows", out)

        code, _, err = self.run_cli("show", "missing-card")
        self.assertEqual(code, 1)
        self.assertIn("no try-out card", err)

        code, out, _ = self.run_cli("plan")
        self.assertEqual(code, 0)
        self.assertIn("desk-5min", out)
        self.assertIn("windows-desk", out)
        self.assertIn("mac-desk", out)

        code, out, _ = self.run_cli("plan", "--gear", "mac")
        self.assertEqual(code, 0)
        self.assertIn("mac-desk", out)
        self.assertNotIn("desk-5min", out)


class TestMutationsAndTodoCreation(TryoutTempEnv):
    def test_add_pass_fail_make_todo_skip_reset(self) -> None:
        code, out, _ = self.run_cli(
            "add",
            "delta-audio",
            "--title",
            "Delta surround knock",
            "--area",
            "audio",
            "--gear",
            "speakers,mac",
            "--session",
            "sound-check",
            "--priority",
            "1",
            "--todos",
            "sound-reaches-both-speakers",
        )
        self.assertEqual(code, 0, out)
        self.assertTrue((self.tryout_dir / "delta-audio.md").is_file())
        self.assertEqual(self.run_cli("check")[0], 0)

        # Duplicate add fails cleanly
        code, _, err = self.run_cli(
            "add",
            "delta-audio",
            "--title",
            "Dup",
            "--area",
            "audio",
            "--gear",
            "mac",
            "--session",
            "sound-check",
        )
        self.assertEqual(code, 1)
        self.assertIn("already exists", err)

        # Pass logs note and stamps date
        code, out, _ = self.run_cli("pass", "delta-audio", "--note", "Knocks mapped L/R cleanly")
        self.assertEqual(code, 0, out)
        text = (self.tryout_dir / "delta-audio.md").read_text(encoding="utf-8")
        self.assertIn("status: passed", text)
        self.assertIn("last_tested: 2026-12-18", text)
        self.assertIn("PASSED - Knocks mapped L/R cleanly", text)

        # Fail with --make-todo creates valid todo/fix-<id>.md matching scripts/todo.py schema
        code, out, _ = self.run_cli("fail", "alpha-smoke", "--note", "Focus ring stuck on narrow width", "--make-todo")
        self.assertEqual(code, 0, out)
        fix_todo = self.tmp / "todo" / "fix-alpha-smoke.md"
        self.assertTrue(fix_todo.is_file())
        parsed_todo = todo.parse(fix_todo.read_text(encoding="utf-8"), "todo/fix-alpha-smoke.md")
        self.assertEqual(parsed_todo.id, "fix-alpha-smoke")
        self.assertEqual(parsed_todo.status, "open")
        self.assertEqual(parsed_todo.priority, 2)
        self.assertEqual(parsed_todo.area, "ui")
        # The to-do list's own check refuses a task without this checklist.
        self.assertIn("## Docs & ADRs to update", parsed_todo.body)

        # Second fail --make-todo preserves existing todo file without overwriting
        fix_todo.write_text(fix_todo.read_text(encoding="utf-8") + "\nExtra context.\n", encoding="utf-8")
        code, out, _ = self.run_cli("fail", "alpha-smoke", "--note", "Still reproduces", "--make-todo")
        self.assertEqual(code, 0)
        self.assertIn("already exists", out)
        self.assertIn("Extra context.", fix_todo.read_text(encoding="utf-8"))

        # Skip and Reset
        code, _, _ = self.run_cli("skip", "beta-windows", "--note", "Projector bulb cooling")
        self.assertEqual(code, 0)
        self.assertIn("status: skipped", (self.tryout_dir / "beta-windows.md").read_text(encoding="utf-8"))

        code, _, _ = self.run_cli("reset", "beta-windows")
        self.assertEqual(code, 0)
        reset_text = (self.tryout_dir / "beta-windows.md").read_text(encoding="utf-8")
        self.assertIn("status: untested", reset_text)
        self.assertIn('last_tested: ""', reset_text)


class TestCheckAndExportHtml(TryoutTempEnv):
    def test_check_catches_bad_cards(self) -> None:
        self.assertEqual(self.run_cli("check")[0], 0)

        # Non-ASCII dash fails
        (self.tryout_dir / "bad-ascii.md").write_text(
            make_card("bad-ascii", title="Has em\u2014dash"), encoding="utf-8"
        )
        code, _, err = self.run_cli("check")
        self.assertEqual(code, 1)
        self.assertIn("ASCII", err)
        (self.tryout_dir / "bad-ascii.md").unlink()

        # Filename mismatch fails
        (self.tryout_dir / "wrong-name.md").write_text(
            make_card("other-name"), encoding="utf-8"
        )
        code, _, err = self.run_cli("check")
        self.assertEqual(code, 1)
        self.assertIn("does not match filename", err)
        (self.tryout_dir / "wrong-name.md").unlink()

        # Empty required section fails
        bad_sec = make_card("empty-sec").replace("- Rapidly toggle and disconnect mid-use.", "")
        (self.tryout_dir / "empty-sec.md").write_text(bad_sec, encoding="utf-8")
        code, _, err = self.run_cli("check")
        self.assertEqual(code, 1)
        self.assertIn("Edge cases to poke", err)
        (self.tryout_dir / "empty-sec.md").unlink()

        # Over 1000 lines fails
        long_card = make_card("too-long") + ("\n- Extra line\n" * 550)
        (self.tryout_dir / "too-long.md").write_text(long_card, encoding="utf-8")
        code, _, err = self.run_cli("check")
        self.assertEqual(code, 1)
        self.assertIn("1000 lines", err)
        (self.tryout_dir / "too-long.md").unlink()

    def test_export_html_generates_dark_room_checklist(self) -> None:
        out_html = self.tmp / "visuals" / "tryouts.html"
        code, out, _ = self.run_cli("export-html", str(out_html))
        self.assertEqual(code, 0, out)
        self.assertTrue(out_html.is_file())
        html = out_html.read_text(encoding="utf-8")
        self.assertIn("#0b0b0e", html)
        self.assertIn("alpha-smoke", html)
        self.assertIn("beta-windows", html)
        self.assertIn("gamma-mac", html)
        self.assertIn("session-bar", html)
        self.assertIn("gear-bar", html)
        self.assertNotIn("innerHTML", html)


if __name__ == "__main__":
    unittest.main()
