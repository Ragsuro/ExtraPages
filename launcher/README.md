# Extra Pages launcher

A small app for players: it finds the game through Steam, installs or updates the mod from the latest GitHub release,
starts the game, and can repair or uninstall the mod. It runs on Windows and Linux (built with [Avalonia](https://avaloniaui.net)).

It's separate from the mod: the mod's own build (`dotnet build` in the repo root) ignores this folder.

## Files
| File | What's in it |
|---|---|
| `Launcher.cs` | The window: layout, menu, buttons. |
| `Game.cs` | Everything done to the game folder: finding it, versions, download, install, uninstall, Play. |
| `ExtraPagesLauncher.csproj` | Project settings: one self-contained file per OS. |
| `art/` | `logo.png`, `background.png` and the icon (`icon.png` for the window, `icon.ico` for the Windows .exe), the game's official art. **Not committed** (git-ignored): put them there yourself. Without them the launcher uses plain colors. |

## Building
Run `release.ps1` in the repo root. It builds the mod and both launchers and puts every release file in `dist\`.

## How it finds things
- **The installed version:** the mod DLL's product version, which `ExtraPages.csproj` takes from `Plugin.Version`.
- **Updates:** the latest non-prerelease on GitHub, and its `ExtraPages.zip`. Keep that file name.
- **Its own updates:** releases that have a newer launcher attached. It has the mod's version (`Plugin.Version`), stamped in when it's built. A pre-release launcher is also offered pre-releases, a stable one only stable releases. The player clicks to update; the new file replaces the old one and starts.
- **Players' music:** installing, updating and repairing replace the mod's own files but keep `assets/music`. Uninstalling deletes it.
- **Its own settings** (the "Show launcher" box, a game folder picked by hand): `%AppData%\ExtraPages` on Windows, `~/.config/ExtraPages` on Linux.
