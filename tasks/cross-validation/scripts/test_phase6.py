"""Run with: uv run --with scipy python -m unittest discover -s tasks/cross-validation/scripts"""

import subprocess
import tempfile
import unittest
from pathlib import Path

from phase6_bugfix_density import run_git_commits, validate_heuristic
from phase6_common import find_repo_subdir, resolve_change_count


class ChangeCounts(unittest.TestCase):
    def test_project_in_a_subfolder(self) -> None:
        counts = {"src/Game/Assets/Foo.cs": 3, "old/Foo.cs": 7}
        with tempfile.TemporaryDirectory() as tmp:
            repo = Path(tmp)
            (repo / "src" / "Game").mkdir(parents=True)
            for project in (str(repo / "src" / "Game"), "/other/checkout/src/Game"):
                with self.subTest(project=project):
                    subdir = find_repo_subdir(project, repo)
                    self.assertEqual(subdir, "src/Game")
                    self.assertEqual(resolve_change_count(f"{project}/Assets/Foo.cs", project, subdir, counts), 3)
                    self.assertEqual(resolve_change_count(f"{project}/Assets/Bar/Foo.cs", project, subdir, counts), 0)
            self.assertEqual(find_repo_subdir(tmp, repo), "")

    def test_commits_that_are_not_bugfixes_are_sampled(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            git = ["git", "-C", tmp, "-c", "user.name=t", "-c", "user.email=t@example.com"]
            subprocess.run([*git, "init", "-q"], check=True)
            for subject in ("add feature", "fix crash"):
                (Path(tmp) / "\u65e5.cs").write_text(subject)
                subprocess.run([*git, "add", "."], check=True)
                subprocess.run([*git, "commit", "-qm", subject], check=True)
            commits = run_git_commits(Path(tmp))
        self.assertEqual(commits[0].files, ("\u65e5.cs",))
        self.assertEqual(validate_heuristic(commits)["negative_sample_size"], 1)


if __name__ == "__main__":
    unittest.main()
