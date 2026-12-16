# Potential bugs / to review

- **Confirmed toggle untested by hand:** the right-click **Confirmed** item and the Inspector's **Mark confirmed** button were not clicked; marking and unmarking were checked through the same code (`--confirm-bug on|off`) on scratch copies of SlimeProblem's (heading) and PeteKLink's (bullet) BUGS.md, and the file came back byte-identical after unmarking. With a very light custom bug color, the white "◆ Confirmed" badge text and the inner white diamond are hard to see.
- **New-bug outline hard to see on fixed bugs:** a bug added and fixed since the compared version is a green diamond, so its green "new" outline barely shows (the Inspector's New badge still does). A bug whose title and text were both edited also counts as new.

- **Graph toolbar overlaps when the graph is narrow:** below about 700 px the top-left (Bugs / Notes) and top-right (Fit / Expand changes / Collapse all / settings) controls draw over each other.

## Fixed

- **Graph labels overlap** in dense areas. Fixed: names are placed most important first (selected/hovered, bugs and notes, root, folders, then files nearest the cursor) and a name that would overlap one already drawn is left out; hover a node to see its name.
- **Big repos: O(n²) repulsion.** Fixed: above 400 visible nodes the repulsion uses a Barnes-Hut quadtree (O(n log n)); Meowmunitions fully expanded (~1,300 files) lays out smoothly.
- **Hidden nodes are not saved.** Fixed by the per-repository remembered state: hidden nodes are saved when the app closes or another repository opens, and restored (checked with --hide / --save-state / --restore-state).
- **Bug matching: `ff.sheet` matched any `ff.*`; common names linked to nothing.** Fixed: a code reference with a member (`ff.sheet`, `Player.Jump`) only matches source files; a name with more than 3 matches links the copies nearest the bug's other links (deepest shared folder).
- **Layout blocks with mostly renamed files were ignored.** Fixed: a code block under a heading that says Layout / Structure / Files / Folders / Directory / Tree counts as a layout when any of its names exist; other blocks still need half.
- **Selected bug not restored when its title changed outside the app.** Fixed: a bug whose title is gone is found again by its (unchanged) text.
- **LFS file sizes showed the pointer's size.** Fixed: for committed versions the Inspector reads small files and shows the size an LFS pointer records, e.g. "39 KB (Git LFS)".
- **Source summaries missed modifiers on their own line and showed TODO comments.** Fixed: lines of only modifiers (`public sealed partial`) between the summary and the type are skipped; top comments starting with TODO / FIXME / region / auto-generated / linter directives are not shown.

- **Node right-click menu** is untested by hand (popups do not show in snapshots). Hide/unhide and commit comparison were checked via `--hide` / `--current` / `--compare` snapshots.
- **Bug overlay mouse and menu actions untested by hand:** Ctrl+drag linking, the status dropdown, the right-click menus, F2 and double-click rename were not clicked. Rename, link and unlink were checked through the same code paths (snapshot options on scratch copies of PeteKlip's and Plonky's BUGS.md), and the overlay was checked as rendered images.

## Ignored

- **Graph settings sliders untested by hand:** the panel was checked in snapshots (--appearance, --graph-settings, --animate); dragging the sliders, clicking swatches and the Animate button were not tried. A very high Repel force with a low Center force can push small groups far apart; Fit brings them back.
- **Markdown preview untested by hand:** link clicks (browser and in-repo), scrolling, and the Preview/Source and Fit/100% buttons were checked only in snapshots. Remote images (http) are downloaded when shown; GitHub-only syntax (alerts like [!NOTE], math, mermaid) is shown as plain text.
- **Bug status/delete menu untested by hand:** the right-click items and the Delete confirmation were not clicked; moving and deleting were checked through the same code (--bug-status / --delete-bug) on scratch copies of PeteKlip's and Plonky's BUGS.md. Reopening the last bug of a section leaves its empty heading (e.g. `## Fixed`) in place.
- **Name distance slider untested by hand:** dragging the slider and moving the mouse over the graph were not tried; the effect was checked as rendered images with a simulated cursor (--label-radius / --cursor).
- **Big CLAUDE.md sections link many files** (e.g. Meowmunitions' Architecture: ~25), which crowds the graph around that note.
- **Notes overlay clicks untested by hand:** the Notes toggle, clicking/double-clicking/right-clicking a note and the Inspector's "Mentioned in" links were not clicked. Selection and rendering were checked as images (--notes / --note N / --select) on SlimeProblem, Meowmunitions, PeteKlip and a scratch repo with a nested CLAUDE.md.
- **File types panel clicks untested by hand:** the checkboxes, right-click 'only this type', Show all / Hide all and collapsing were not clicked; hiding was checked through the same code path (--hide-types) as rendered images. The panel can cover the right edge of the graph; collapse it if so.
- **Bug overlay uses the working tree's BUGS.md** even when the current version is an older commit, so links to files missing from that version are dropped.
- **Not yet tested by hand:** the toolbar popups (repository and version pickers), dragging nodes, panning and zooming. Only snapshot renders (`--snapshot`) were checked.
- **History of the working tree** shows HEAD's log and is labeled "Working tree". It might be clearer to label it with the branch name.
- **Line endings:** CRLF/LF differences show up as whole-line changes (git's default diff); there's no "ignore whitespace" option yet.
- **Two-step version picker** clicks are untested by hand. Both steps were checked as rendered images (`--picker -` / `--picker BRANCH`), and picking was checked via `--current`.
- **Merged branches:** a branch's history follows every parent (plain `git log`), so commits merged in from other branches show up in it too. `--first-parent` would show only the branch's own line.
