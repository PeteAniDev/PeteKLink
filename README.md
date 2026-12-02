# PeteKLink

A Windows desktop app (WPF, .NET 10) for managing repositories and Claude work. The look follows GitHub Desktop: a dark toolbar and a light body.

## Layout

| Area | What it does |
|---|---|
| **PK / Tools / Settings** | Menus in the title bar: add/remove repositories, refresh, open Explorer or a terminal, graph options |
| **Current repository** | Switch between added repositories, or add one |
| **Current version** | The version shown: the working tree, HEAD, a branch, a remote branch, a tag or a commit. Pick a branch (or tag / remote branch) first, then **Latest on &lt;branch&gt;** or a commit from its history (filter by message, hash or author; â† goes back) |
| **Compared version** | What the current version is compared with (default: HEAD), picked the same way. Changed files and folders are colored |
| **Refresh** | Reloads the repository (F5) |
| **Directory** tab | The file tree, with a filter and a "changed only" toggle |
| **History** tab | Commit history of the current version. Right-click a commit to view it, compare with it, or see its changes |
| **Graph View** | The directory as a force-directed graph. Files and open folders are circles, collapsed folders are hexagons |
| **File View** | The selected file's content, or its diff when it changed |
| **Inspector** | Details of the selected file, folder or commit |

### Graph controls

- Click a node to select it. Double-click a folder to open or close it, or double-click a file to open it in File View.
- Drag a node to move it. Drag the background to pan, and use the mouse wheel to zoom. `F` fits the graph to the view.
- Right-click a node for: **View** (File View), **Open**, **Show in Explorer**, **Copy path** (relative to the repository folder, e.g. `src\PeteKLink\App.xaml`), **Copy file path** (full path) and **Hide**. `.gitignore` files start hidden (Settings > Hide .gitignore files in graph). A hidden node (and everything under it) is greyed out in the Directory tab; select it there to show it again.
- Colors: green = added, orange = modified, red = deleted (dashed), purple = renamed.
- **File types** (top right, collapsible): every extension in the current version with its file count, most common first. Untick a type to hide its files from the graph. Right-click a type to show only that type. **Show all** and **Hide all** do what they say. The hidden types are remembered per repository. A hidden-type file selected in the Directory tab is still shown until you select another.

### Bug overlay (BUGS.md)

The **Bugs (N)** button at the top left of the Graph View (off by default) draws each bug in the repository's `BUGS.md` as a diamond: red = open, green = fixed, grey = ignored. The dropdown next to it chooses which statuses to show (Open only by default). A bug's status comes from the `##` section it is under: *Open*, *Fixed* (fixed, resolved, closed, done) or *Ignored* (ignored, won't fix, not a bug). Two layouts are read: `### 2026-11-26: Title` entries under `##` sections, or top-level `- **Title** text` bullets.

- **Links:** a bug connects to the files and folders it names in backticks, shown dashed (*mentioned*). Paths, file names, and code names like `PPLaser.Start` (matched to `PPLaser.*`) all count. Unity `.meta` files are skipped. To link something yourself, **Ctrl+drag** from the bug to a node or back, or right-click a file or folder and choose **Link to bug**. This adds it to the bug's `**Related:**` line in BUGS.md, and the link is drawn solid (*linked*). Remove it with the Ã— in the Inspector, or by clicking the bug again in **Link to bug**. A file inside a collapsed folder links to that folder.
- **Rename:** select a bug and edit its name in the Inspector, then press Enter or **Rename**. Esc undoes. Right-click > Rename, F2 or a double-click also starts a rename. Only the title in BUGS.md changes; the date and the rest of the entry stay.
- Edits re-read BUGS.md first, so changes made in an editor in the meantime are kept.

## Build and run

To get a standalone exe, run `publish.cmd`. It writes `dist\PeteKLink.exe`, a single self-contained file (about 65 MB) that runs without .NET installed. Copy it anywhere and double-click it.

For development:

```
dotnet build
dotnet run --project src/PeteKLink [path\to\repo]
```

Requires the .NET 10 SDK and `git` on the PATH. Settings are saved to `%AppData%\PeteKLink\settings.json`.

### Snapshot mode (automated visual checks)

`PeteKLink.exe <repo> --snapshot out.png [--select path] [--left history] [--center file] [--commit N] [--current REF] [--compare REF] [--hide path] [--picker -|BRANCH] [--expand changes|all] [--fit] [--size 1400x860] [--bugs open,fixed,ignored] [--bug N] [--rename-bug TEXT] [--link-bug PATH] [--unlink-bug PATH] [--hide-types .meta,.png]`
renders the window to a PNG off-screen and exits, without touching settings. The `--rename-bug`, `--link-bug` and `--unlink-bug` options **edit BUGS.md**, so only use them on a scratch copy.
