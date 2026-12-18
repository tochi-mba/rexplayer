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

- Launch rexplayer on the test rig.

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
    area: str = "tv",
    gear: str = "laptop-only",
    session: str = "laptop-5min",
    todos: str = "fire-tv-store-submission-assets",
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
            make_card("alpha-smoke", title="Alpha smoke", priority=2, area="ui", gear="laptop-only", session="laptop-5min"),
            encoding="utf-8",
        )
        (self.tryout_dir / "beta-tv.md").write_text(
            make_card("beta-tv", title="Beta Fire TV", priority=1, area="tv", gear="fire-tv", session="fire-tv-living-room"),
            encoding="utf-8",
        )
        (self.tryout_dir / "gamma-phone.md").write_text(
            make_card("gamma-phone", title="Gamma phone", status="needs-fix", priority=1, area="remote", gear="phone, fire-tv", session="phone-qr-and-folders"),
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
        self.assertIn("beta-tv", out)
        self.assertIn("gamma-phone", out)

        code, out, _ = self.run_cli("list", "--status", "needs-fix")
        self.assertEqual(code, 0)
        self.assertIn("gamma-phone", out)
        self.assertNotIn("alpha-smoke", out)

        code, out, _ = self.run_cli("list", "--gear", "fire-tv", "--json")
        self.assertEqual(code, 0)
        data = json.loads(out)
        self.assertEqual([d["id"] for d in data], ["gamma-phone", "beta-tv"])

        code, out, _ = self.run_cli("list", "--area", "audio")
        self.assertEqual(code, 0)
        self.assertIn("no matching try-out cards", out)

    def test_next_prioritizes_needs_fix_and_respects_filters(self) -> None:
        code, out, _ = self.run_cli("next")
        self.assertEqual(code, 0)
        self.assertIn("id: gamma-phone", out)

        code, out, _ = self.run_cli("next", "--gear", "laptop-only")
        self.assertEqual(code, 0)
        self.assertIn("id: alpha-smoke", out)

        code, out, _ = self.run_cli("next", "--session", "desktop-audio-video")
        self.assertEqual(code, 1)
        self.assertIn("nothing left to test", out)

    def test_show_and_plan(self) -> None:
        code, out, _ = self.run_cli("show", "beta-tv")
        self.assertEqual(code, 0)
        self.assertIn("title: Beta Fire TV", out)

        code, _, err = self.run_cli("show", "missing-card")
        self.assertEqual(code, 1)
        self.assertIn("no try-out card", err)

        code, out, _ = self.run_cli("plan")
        self.assertEqual(code, 0)
        self.assertIn("laptop-5min", out)
        self.assertIn("fire-tv-living-room", out)
        self.assertIn("phone-qr-and-folders", out)

        code, out, _ = self.run_cli("plan", "--gear", "phone")
        self.assertEqual(code, 0)
        self.assertIn("phone-qr-and-folders", out)
        self.assertNotIn("laptop-5min", out)


class TestMutationsAndTodoCreation(TryoutTempEnv):
    def test_add_pass_fail_make_todo_skip_reset_and_export(self) -> None:
        code, out, _ = self.run_cli(
            "add",
            "delta-audio",
            "--title",
            "Delta surround playback",
            "--area",
            "audio",
            "--gear",
            "hdmi-speakers,phone",
            "--session",
            "desktop-audio-video",
            "--priority",
            "1",
            "--todos",
            "tv-live-transcode-fallback",
        )
        self.assertEqual(code, 0, out)
        self.assertTrue((self.tryout_dir / "delta-audio.md").is_file())
        self.assertEqual(self.run_cli("check")[0], 0)

        code, _, err = self.run_cli(
            "add",
            "delta-audio",
            "--title",
            "Dup",
            "--area",
            "audio",
            "--gear",
            "phone",
            "--session",
            "desktop-audio-video",
        )
        self.assertEqual(code, 1)
        self.assertIn("already exists", err)

        self.assertEqual(self.run_cli("pass", "alpha-smoke", "--note", "Looks crisp")[0], 0)
        passed = tryout.parse_card((self.tryout_dir / "alpha-smoke.md").read_text(encoding="utf-8"), "tryout/alpha-smoke.md")
        self.assertEqual(passed.status, "passed")
        self.assertIn("PASSED - Looks crisp", passed.body)

        self.assertEqual(self.run_cli("fail", "beta-tv", "--note", "Seek lagged", "--make-todo")[0], 0)
        fix_path = self.tmp / "todo" / "fix-beta-tv.md"
        self.assertTrue(fix_path.is_file())
        parsed_todo = todo.parse(fix_path.read_text(encoding="utf-8"), "todo/fix-beta-tv.md")
        self.assertIn("## Docs & ADRs to update", parsed_todo.body)

        self.assertEqual(self.run_cli("skip", "delta-audio", "--note", "No HDMI cable")[0], 0)
        self.assertEqual(self.run_cli("reset", "delta-audio")[0], 0)
        reset_card = tryout.parse_card((self.tryout_dir / "delta-audio.md").read_text(encoding="utf-8"), "tryout/delta-audio.md")
        self.assertEqual(reset_card.status, "untested")
        self.assertEqual(reset_card.last_tested, "")

        html_out = self.tmp / "out" / "tryouts.html"
        self.assertEqual(self.run_cli("export-html", str(html_out))[0], 0)
        self.assertIn("rexplayer Rig &amp; Try-Out Checklist", html_out.read_text(encoding="utf-8"))


if __name__ == "__main__":
    unittest.main()
