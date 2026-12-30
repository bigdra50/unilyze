#!/usr/bin/env python3
"""Shared helpers for Phase 6 CodeHealth validity analysis. Requires scipy."""

from __future__ import annotations

import json
from dataclasses import dataclass
from pathlib import Path
from typing import Iterable

from scipy import stats

DATA_DIR = Path(__file__).parent.parent / "data"
REPO_ROOT = Path(__file__).resolve().parents[3]
TMP_REPO_ROOT = Path("/tmp/cross-validation-repos")

CORPUS_PROJECTS = [
    {
        "key": "bossroom",
        "label": "BossRoom",
        "clone_dir": TMP_REPO_ROOT / "bossroom",
        "mv2_json": "unilyze-bossroom-mv2.json",
    },
    {
        "key": "hmf",
        "label": "HelloMarioFramework",
        "clone_dir": TMP_REPO_ROOT / "HelloMarioFramework",
        "mv2_json": "unilyze-hmf-mv2.json",
    },
    {
        "key": "unitask",
        "label": "UniTask",
        "clone_dir": TMP_REPO_ROOT / "UniTask",
        "mv2_json": "unilyze-unitask-mv2.json",
    },
    {
        "key": "vcontainer",
        "label": "VContainer",
        "clone_dir": TMP_REPO_ROOT / "VContainer",
        "mv2_json": "unilyze-vcontainer-mv2.json",
    },
    {
        "key": "self",
        "label": "Unilyze (self)",
        "clone_dir": None,
        "mv2_json": "unilyze-self-mv2.json",
    },
]


@dataclass(frozen=True)
class CorrelationResult:
    n: int
    pearson_r: float
    pearson_p: float
    spearman_rho: float
    spearman_p: float


def load_unilyze_json(path: Path) -> dict:
    with path.open(encoding="utf-8") as f:
        return json.load(f)


def iter_type_metrics(data: dict) -> Iterable[dict]:
    for tm in data.get("typeMetrics", []):
        yield tm


def iter_method_rows(data: dict) -> Iterable[dict]:
    for tm in data.get("typeMetrics", []):
        for method in tm.get("methods", []):
            yield {
                "lineCount": method.get("lineCount", 0),
                "cognitiveComplexity": method.get("cognitiveComplexity", 0),
            }


def type_health_inputs(tm: dict) -> dict[str, float]:
    return {
        "avgCogCC": float(tm.get("averageCognitiveComplexity", 0)),
        "maxCogCC": float(tm.get("maxCognitiveComplexity", 0)),
        "lineCount": float(tm.get("lineCount", 0)),
        "methodCount": float(tm.get("methodCount", 0)),
        "maxNesting": float(tm.get("maxNestingDepth", 0)),
        "excessiveParams": float(tm.get("excessiveParameterMethodCount", 0)),
        "codeHealth": float(tm.get("codeHealth", 0)),
    }


def correlation_with_pvalues(x: list[float], y: list[float]) -> CorrelationResult:
    n = len(x)
    if n < 3:
        return CorrelationResult(n, float("nan"), float("nan"), float("nan"), float("nan"))

    pr, pp = stats.pearsonr(x, y)
    sr, sp = stats.spearmanr(x, y)
    return CorrelationResult(n, float(pr), float(pp), float(sr), float(sp))


def normalize_path(path: str) -> str:
    return path.replace("\\", "/").rstrip("/")


def find_repo_subdir(project_path: str, repo_path: Path) -> str:
    """Path of the analyzed project inside its repository, "" if it is the repository root.

    The JSON may come from another checkout, so fall back to the longest tail of its
    project path that is a folder of this repository.
    """
    project = Path(project_path)
    try:
        relative = project.resolve().relative_to(repo_path.resolve()).as_posix()
        return "" if relative == "." else relative
    except ValueError:
        pass
    parts = [part for part in normalize_path(project_path).split("/") if part]
    for start in range(len(parts)):
        if (repo_path / Path(*parts[start:])).is_dir():
            return "/".join(parts[start:])
    return ""


def resolve_change_count(
    file_path: str | None,
    project_path: str,
    repo_subdir: str,
    change_by_rel_path: dict[str, int],
) -> int:
    """Change count of a file; the counts are keyed by path from the repository root, like git log."""
    if not file_path:
        return 0

    prefix = normalize_path(project_path) + "/"
    relative = normalize_path(file_path)
    if relative.lower().startswith(prefix.lower()):
        relative = relative[len(prefix) :]
    key = f"{repo_subdir}/{relative}" if repo_subdir else relative
    return change_by_rel_path.get(key, 0)
