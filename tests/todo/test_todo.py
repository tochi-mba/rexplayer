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
import unittest.mock
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "scripts"))
import todo  # noqa: E402

NOW = dt.datetime(2026, 12, 8, 12, 0, tzinfo=dt.timezone.utc)

TASK = """---
id: {id}
title: Do the thing
status: {status}
priority: {priority}
area: lab
files: []
depends: [{depends}]
added: 2026-12-01
---
What is wanted, and what done looks like.

## Docs & ADRs to update

No documentation changes for this internal test task.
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
        (self.root / "todo" / "README.md").write_text("the list\n")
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
        self.assertIn("taken by ana", out, "a claim is seen from every worktree at once")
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
        self.assertNotIn("first", out, "deleted on main: done, though this branch still has it")
        # A task this branch adds shows, marked as new.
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
        self.assertIn("claimed second", out, "the next free one")
        code, out, _ = self.run_todo("next")
        self.assertEqual(code, 1)
        self.assertIn("nothing free", out)


class Claiming(Repo):
    def test_two_agents_racing_for_one_task_cannot_both_win(self) -> None:
        results: list[int] = []

        def go(owner: str, where: Path) -> None:
            with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(
                io.StringIO()
            ):
                results.append(
                    todo.main(["-C", str(where), "claim", "first", "--owner", owner], now=NOW)
                )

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
        # A claim from a worktree that is gone is stale at once.
        self.run_todo("claim", "second", "--owner", "gone", where=self.other)
        sh(self.root, "worktree", "remove", "--force", str(self.other))
        self.assertEqual(self.run_todo("claim", "second", "--owner", "here")[0], 0)
        # A claim file that cannot be read is stale too.
        claims = todo.claims_dir(self.root)
        (claims / "first.json").write_text("not json")
        self.assertTrue(todo.stale(todo.read_claim(self.root, "first") or {}, NOW))
        self.assertTrue(todo.stale({"owner": "x"}, NOW), "no time: stale")
        # Someone mid-takeover holds the lock: the stale claim is not taken twice.
        lock = claims / ".first.lock"
        lock.write_text("")
        self.assertEqual(self.run_todo("claim", "first", "--owner", "late")[0], 1)
        # A lock left by an agent that died mid-takeover runs out.
        old = time.time() - 60
        os.utime(lock, (old, old))
        self.assertEqual(self.run_todo("claim", "first", "--owner", "late")[0], 0)
        self.assertFalse(lock.exists())
        self.assertEqual(sorted(p.name for p in claims.iterdir()), ["first.json", "second.json"])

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


class Writing(Repo):
    def test_add_writes_a_well_formed_task_and_refuses_a_taken_id(self) -> None:
        code, out, _ = self.run_todo(
            "add", "new-thing", "--title", "A new thing", "--area", "lab",
            "--priority", "3", "--files", "todo", "--body", "Wanted: it. Done: tested.",
        )
        self.assertEqual(code, 0, out)
        text = (self.root / "todo" / "new-thing.md").read_text()
        self.assertEqual(todo.parse(text, "todo/new-thing.md").priority, 3)
        self.assertEqual(self.run_todo("check")[0], 0)
        _, _, err = self.run_todo("add", "first", "--title", "t", "--area", "a", "--body", "b")
        self.assertIn("taken", err)
        _, _, err = self.run_todo("add", "Bad Id", "--title", "t", "--area", "a", "--body", "b")
        self.assertIn("lower-case", err)
        _, _, err = self.run_todo(
            "add", "fine-id", "--title", "t", "--area", "a", "--priority", "7", "--body", "b"
        )
        self.assertIn("priority", err)
        # Done on main once: its id is not used again.
        (self.root / "todo" / "second.md").unlink()
        self.commit("second done")
        _, _, err = self.run_todo("add", "second", "--title", "t", "--area", "a", "--body", "b")
        self.assertIn("taken", err)

    def test_done_deletes_the_file_and_the_claim(self) -> None:
        self.run_todo("claim", "first", "--owner", "ana")
        code, out, _ = self.run_todo("done", "first")
        self.assertEqual(code, 0)
        self.assertFalse((self.root / "todo" / "first.md").exists())
        self.assertIsNone(todo.read_claim(self.root, "first"))
        self.assertEqual(self.run_todo("done", "first")[0], 1)

    def test_done_frees_the_tasks_that_waited_on_it(self) -> None:
        self.write("after", task_text("after", depends="first, second"))
        self.assertEqual(self.run_todo("done", "first")[0], 0)
        text = (self.root / "todo" / "after.md").read_text(encoding="utf-8")
        self.assertIn("depends: [second]", text)
        self.assertEqual(self.run_todo("check")[0], 0)


class Checking(Repo):
    def test_check_requires_a_documentation_section(self) -> None:
        self.write("first", task_text("first").split("## Docs & ADRs to update")[0])
        code, _, err = self.run_todo("check")
        self.assertEqual(code, 1)
        self.assertIn("todo/first.md: add a '## Docs & ADRs to update' section", err)

    def test_check_names_every_problem(self) -> None:
        self.assertEqual(self.run_todo("check")[0], 0)
        bad = {
            "no-header": "no header\n",
            "wrong-name": task_text("other-name"),
            "bad-status": task_text("bad-status", status="doing"),
            "bad-key": "---\nid: bad-key\nowner: me\n---\nx\n",
            "twice": "---\nid: twice\nid: twice\n---\nx\n",
            "bad-list": task_text("bad-list").replace("files: []", "files: a"),
            "missing": "---\nid: missing\n---\nx\n",
            "bad-priority": task_text("bad-priority").replace("priority: 2", "priority: x"),
            "no-body": task_text("no-body").split("---\nWhat")[0] + "---\n",
            "bad-date": task_text("bad-date").replace("2026-12-01", "soon"),
            "not-ascii": task_text("not-ascii").replace("thing", "thïng"),
            "waits": task_text("waits", depends="ghost"),
            "missing-file": task_text("missing-file").replace("files: []", "files: [nope.rs]"),
        }
        for tid, text in bad.items():
            self.write(tid, text)
        code, _, err = self.run_todo("check")
        self.assertEqual(code, 1)
        for words in (
            "--- header", "does not match", "status is", "expected one of", "given twice",
            "is a list", "missing", "priority is", "say what is wanted", "a date", "ASCII",
            "ghost, which is not a task", "nope.rs does not exist",
        ):
            self.assertIn(words, err)

    def test_a_task_written_by_render_parses_back(self) -> None:
        t = todo.Task("a-b", "T", "open", 1, "lab", "2026-12-01", ["x"], ["c"], "Body.")
        back = todo.parse(todo.render(t), "todo/a-b.md")
        self.assertEqual((back.files, back.depends, back.body), (["x"], ["c"], "Body."))

    def test_a_repository_without_main_or_a_list(self) -> None:
        sh(self.root, "branch", "-m", "main", "trunk")
        shutil.rmtree(self.root / "todo")
        self.assertEqual(todo.all_tasks(self.root), {})
        _, out, _ = self.run_todo("list")
        self.assertIn("nothing to do", out)
        self.assertEqual(self.run_todo("check")[0], 0)
        self.assertFalse(todo.finished_on_main(self.root, "first"))
        code, _, err = self.run_todo("list", where=self.tmp)
        self.assertEqual(code, 1, "not a repository")


class Remote(Repo):
    """The list is the remote's `main`, not a local `main` nobody pulls."""

    def clone(self) -> Path:
        clone = self.tmp / "clone"
        sh(self.tmp, "clone", "-q", str(self.root), str(clone))
        sh(clone, "config", "user.email", "t@example.com")
        sh(clone, "config", "user.name", "t")
        sh(clone, "config", "commit.gpgsign", "false")
        return clone

    def test_the_list_is_read_from_origin_main_and_sync_fetches_it(self) -> None:
        clone = self.clone()
        self.write("third", task_text("third"))
        (self.root / "todo" / "first.md").unlink()
        self.commit("third added, first done")
        sh(clone, "fetch", "-q", "origin")
        self.assertEqual(todo.base_ref(clone), "origin/main")
        _, out, _ = self.run_todo("list", where=clone)
        self.assertIn("third", out, "on origin/main, though the local main is behind")
        self.assertNotIn("first", out, "done on origin/main")
        self.assertNotIn("new on this branch", out)
        self.write("fourth", task_text("fourth"))
        self.commit("fourth added")
        code, out, _ = self.run_todo("sync", where=clone)
        self.assertEqual(code, 0)
        self.assertIn("origin/main (3 tasks there)", out)
        _, out, _ = self.run_todo("list", where=clone)
        self.assertIn("fourth", out)

    def test_a_local_main_that_is_ahead_wins_and_the_base_can_be_named(self) -> None:
        clone = self.clone()
        self.write("local", task_text("local"), where=clone)
        self.commit("not pushed yet", where=clone)
        self.assertEqual(todo.base_ref(clone), "main")
        todo.base_ref.cache_clear()
        # Restoring the whole process environment drops empty Git config values on Windows.
        with unittest.mock.patch.object(todo.os, "environ", {**os.environ, "REXPLAYER_TODO_BASE": "origin/main"}):
            self.assertEqual(todo.base_ref(clone), "origin/main")
        todo.base_ref.cache_clear()
        with unittest.mock.patch.object(todo.os, "environ", {**os.environ, "REXPLAYER_TODO_BASE": "nowhere"}):
            code, _, err = self.run_todo("list", where=clone)
        self.assertEqual(code, 1)
        self.assertIn("REXPLAYER_TODO_BASE", err)
        todo.base_ref.cache_clear()
        # No remote at all: sync says so.
        self.assertEqual(self.run_todo("sync")[0], 1)


