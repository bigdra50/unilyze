#!/usr/bin/env python3
"""Combine the viewer fragments into the two pages the build embeds.

Inputs:  Templates/viewer/{index.html,toolbar.html,panels.html,overlays.html,styles.css,main.js}
         Templates/serve/index.html
Output:  $1/viewer.html (single file), $1/serve-index.html (shell for unilyze serve)
"""
import pathlib
import sys

here = pathlib.Path(__file__).parent
out_dir = pathlib.Path(sys.argv[1])


def read(name):
    return (here / name).read_text(encoding="utf-8")


def combine(shell_name):
    page = read(shell_name)
    for part in ("toolbar", "panels", "overlays"):
        page = page.replace(f"<!--__VIEWER_{part.upper()}__-->\n", read(f"{part}.html"))
    return page


viewer = (
    combine("index.html")
    .replace("/*__VIEWER_STYLES__*/", read("styles.css"))
    .replace("//__VIEWER_MAIN_JS__", read("main.js"))
)
(out_dir / "viewer.html").write_text(viewer, encoding="utf-8")
(out_dir / "serve-index.html").write_text(combine("../serve/index.html"), encoding="utf-8")
