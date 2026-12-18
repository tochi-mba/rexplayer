"""Tests for scripts/todo.py, on throwaway git repositories."""

from __future__ import annotations

import contextlib
import datetime as dt
import io
import os
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "scripts"))
import todo  # noqa: E402

NOW = dt.datetime(2026, 12, 18, 12, 0, tzinfo=dt.timezone.utc)

TASK = """---
id: {id}
title: Do the thing
status: {status}
priority: {priority}
area: tv
files: []
depends: [{depends}]
added: 2026-12-01
---
What is wanted, and what done looks like.

## Docs & ADRs to update

- Capability matrix: none expected.
"""


def task_text(tid: str, status: str = "open", priority: int = 2, depends: str = "") -> str:
    return TASK.format(id=tid, status=status, priority=priority, depends=depends)


def sh(cwd: Path, *args: str) -> str:
    return subprocess.run(
        ["git", *args], cwd=cwd, check=True, capture_output=True, text=True
    ).stdout


class Repo(unittest.TestCase):
    """A repository with `main` holding two tasks, and a second worktree on a branch."""

    def setUp(self) -> None:
        self.tmp = Path(tempfile.mkdtemp())
        self.root = self.tmp / "repo"
        self.root.mkdir()
        sh(self.root, "init", "-q", "-b", "main")
        sh(self.root, "config", "user.email", "t@example.com")
        sh(self.root, "config", "user.name", "t")
        sh(self.root, "config", "commit.gpgsign", "false")
        (self.root / "todo").mkdir()
        (self.root / "todo" / "README.md").write_text("the list\n", encoding="utf-8")
        self.write("first", task_text("first", priority=1))
        self.write("second", task_text("second"))
        self.commit("tasks")
        self.other = self.tmp / "other"
        sh(self.root, "worktree", "add", "-q", "-b", "work", str(self.other))

    def tearDown(self) -> None:
        shutil.rmtree(self.tmp, ignore_errors=True)

    def write(self, tid: str, text: str, where: Path | None = None) -> None:
        (where or self.root).joinpath("todo", f"{tid}.md").write_text(text, encoding="utf-8")

    def commit(self, message: str, where: Path | None = None) -> None:
        sh(where or self.root, "add", "-A")
        sh(where or self.root, "commit", "-q", "-m", message)

    def run_todo(self, *args: str, where: Path | None = None, now=NOW) -> tuple[int, str, str]:
        out, err = io.StringIO(), io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            code = todo.main(["-C", str(where or self.root), *args], now=now)
        return code, out.getvalue(), err.getvalue()


class Listing(Repo):
    def test_lists_first_things_first_with_who_has_them(self) -> None:
        code, out, _ = self.run_todo("list")
        self.assertEqual(code, 0)
        self.assertLess(out.index("first"), out.index("second"))
        self.assertEqual(self.run_todo("claim", "second", "--owner", "ana")[0], 0)
        _, out, _ = self.run_todo("list", where=self.other)
        self.assertIn("taken by ana", out)
        _, out, _ = self.run_todo("list", "--free")
        self.assertNotIn("second", out)
        _, out, _ = self.run_todo("list", "--json")
        self.assertIn('"state": "taken by ana"', out)
        _, out, _ = self.run_todo("list", "--area", "site")
        self.assertIn("nothing to do", out)

    def test_an_old_branch_sees_tasks_added_on_main_and_not_ones_done_there(self) -> None:
        self.write("third", task_text("third"))
        (self.root / "todo" / "first.md").unlink()
        self.commit("third added, first done")
        _, out, _ = self.run_todo("list", where=self.other)
        self.assertIn("third", out)
        self.assertNotIn("first", out)
        self.write("mine", task_text("mine"), where=self.other)
        _, out, _ = self.run_todo("list", where=self.other)
        self.assertIn("mine", out)
        self.assertIn("(new on this branch)", out)

    def test_show_and_next(self) -> None:
        code, out, _ = self.run_todo("show", "first")
        self.assertEqual(code, 0)
        self.assertIn("title: Do the thing", out)
        self.assertEqual(self.run_todo("show", "nope")[0], 1)
        code, out, _ = self.run_todo("next", "--claim", "--owner", "bo")
        self.assertEqual(code, 0)
        self.assertIn("claimed first", out)
        _, out, _ = self.run_todo("show", "first")
        self.assertIn('"owner": "bo"', out)
        _, out, _ = self.run_todo("next", "--claim", "--owner", "cy")
        self.assertIn("claimed second", out)
        code, out, _ = self.run_todo("next")
        self.assertEqual(code, 1)
        self.assertIn("nothing free", out)