class ClaimsEnd(Repo):
    """A claim ends by itself when git shows its work is over."""

    def test_a_claim_holds_on_a_new_branch_and_ends_once_the_branch_is_merged(self) -> None:
        self.assertEqual(self.run_todo("claim", "second", "--owner", "ana", where=self.other)[0], 0)
        _, out, _ = self.run_todo("list")
        self.assertIn("taken by ana", out, "a branch just cut from main has not been merged")
        (self.other / "work.txt").write_text("work\n")
        self.commit("work", where=self.other)
        _, out, _ = self.run_todo("list")
        self.assertIn("taken by ana", out, "work main does not have yet")
        sh(self.root, "merge", "-q", "work")
        _, out, _ = self.run_todo("list")
        self.assertIn("stale claim by ana (its branch is merged)", out)
        _, out, _ = self.run_todo("show", "second")
        self.assertIn("(stale: its branch is merged)", out)
        self.assertEqual(self.run_todo("claim", "second", "--owner", "bo")[0], 0)

    def test_a_claim_ends_when_its_branch_is_gone(self) -> None:
        self.run_todo("claim", "second", "--owner", "ana", where=self.other)
        sh(self.other, "checkout", "-q", "--detach")
        sh(self.root, "branch", "-q", "-D", "work")
        _, out, _ = self.run_todo("list")
        self.assertIn("stale claim by ana (its branch is gone)", out)

    def test_an_old_claim_without_a_head_goes_by_the_time_of_the_last_commit(self) -> None:
        real = dt.datetime.now(dt.timezone.utc)
        claim = {"owner": "old", "branch": "work", "worktree": str(self.other)}
        before = {**claim, "at": (real - dt.timedelta(hours=1)).isoformat(timespec="seconds")}
        after = {**claim, "at": (real + dt.timedelta(hours=1)).isoformat(timespec="seconds")}
        self.assertEqual(todo.stale_why(before, real, self.root), "its branch is merged")
        self.assertIsNone(todo.stale_why(after, real, self.root), "nothing committed since")
        self.assertIsNone(todo.stale_why(before, real), "without a repository only time counts")

    def test_prune_drops_claims_on_done_tasks_and_stale_ones_only(self) -> None:
        self.run_todo("claim", "first", "--owner", "ana")
        self.run_todo("claim", "second", "--owner", "bo")
        self.assertIn("no claims to drop", self.run_todo("prune")[1])
        (self.root / "todo" / "first.md").unlink()
        self.commit("first done, its claim left behind")
        claims = todo.claims_dir(self.root)
        # A task another branch added is not on this one: its claim is not ours to drop.
        (claims / "elsewhere.json").write_text(
            '{"owner": "cy", "at": "%s"}' % NOW.isoformat(timespec="seconds")
        )
        _, out, _ = self.run_todo("prune", "--dry-run")
        self.assertIn("would drop first (ana): its task is done", out)
        self.assertTrue((claims / "first.json").exists())
        _, out, _ = self.run_todo("prune")
        self.assertIn("dropped first (ana)", out)
        self.assertEqual(
            sorted(p.name for p in claims.iterdir()), ["elsewhere.json", "second.json"]
        )
        _, out, _ = self.run_todo("prune", now=NOW + dt.timedelta(days=30))
        self.assertIn("dropped second (bo): older than 7 days", out)


