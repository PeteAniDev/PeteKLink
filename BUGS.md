# Potential bugs / to review

- **Graph labels overlap** in dense areas (e.g. a folder with 50+ files expanded). Labels have no collision avoidance yet.
- **Not yet tested by hand:** the toolbar popups (repository and version pickers), dragging nodes, panning and zooming. Only snapshot renders (`--snapshot`) were checked.
- **Big repos:** the repulsion force is O(n²) per frame. "Expand all" on a repo with thousands of files may stutter. A Barnes-Hut quadtree would fix it.
- **History of the working tree** shows HEAD's log and is labeled "Working tree". It might be clearer to label it with the branch name.
- **Line endings:** CRLF/LF differences show up as whole-line changes (git's default diff); there's no "ignore whitespace" option yet.
- **Node right-click menu** is untested by hand (popups do not show in snapshots). Hide/unhide and commit comparison were checked via `--hide` / `--current` / `--compare` snapshots.
- **Hidden nodes are not saved:** they reset when you switch repositories or restart the app (they do survive Refresh and version changes).
- **Two-step version picker** clicks are untested by hand. Both steps were checked as rendered images (`--picker -` / `--picker BRANCH`), and picking was checked via `--current`.
- **Merged branches:** a branch's history follows every parent (plain `git log`), so commits merged in from other branches show up in it too. `--first-parent` would show only the branch's own line.
- **Bug overlay mouse and menu actions untested by hand:** Ctrl+drag linking, the status dropdown, the right-click menus, F2 and double-click rename were not clicked. Rename, link and unlink were checked through the same code paths (snapshot options on scratch copies of PeteKlip's and Plonky's BUGS.md), and the overlay was checked as rendered images.
- **Bug matching is a heuristic:** a backtick mention links to at most 3 files with that name or stem; a more common name links to nothing. Short code names can match an unrelated file (e.g. `ff.sheet` matches any `ff.*`).
- **Two BUGS.md entries with the same first line:** rename/link finds an entry by its first line, so it would edit the first of the two.
- **Bug overlay uses the working tree's BUGS.md** even when the current version is an older commit, so links to files missing from that version are dropped.
- **File types panel clicks untested by hand:** the checkboxes, right-click 'only this type', Show all / Hide all and collapsing were not clicked; hiding was checked through the same code path (--hide-types) as rendered images. The panel can cover the right edge of the graph; collapse it if so.
