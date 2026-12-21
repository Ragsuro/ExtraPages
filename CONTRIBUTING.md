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
- Installs `ExtraPages.dll` and everything in `assets\` into your game, so you can test right away.
- Creates **`dist\ExtraPages.zip`**, the file players download.

## Testing
- **Training** is offline: the other characters are dummies your PC runs as the host. Mod roles appear there too. Their rows are in the Role tab of the Training settings, as in a room.
- **A private room with a second PC** is the only way to test anything networked (host vs. client, two real players).
- Every patch logs `Patched X.Y` at startup in `BepInEx\LogOutput.log`. A missing line means a game update changed that method.

## Release
1. Bump `Version` in `Plugin.cs`. Players compare it in rooms, so bump it for every release.
2. Close the game and run `powershell -ExecutionPolicy Bypass -File release.ps1`. It builds the mod and the launcher (see `launcher/README.md`) and lists the files to attach.
3. On GitHub: **Releases** → **Draft a new release**. Make a tag like `v0.2.0` and attach `dist\ExtraPages.zip`, `dist\ExtraPagesLauncher.exe` and `dist\ExtraPagesLauncher-linux`. Don't tick "Set as a pre-release": the launcher only sees full releases, and downloads `ExtraPages.zip` by that name.

## Layout
The C# sources (`.cs` files) are all in `src/`: `Plugin.cs` at the top, then `Core/` (frameworks and settings), `Roles/` (each role's own mechanics), `Gameplay/` (changes for everyone) and `UI/` (cards and cosmetics).

| Path | What it is |
|---|---|
| `Plugin.cs` | Entry point and settings; name tags and intro text; the per-frame loop (once a second: find players, hand out roles, refresh abilities). |
| `Core/Roles.cs` | **The list of roles.** Add new roles here. |
| `Core/CustomRole.cs` | Role framework: handing roles out, names, cards, and who picked what. |
| `Core/Ability.cs` | Ability framework: copies the game's HUD button, and handles the icon, key, click, cooldown and uses. |
| `Core/RoomRoleSettings.cs` | The mod's room and Training settings: a Disabled/Enabled/Random row for each role (Role tab), and each role's own settings in the Mod tab (`Counters`: add a line there and its texts in `en.txt`). |
| `Core/Net.cs`, `Core/Players.cs`, `Core/Assets.cs` | Shared helpers: values shared with the room (`Net.Get`, `Net.Set`), questions about players (`IsL`, `IsKiraTeam`, `ById`), loading the mod's files. |
| `Core/VersionCheck.cs` | Shows in private rooms whether everyone has the same mod version. |
| `Roles/` | Each role's own mechanics, one file per role: L's Profile, Matsuda's gun, Mello's conceal carry, Naomi's fake ID, Raye (Naomi's notebook, their intro and arrows), the Successor, Takada's scrap and witnesses. |
| `Gameplay/DeathDelay.cs` | Delayed Death Note kills. |
| `Gameplay/WatariEvidence.cs` | Lets Watari take vindicating evidence. |
| `Gameplay/FirstPerson.cs` | First-person view, in Training and private rooms. |
| `UI/` | Role cards (Training and role selection), hints, loading screen, menu background, opening movie. |
| `assets/icons/` | Ability icons: white PNGs, which the game tints. |
| `assets/loading/` | Loading screen images. One is picked at random together with the game's own tips (`UI/LoadingScreen.cs`, which also holds the mod's tip lines). |
| `assets/hints/hints.txt` | Hint lines, plus one section per mod role. |
| `assets/letters/` | Player badges K to P (our own art), for if lobbies ever grow past 10. Not used yet. |
| `assets/cutin/`, `assets/menu/`, `assets/opening/`, `assets/sounds/` | The Successor's cut-in, the menu background frames, the opening movie, Matsuda's gunshot. |
| `CLAUDE.md`, `.claude/skills/dnkw-modding/` | Guide to the game's internals and how to patch them (for people and for Claude Code). `scripts/decompile.ps1` there decompiles the game into `decompiled/`, which is git-ignored. |

The release zip is laid out like the game folder, so players drag its contents straight in. It holds BepInEx 6.0.0-be.793 (copied from your install, without the interop, cache, config and logs it generated) and the mod.

## Adding a role
Add an entry to `Core/Roles.cs`, following Misa Amane:

```cs
internal static readonly CustomRole Misa = CustomRole.Add(new CustomRole
{
    Name = "Misa Amane",
    BaseRole = EPlayerRoleDetail.KillerHelp,     // what the game treats the player as
    NoCard = true,                               // handed out at random, no role-selection card
    Abilities = { ShinigamiEyesAbility(cooldown: 0f, usesPerMatch: 1) },
});
```

Then add its name and description to `assets/lang/en.txt`: `MisaAmane.name = ...` and `MisaAmane.desc = ...` (the role's `Key` or `Name` without spaces or apostrophes). Ability names go there too, as `ability.<Name without spaces>`.

That's all. The role automatically gets:
- a Disabled/Enabled/Random line in the settings file and a row in the room and Training settings,
- handed out by the host as the match starts, to one random free player of the base role (in a random role order, so no role always gets first pick). Without `NoCard`, it also gets a card in the Training menu and in role selection, and a player who picked that card gets it,
- its name on the name tag and in the start-of-match intro,
- its ability buttons, shown only to the player who has the role.

The host stores who has each role in a `mod_holder:<role>` room property, so every PC knows. `Roles.Naomi.ActorId` and `Roles.Naomi.Has(player)` read it.

**Changing one of the game's own roles** (no card, no handing out): set `Upgrades` instead of `BaseRole`, e.g. `Upgrades = new[] { EPlayerRoleDetail.KillerHelp }`. Every player of those roles gets its abilities; the name stays the game's.

**Testing a `NoCard` role in Training:** set `InTraining = true` to give it a Training card anyway.

**Abilities:** `UsesPerMatch` limits uses (0 = unlimited); `SharedUses` makes them shared by everyone with the role. `Key` is a default: the settings file gets a `[<role name>]` section where players can change it. `Cooldown` (seconds) is fixed in code, so it's the same for everyone on a version. `Use` gets your own player and returns a message to show, or `null` if nothing happened (then there's no cooldown). `CanUse` is optional (default: you're alive). Put a white PNG icon in `assets/icons/`. Each ability goes in the next free HUD slot to the left of Action.

The effect itself is up to you, usually in the role's file in `Roles/`. Info-only effects (like Misa's eyes) run on the player's own PC. Effects that change the game, like killing or arresting, have to be carried out by the host (or the PC that owns the object) and need networking code. Read the `dnkw-modding` skill first: it explains the game's Send/On message pairs and who runs what.

**Clean up between matches:** give your feature a `ResetMatch()` and call it from the reset line in `Plugin.Refresh`. The host clears its `mod_*` room properties there with `Net.Clear`.

## Text and translations
Every line players see is in `assets/lang/en.txt` as `key = text`. In code, use `Lang.T("key")`, or `Lang.T("key", name, number)` to fill `{0}`, `{1}`. Never write player-facing English in a `.cs` file.

The mod follows the game's language setting. A translation is a copy of `en.txt` named after the language (`ja`, `fr`, `it`, `de`, `es`, `ko`, `zh_TW`), with only the text after ` = ` translated; lines it leaves out stay English. The file's header explains this for translators. Role hints (`hint.<role>.N`) are in the language files too. The game's own hints are separate: `assets/hints/hints.txt` replaces them in English, and `hints.<language>.txt` is used for another language (without one, the game's own translated hints stay).

## Rules
- Features run only offline (Training) or in private rooms (`ShinigamiBehaviour.InPrivateRoom`). Keep it that way.
- One feature per `[HarmonyPatch]` class: `Plugin.Load` patches them one at a time, so a game update that breaks one patch only loses that feature.
- Shared mod state goes in Photon custom properties named `mod_*` (room properties for match state the host owns, player properties for per-player choices). Don't use Photon event codes below 200: the game uses them.
- Never commit game files, `BepInEx\interop` DLLs, extracted game art (keep it in the git-ignored `extracted/`) or `decompiled/`.