class Claiming(Repo):
    def test_two_agents_racing_for_one_task_cannot_both_win(self) -> None:
        results: list[int] = []

        def go(owner: str, where: Path) -> None:
            with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
                results.append(todo.main(["-C", str(where), "claim", "first", "--owner", owner], now=NOW))

        threads = [
            threading.Thread(target=go, args=(f"agent{i}", self.root if i % 2 else self.other))
            for i in range(8)
        ]
        for t in threads:
            t.start()
        for t in threads:
            t.join()
        self.assertEqual(sorted(results), [0] + [1] * 7)

    def test_a_claim_is_refused_taken_given_back_and_forced(self) -> None:
        self.assertEqual(self.run_todo("claim", "first", "--owner", "ana")[0], 0)
        code, _, err = self.run_todo("claim", "first", "--owner", "bo", where=self.other)
        self.assertEqual(code, 1)
        self.assertIn("taken by ana", err)
        code, _, err = self.run_todo("release", "first", "--owner", "bo")
        self.assertEqual(code, 1)
        self.assertIn("--force", err)
        self.assertEqual(self.run_todo("release", "first", "--owner", "ana")[0], 0)
        self.assertEqual(self.run_todo("release", "first", "--owner", "ana")[0], 1)
        self.assertEqual(self.run_todo("claim", "first", "--owner", "bo")[0], 0)
        self.assertEqual(self.run_todo("release", "first", "--force", "--owner", "x")[0], 0)
        self.assertEqual(self.run_todo("claim", "nope")[0], 1)

    def test_a_stale_claim_is_shown_and_can_be_taken(self) -> None:
        self.run_todo("claim", "first", "--owner", "old", now=NOW - dt.timedelta(days=30))
        _, out, _ = self.run_todo("list")
        self.assertIn("stale claim by old", out)
        self.assertEqual(self.run_todo("claim", "first", "--owner", "new")[0], 0)
        self.run_todo("claim", "second", "--owner", "gone", where=self.other)
        sh(self.root, "worktree", "remove", "--force", str(self.other))
        self.assertEqual(self.run_todo("claim", "second", "--owner", "here")[0], 0)
        claims = todo.claims_dir(self.root)
        (claims / "first.json").write_text("not json", encoding="utf-8")
        self.assertTrue(todo.stale(todo.read_claim(self.root, "first") or {}, NOW))
        self.assertTrue(todo.stale({"owner": "x"}, NOW))
        lock = claims / ".first.lock"
        lock.write_text("", encoding="utf-8")
        self.assertEqual(self.run_todo("claim", "first", "--owner", "late")[0], 1)
        old = time.time() - 60
        os.utime(lock, (old, old))
        self.assertEqual(self.run_todo("claim", "first", "--owner", "late")[0], 0)
        self.assertFalse(lock.exists())

    def test_blocked_and_waiting_tasks_are_not_taken(self) -> None:
        self.write("later", task_text("later", depends="first"))
        self.write("stuck", task_text("stuck", status="blocked"))
        code, _, err = self.run_todo("claim", "later")
        self.assertEqual(code, 1)
        self.assertIn("waits for first", err)
        code, _, err = self.run_todo("claim", "stuck")
        self.assertIn("blocked", err)
        _, out, _ = self.run_todo("list", "--free")
        self.assertNotIn("later", out)
        self.assertNotIn("stuck", out)


class LifecycleAndValidation(Repo):
    def test_add_set_note_done_and_check(self) -> None:
        code, out, _ = self.run_todo(
            "add", "tv-captions",
            "--title", "Render WebVTT captions on TV",
            "--area", "tv",
            "--priority", "1",
            "--depends", "first",
            "--body", "Stream WebVTT captions cleanly.",
        )
        self.assertEqual(code, 0, out)
        self.assertTrue((self.root / "todo" / "tv-captions.md").is_file())
        self.assertEqual(self.run_todo("check")[0], 0)

        self.assertEqual(self.run_todo("set", "tv-captions", "--status", "later")[0], 0)
        self.assertEqual(self.run_todo("note", "tv-captions", "Deferred until release", "--owner", "qa")[0], 0)
        _, shown, _ = self.run_todo("show", "tv-captions")
        self.assertIn("Deferred until release", shown)

        self.assertEqual(self.run_todo("done", "first")[0], 0)
        self.assertFalse((self.root / "todo" / "first.md").exists())
        dep_text = (self.root / "todo" / "tv-captions.md").read_text(encoding="utf-8")
        self.assertIn("depends: []", dep_text)
        self.assertEqual(self.run_todo("check")[0], 0)

    def test_check_catches_missing_files_and_twin_areas(self) -> None:
        bad = task_text("bad-file").replace("files: []", "files: [missing/file.txt]")
        self.write("bad-file", bad)
        code, _, err = self.run_todo("check")
        self.assertEqual(code, 1)
        self.assertIn("does not exist", err)
        (self.root / "todo" / "bad-file.md").unlink()

        self.write("twin", task_text("twin").replace("area: tv", "area: tvs"))
        code, _, err = self.run_todo("check")
        self.assertEqual(code, 1)
        self.assertIn("areas tv and tvs are both used", err)

    def test_areas_and_prune(self) -> None:
        self.run_todo("claim", "first", "--owner", "old", now=NOW - dt.timedelta(days=30))
        code, out, _ = self.run_todo("areas")
        self.assertEqual(code, 0)
        self.assertIn("tv", out)
        code, out, _ = self.run_todo("prune", "--dry-run")
        self.assertEqual(code, 0)
        self.assertIn("would drop first", out)
        code, out, _ = self.run_todo("prune")
        self.assertEqual(code, 0)
        self.assertIn("dropped first", out)


if __name__ == "__main__":
    unittest.main()
