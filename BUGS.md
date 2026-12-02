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
