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
- Installs `ExtraPages.dll` and `assets\` (icons, loading images) into your game, so you can test right away.
- Creates **`dist\ExtraPages.zip`**, the file players download.

## Release
1. Bump the version in `[BepInPlugin(...)]` in `Plugin.cs`, then build.
2. On GitHub: **Releases** â†’ **Draft a new release**. Make a tag like `v0.3.0` and attach `dist\ExtraPages.zip`.

## Layout
The C# sources (`.cs` files) are all in `src/`: `Plugin.cs` at the top, then `Core/` (frameworks and settings), `Roles/` (each role's own mechanics), `Gameplay/` (changes for everyone) and `UI/` (cards and cosmetics).

| Path | What it is |
|---|---|
| `Core/Roles.cs` | **The list of roles.** Add new roles here. |
| `Core/CustomRole.cs` | Role framework: handing roles out, names, cards, and who picked what. |
| `Core/Ability.cs` | Ability framework: copies the game's HUD button, and handles the icon, key, click and cooldown. |
| `Plugin.cs` | Entry point and settings; name tags and intro text; the per-frame loop. |
| `UI/TrainingCard.cs` / `UI/RoleSelectCard.cs` | Role cards in the Training menu and in multiplayer role selection. |
| `Core/VersionCheck.cs` | Shows in private rooms whether everyone has the same mod version. |
| `assets/icons/` | Ability icons: white PNGs, which the game tints. |
| `assets/loading/` | Loading screen images: one is picked at random per tip (`UI/LoadingScreen.cs`, which also holds the tips). |
| `installer/` | The player installer: two `.bat` files that run `setup.ps1`. |
| `CLAUDE.md`, `.claude/skills/dnkw-modding/` | Guide to the game's internals and how to patch them (for people and for Claude Code). `scripts/decompile.ps1` there decompiles the game into `decompiled/`, which is git-ignored. |

The release zip contains the `.bat` files, plus a `files\` folder holding `setup.ps1`, BepInEx 6.0.0-be.793 (copied from your install, without the interop, cache, config and logs it generated) and the mod.

## Adding a role
Add an entry to `Core/Roles.cs`, following Shinigami Eyes:

```cs
internal static readonly CustomRole Watari = CustomRole.Add(new CustomRole
{
    Name = "Watari",
    BaseRole = EPlayerRoleDetail.Investigator,   // what the game treats the player as
    Description = "...",                         // shown on the role card and in the settings file
    IntroVerb = "You are",                       // intro reads "You are Watari" (optional)
    Abilities =
    {
        new Ability { Name = "Warn", IconFile = "warn.png", Key = Key.Digit2, Cooldown = 120f, Use = me => ... },
    },
});
```

That's all. The role automatically gets:
- a card in the Training menu and in multiplayer role selection (private rooms only),
- an on/off line in the settings file,
- handed out by the host each match: to a player who picked its card when role selection is on, or to a random player of the base role when it's off,
- its name on the name tag and in the start-of-match intro,
- its ability buttons, shown only to the player who has the role.

**Changing one of the game's own roles** (no card): set `Upgrades` instead of `BaseRole`, e.g. `Upgrades = new[] { EPlayerRoleDetail.KillerHelp }`. Every player of those roles gets its abilities; the name stays the game's. See `KiraFollower` in `Roles.cs`.

**Abilities:** `UsesPerMatch` limits uses (0 = unlimited). `Key` is a default: the settings file gets a `[<role name>]` section where players can change it. `Cooldown` (seconds) is fixed in code, so it's the same for everyone on a version. `Use` gets your own player and returns a message to show, or `null` if nothing happened (then there's no cooldown). `CanUse` is optional (default: you're alive). Put a white PNG icon in `assets/icons/`. Each ability goes in the next free HUD slot to the left of Action.

The effect itself is up to you. Info-only effects (like Shinigami Eyes) run on the player's own PC. Effects that change the game, like killing or arresting, have to be carried out by the host and need networking code.

## Rules
- Features run only offline (Training) or in private rooms (`ShinigamiBehaviour.InPrivateRoom`). Keep it that way.
- Never commit game files, `BepInEx\interop` DLLs or extracted game art.
