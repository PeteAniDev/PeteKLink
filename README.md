# PeteKLink

A Windows desktop app (WPF, .NET 10) for managing repositories and Claude work. The look follows GitHub Desktop: a dark toolbar and a light body.

## Layout

| Area | What it does |
|---|---|
| **PK / Tools / Settings** | Menus in the title bar: add/remove repositories, refresh, open Explorer or a terminal, graph options |
| **Current repository** | Switch between added repositories, or add one |
| **Current version** | The version shown: the working tree, HEAD, a branch, a remote branch, a tag or a commit. Pick a branch (or tag / remote branch) first, then **Latest on &lt;branch&gt;** or a commit from its history (filter by message, hash or author; ← goes back) |
| **Compared version** | What the current version is compared with (default: HEAD), picked the same way. Changed files and folders are colored |
| **Refresh** | Reloads the repository (F5) |
| **Directory** tab | The file tree, with a filter and a "changed only" toggle |
| **History** tab | Commit history of the current version. Right-click a commit to view it, compare with it, or see its changes |
| **Graph View** | The directory as a force-directed graph. Files and open folders are circles, collapsed folders are hexagons |
| **File View** | The selected file's content, or its diff when it changed. Markdown is rendered (**Preview** / **Source**), images are shown (**Fit** / **100%**), with **Before** and **After** side by side when an image changed |
| **Inspector** | Details of the selected file, folder or commit |

### Graph controls

- **Source file summary** (Inspector): a source file's own description shows under its name, as **SUMMARY**:
  - `.cs`: the `/// <summary>` of the type named like the file (else the first documented type), with the type shown above it.
  - `.py`: the module docstring.
  - JS/TS, shaders, C/C++, PowerShell and shell scripts: the comment block at the top of the file. Licence headers are skipped.
- **Markdown in File View:** **Preview** renders `.md` files GitHub-style: headings, lists, task lists, tables, quotes, code blocks, links and images. **Source** shows the text, or the diff when the file changed. The choice is remembered. Web links open in the browser; links to files in the repository select that file. Images in the Markdown are read from the version being viewed. SVG images show their alt text.
- **Images in File View:** png, jpg, gif, bmp, ico and tiff, on a checkerboard so transparency shows, with their size in pixels and bytes. **Fit** shrinks large images to the view; **100%** shows real pixels. A changed image shows the compared version (**Before**) next to the current one (**After**). Git LFS files are read from the local LFS store; one that was never downloaded can't be shown.
- Click a node to select it. Double-click a folder to open or close it, or double-click a file to open it in File View.
- Drag a node to move it. Drag the background to pan, and use the mouse wheel to zoom. `F` fits the graph to the view.
- Right-click a node for: **View** (File View), **Open**, **Show in Explorer**, **Copy path** (relative to the repository folder, e.g. `src\PeteKLink\App.xaml`), **Copy file path** (full path) and **Hide**. `.gitignore` files start hidden (Settings > Hide .gitignore files in graph). A hidden node (and everything under it) is greyed out in the Directory tab; select it there to show it again.
- Colors: green = added, orange = modified, red = deleted (dashed), purple = renamed.
- **Graph settings** (the gear button next to Collapse all): a panel of collapsible sections, all remembered.
  - **Display:** Arrows (arrowheads on links), Name distance, Node size, Link thickness, and **Animate**, which lays the graph out again from scratch.
  - **Forces:** Center force, Repel force, Link force and Link distance for the folder and file layout.
  - **Bugs** and **Notes:** each has its own node size, link thickness, link distance, link force and color. The bug color is for open bugs: fixed bugs stay green and ignored ones grey. The toolbar icons and the legend use the chosen colors.
  - **Reset to defaults** restores everything except Name distance.
- **Name distance** (in Graph settings > Display): show a node's name only while the cursor is within that many pixels of it, from 40 to 620 px. Names fade out near the edge of the range. At the far right, **All** shows every name as before; this is the default. The selected and hovered nodes always show their names. The setting is remembered.
- **File types** (top right, collapsible): every extension in the current version with its file count, most common first. Untick a type to hide its files from the graph. Right-click a type to show only that type. **Show all** and **Hide all** do what they say. The hidden types are remembered per repository. A hidden-type file selected in the Directory tab is still shown until you select another.

### Bug overlay (BUGS.md)

