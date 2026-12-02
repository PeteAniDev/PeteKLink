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
| **File View** | The selected file's content, or its diff when it changed |
| **Inspector** | Details of the selected file, folder or commit |

### Graph controls

- Click a node to select it. Double-click a folder to open or close it, or double-click a file to open it in File View.
- Drag a node to move it. Drag the background to pan, and use the mouse wheel to zoom. `F` fits the graph to the view.
- Right-click a node for: **View** (File View), **Open**, **Show in Explorer**, **Copy path** (relative to the repository folder, e.g. `src\PeteKLink\App.xaml`), **Copy file path** (full path) and **Hide**. `.gitignore` files start hidden (Settings > Hide .gitignore files in graph). A hidden node (and everything under it) is greyed out in the Directory tab; select it there to show it again.
- Colors: green = added, orange = modified, red = deleted (dashed), purple = renamed.

## Build and run

To get a standalone exe, run `publish.cmd`. It writes `dist\PeteKLink.exe`, a single self-contained file (about 65 MB) that runs without .NET installed. Copy it anywhere and double-click it.

For development:

```
dotnet build
dotnet run --project src/PeteKLink [path\to\repo]
```

Requires the .NET 10 SDK and `git` on the PATH. Settings are saved to `%AppData%\PeteKLink\settings.json`.

### Snapshot mode (automated visual checks)

`PeteKLink.exe <repo> --snapshot out.png [--select path] [--left history] [--center file] [--commit N] [--current REF] [--compare REF] [--hide path] [--picker -|BRANCH] [--expand changes|all] [--fit] [--size 1400x860]`
renders the window to a PNG off-screen and exits, without touching settings.
