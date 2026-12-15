# Working on Extra Pages

## Setup
1. Install the mod in your game the normal way (see README), and launch the game once. That generates `BepInEx\interop`, which the build compiles against.
2. Install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).
3. Clone this repository anywhere.
4. The build looks for the game in Steam's main library. If your game is on another drive, create `ExtraPages.csproj.user` next to `ExtraPages.csproj` (git ignores it):
   ```xml
   <Project>
     <PropertyGroup>
       <GameDir>D:\SteamLibrary\steamapps\common\DEATH NOTE Killer Within</GameDir>
     </PropertyGroup>
   </Project>
   ```

## Build
Close the game first, because a running game locks the DLL. Then run:
```
dotnet build -c Release
```
This does two things:
- Installs `ExtraPages.dll` and `icons\` into your game, so you can test right away.
- Creates **`dist\ExtraPages.zip`**, the file players download.

## Release
1. Bump the version in `[BepInPlugin(...)]` in `Plugin.cs`, then build.
2. On GitHub: **Releases** → **Draft a new release**. Make a tag like `v0.3.0` and attach `dist\ExtraPages.zip`.

## Layout
| Path | What it is |
|---|---|
| `Plugin.cs` | Entry point and settings; the Shinigami Eyes role. |
| `Ability.cs` | Ability framework: copies the game's HUD button, and handles the icon, key, click and cooldown. |
| `TrainingCard.cs` | The Shinigami Eyes card in the Training menu. |
| `icons/` | Ability icons: white PNGs, which the game tints. |
| `installer/` | The player installer: two `.bat` files that run `setup.ps1`. |

The release zip contains the `.bat` files, plus a `files\` folder holding `setup.ps1`, BepInEx 6.0.0-be.793 (copied from your install, without the interop, cache, config and logs it generated) and the mod.

## Adding an ability
Add an entry to `Ability.All`, following the Shinigami Eyes one in `Plugin.cs`. Give it a name, an icon file, a key, a cooldown, who can use it (`CanUse`), and what it does (`Use`, which returns a message, or `null` if nothing happened).

## Rules
- Features run only offline (Training) or in private rooms (`ShinigamiBehaviour.InPrivateRoom`). Keep it that way.
- Never commit game files, `BepInEx\interop` DLLs or extracted game art.