The **Bugs (N)** button at the top left of the Graph View (off by default) draws each bug in the repository's `BUGS.md` as a diamond: red = open, green = fixed, grey = ignored. The dropdown next to it chooses which statuses to show (Open only by default). A bug's status comes from the `##` section it is under: *Open*, *Fixed* (fixed, resolved, closed, done) or *Ignored* (ignored, won't fix, not a bug). Two layouts are read: `### 2026-11-26: Title` entries under `##` sections, or top-level `- **Title** text` bullets.

- **New bugs:** a bug that isn't in BUGS.md at the compared version gets a green outline, like an added file, and a **New** badge in the Inspector. A bug that was only renamed (same text) or moved to another section (same title) doesn't count as new. Bugs are always read from the working tree's BUGS.md.

- **Links:** a bug connects to the files and folders it names in backticks, shown dashed (*mentioned*). Paths, file names, and code names like `PPLaser.Start` (matched to `PPLaser.*`) all count. Unity `.meta` files are skipped. To link something yourself, **Ctrl+drag** from the bug to a node or back, or right-click a file or folder and choose **Link to bug**. This adds it to the bug's `**Related:**` line in BUGS.md, and the link is drawn solid (*linked*). Remove it with the × in the Inspector, or by clicking the bug again in **Link to bug**. A file inside a collapsed folder links to that folder.
- **Rename:** select a bug and edit its name in the Inspector, then press Enter or **Rename**. Esc undoes. Right-click > Rename, F2 or a double-click also starts a rename. Only the title in BUGS.md changes; the date and the rest of the entry stay.
- **Status and delete** (right-click a bug): open bugs offer **Fix** and **Ignore**, fixed bugs **Reopen** and **Ignore**, and ignored bugs **Open** and **Fix**. The entry moves in BUGS.md:
  - Fix and Ignore put it at the top of `## Fixed` / `## Ignored`, which is added at the end of the file if missing.
  - Reopen and Open put it at the top of `## Open`; a file without sections gets it at the end of its main list.
  - **Delete…** asks first, then removes the whole entry.
- **Confirmed:** mark a bug you've reproduced with right-click > **Confirmed** or **Mark confirmed** in the Inspector. This adds a `**Confirmed:** 2026-12-06` line (today's date) under the bug's title in BUGS.md; unmarking removes it. A confirmed open bug is drawn as a diamond with a smaller white diamond inside, and the Inspector shows a **◆ Confirmed** badge (hover it for the date). The mark stays with the entry when it moves between sections. A `Confirmed:` line written by hand counts too.
- Edits re-read BUGS.md first, so changes made in an editor in the meantime are kept.

### Notes overlay (CLAUDE.md)

The **Notes (N)** button next to Bugs (off by default) reads every `CLAUDE.md` in the current version: the root one and any in subfolders. Notes are read-only; nothing is written to CLAUDE.md.

- **Section notes:** each `##` / `###` section is a yellow square, linked (dotted) to the files and folders it names in backticks, with the same matching as bugs. Code blocks are left out. A nested CLAUDE.md's sections also link to its folder, and its paths are read relative to that folder. A section that names no file hangs off its CLAUDE.md. The `#` title becomes a note only if it names files.
- **File descriptions:** a tree-shaped code block (a "Layout" with lines like `SlimeManager.cs   owns all GPU buffers`) gives each listed file or folder its description. Indentation nests names under `folder/` lines. Text after two or more spaces is the description, and `A, B` or `A + B` share one description. These files get a small yellow dot. Selecting one shows the description in the Inspector's **NOTES** section, along with the sections that mention it (click one to open it).
- Selecting a note shows its heading path, source line, related files and text. Double-click (or right-click > Open CLAUDE.md) opens the file.

## Build and run

To get a standalone exe, run `publish.cmd`. It writes `dist\PeteKLink.exe`, a single self-contained file (about 65 MB) that runs without .NET installed. Copy it anywhere and double-click it.

For development:

```
dotnet build
dotnet run --project src/PeteKLink [path\to\repo]
```

Requires the .NET 10 SDK and `git` on the PATH. Settings are saved to `%AppData%\PeteKLink\settings.json` (`--data FOLDER` uses another folder).

`--embed=HWND` opens the window inside another one, without its own window buttons: that is how it becomes a tab of [PeteKToolkit](https://github.com/PeteAniDev/PeteKToolkit) (`Services/Embedding.cs`).

Each repository is reopened as it was left: current and compared versions (a commit by its hash, if it still exists), open folders in the graph and the Directory tree, hidden nodes, node positions, zoom and pan, the filter, the selected file/bug/note/commit and the active tabs. That state is saved when the app closes or another repository is opened, one file per repository in `%AppData%\PeteKLink\state\`. Pane widths are saved with the window size.

### Snapshot mode (automated visual checks)

`PeteKLink.exe <repo> --snapshot out.png [--select path] [--left history] [--center file] [--commit N] [--current REF] [--compare REF] [--hide path] [--picker -|BRANCH] [--expand changes|all] [--fit] [--size 1400x860] [--bugs open,fixed,ignored] [--bug N] [--rename-bug TEXT] [--link-bug PATH] [--unlink-bug PATH] [--bug-status open|fixed|ignored] [--confirm-bug on|off] [--delete-bug] [--restore-state FILE] [--save-state FILE] [--hide-types .meta,.png] [--notes] [--note N] [--label-radius PX] [--appearance key=value,...] [--graph-settings] [--animate] [--cursor X,Y]`
renders the window to a PNG off-screen and exits, without touching settings. The `--rename-bug`, `--link-bug`, `--unlink-bug`, `--bug-status`, `--confirm-bug` and `--delete-bug` options **edit BUGS.md**, so only use them on a scratch copy.