class Elsewhere(Repo):
    def test_a_task_an_unmerged_branch_deletes_is_being_finished_there(self) -> None:
        self.assertEqual(self.run_todo("done", "first", where=self.other)[0], 0)
        self.commit("first done on work", where=self.other)
        _, out, _ = self.run_todo("list")
        self.assertIn("being finished on work", out)
        _, out, _ = self.run_todo("list", "--free")
        self.assertNotIn("first", out)
        _, out, _ = self.run_todo("show", "first")
        self.assertIn("being finished on work, which is not merged yet", out)
        _, out, _ = self.run_todo("next")
        self.assertIn("id: second", out, "the first one is someone's already")
        # It can still be taken by name, with a word of warning.
        code, out, _ = self.run_todo("claim", "first", "--owner", "bo")
        self.assertEqual(code, 0)
        self.assertIn("work already deletes this task", out)
        # The branch that does the work does not see its own deletion as someone else's.
        _, out, _ = self.run_todo("list", where=self.other)
        self.assertNotIn("being finished", out)


class States(Repo):
    def test_list_says_what_a_task_waits_for_and_counts(self) -> None:
        self.write("after", task_text("after", depends="first"))
        self.write("parked", task_text("parked", status="later"))
        self.run_todo("claim", "second", "--owner", "ana")
        _, out, _ = self.run_todo("list")
        self.assertIn("waits for first", out)
        self.assertIn("[lab] later", out)
        self.assertIn("4 tasks: 1 free, 1 waiting, 1 later, 1 taken", out)
        _, out, _ = self.run_todo("list", "--json")
        self.assertIn('"kind": "waiting"', out)
        _, out, _ = self.run_todo("list", "--mine", "--owner", "ana")
        self.assertIn("second", out)
        self.assertNotIn("first", out)
        self.assertIn("nothing to do", self.run_todo("list", "--mine", "--owner", "bo")[1])

    def test_a_task_for_later_is_not_handed_out_until_it_is_opened(self) -> None:
        self.write("parked", task_text("parked", status="later", priority=1))
        code, _, err = self.run_todo("claim", "parked")
        self.assertEqual(code, 1)
        self.assertIn("for later", err)
        _, out, _ = self.run_todo("list", "--free")
        self.assertNotIn("parked", out)
        self.assertEqual(self.run_todo("set", "parked", "--status", "open")[0], 0)
        self.assertEqual(self.run_todo("claim", "parked", "--owner", "ana")[0], 0)

    def test_set_and_note_rewrite_the_task_file(self) -> None:
        code, out, _ = self.run_todo("set", "second", "--priority", "1", "--area", "site", "--title", "New")
        self.assertEqual(code, 0)
        self.assertIn("priority 1, area site, title New", out)
        task = todo.parse((self.root / "todo" / "second.md").read_text(), "todo/second.md")
        self.assertEqual((task.priority, task.area, task.title), (1, "site", "New"))
        self.assertIn("nothing to set", self.run_todo("set", "second")[2])
        self.assertIn("priority is", self.run_todo("set", "second", "--priority", "9")[2])
        self.assertIn("not in this checkout", self.run_todo("set", "nope", "--priority", "1")[2])
        code, _, _ = self.run_todo("note", "second", "Stopped at the parser.", "--owner", "ana")
        self.assertEqual(code, 0)
        text = (self.root / "todo" / "second.md").read_text()
        self.assertIn("What is wanted", text)
        self.assertTrue(text.endswith("Note (2026-12-08, ana): Stopped at the parser.\n"))
        self.assertIn("ASCII", self.run_todo("note", "second", "caf\u00e9")[2])
        self.assertEqual(self.run_todo("check")[0], 0)

    def test_areas_are_counted_and_near_twins_are_refused(self) -> None:
        _, out, _ = self.run_todo("areas")
        self.assertIn("2  lab", out)
        self.write("twin", task_text("twin").replace("area: lab", "area: labs"))
        code, _, err = self.run_todo("check")
        self.assertEqual(code, 1)
        self.assertIn("areas lab and labs are both used", err)


if __name__ == "__main__":
    unittest.main()
