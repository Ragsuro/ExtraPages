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
3. On GitHub: **Releases** → **Draft a new release**. Make a tag like `v0.2.0` and attach `dist\ExtraPages.zip`, `dist\ExtraPagesLauncher.exe` and `dist\ExtraPagesLauncher-linux`. Keep those file names: the launcher downloads the mod and its own updates by them, and compares the tag with its version, so the tag must match `Version`. For a test build, tick "Set as a pre-release": the launcher then lists it under **Versions** but doesn't offer it as an update to players on a stable version.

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
| `Roles/` | Each role's own mechanics, one file per role: L's Profile, Matsuda's gun, Mello's conceal carry and audible shot, Naomi's fake ID, Raye (Naomi's notebook, their intro and arrows), the Successor, Takada's scrap, Watari taking vindicating evidence. |
| `Gameplay/DeathDelay.cs` | Delayed Death Note kills. |
| `Gameplay/NpcTestimony.cs` | Testimonies the mod gives NPCs (Takada's paper, Mello's gunshot), from talking to the NPC to the meeting chat. |
| `Gameplay/TeamProgress.cs` | The team progress multipliers: investigator kills, Command Cards, joint investigations. |
| `Gameplay/Blackout.cs` | Team Kira's Blackout Command Card: the card, the dark screen, and L and Watari's locked transceiver and cameras. |
| `Gameplay/Sprint.cs` | Left Shift to run, and the stamina bar. |
| `Gameplay/FirstPerson.cs` | First-person view, in Training and private rooms. |
| `UI/` | Role cards (Training and role selection), extra characters, the Skip button on death scenes, Christmas names, hints, loading screen, menu background, opening movie. |
| `assets/characters/` | The extra characters, one folder each (see "Adding a character"). |
| `assets/icons/` | Ability icons: white PNGs, which the game tints. |
| `assets/loading/` | Loading screen images. One is picked at random together with the game's own tips (`UI/LoadingScreen.cs`, which also holds the mod's tip lines). |
| `assets/hints/hints.txt` | Hint lines, plus one section per mod role. |
| `assets/letters/` | Player badges K to P (our own art), for if lobbies ever grow past 10. Not used yet. |
| `assets/music/` | Players' own music, one folder per part of the game (`UI/CustomMusic.cs`). Each has an `about.txt`, because git and the zip drop empty folders. Don't commit music here. |
| `assets/cutin/`, `assets/menu/`, `assets/opening/`, `assets/sounds/` | The Successor's cut-in, the menu background frames, the opening movie, Matsuda's gunshot. |
| `tools/export_character.py` | Turns a Blender model into a character's `model.bin`. |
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

**Changing one of the game's own roles** (no card, no handing out): set `Upgrades` instead of `BaseRole`, e.g. `Upgrades = new[] { EPlayerRoleDetail.KillerHelp }`. Every player of those roles gets its abilities; the name stays the game's, so it needs no name or description text.

**Testing a `NoCard` role in Training:** set `InTraining = true` to give it a Training card anyway.

**Abilities:** `UsesPerMatch` limits uses (0 = unlimited). `Key` is a default: the settings file gets a `[<role name>]` section where players can change it. `Cooldown` (seconds) is fixed in code, so it's the same for everyone on a version. `Use` gets your own player and returns a message to show, or `null` if nothing happened (then there's no cooldown). `CanUse` is optional (default: you're alive). Put a white PNG icon in `assets/icons/`. Each ability goes in the next free HUD slot to the left of Action.

The effect itself is up to you, usually in the role's file in `Roles/`. Info-only effects (like Misa's eyes) run on the player's own PC. Effects that change the game, like killing or arresting, have to be carried out by the host (or the PC that owns the object) and need networking code. Read the `dnkw-modding` skill first: it explains the game's Send/On message pairs and who runs what.

**Clean up between matches:** give your feature a `ResetMatch()` and call it from the reset line in `Plugin.Refresh`. The host clears its `mod_*` room properties there with `Net.Clear`.

## Adding a character
An extra character is a new avatar, like Freddy, Bonnie and Master Chief. It doesn't replace any of the game's: it gets its own tile, first in the avatar list. The game never hears about it. It still saves and sends the player's real avatar, and PCs with the mod (in Training and private rooms only) draw the extra character over the small L model, whose animations it follows.

**First, check that you may share the model.** Its files end up in this public repository and in every release. Look for a license or the author's terms on the download page, and credit the author in the `ExtraCharacter` row of `CLAUDE.md`.

1. **Set the model up in Blender:**
   - Standing in a T-pose, arms straight out to the sides, facing -Y (the front view), feet at height 0. Freddy and Master Chief are 1.5 m tall, Bonnie 1.76 m with ears.
   - One armature with exactly these 19 bones, named like this: `C_Hips` > `C_Spine_0` > `C_Spine_1` > `C_Neck` > `C_Head`. From `C_Spine_1`, for each arm: `L_Clavicle` > `L_Arm` > `L_Elbow` > `L_Hand`. From `C_Hips`, for each leg: `L_Leg` > `L_Knee` > `L_Foot`. The other side is the same with `R_`. `L_` is the character's own left (+X).
   - Only where each bone starts matters: put its head on the joint. Tails and roll are ignored.
   - Keep the character's own proportions. The mod copies how far L's bones turn, not where they are, so nothing gets squashed.
   - Every vertex follows at least one of those bones (the strongest four count). Fingers, jaw, eyes and ears aren't animated: give them fully to the hand or the head.
   - Apply all transforms, and every modifier except the Armature one.
   - About 25,000 to 35,000 triangles in total. Each mesh can have at most 65,535 vertices.
   - One material per texture. The material's name is the texture's file name: `body` uses `body.png`. Only the color picture is used (no normal or roughness maps, no transparency), and plain Blender colors aren't: put those in a small picture too, like Bonnie's `plain.png`.
2. **Make the folder** `assets/characters/<key>/` (the key is one lowercase word) with the texture PNGs, at most 2048 x 2048, and `face.png`: head and shoulders on a transparent background, 512 x 512 (square like the game's own, or the avatar tile stretches it). The avatar tile, meetings and lobby icons use it.
3. **Export the model** from the repository folder (use the full path to `blender.exe` if `blender` isn't found). It writes `model.bin`, or says what to fix:
   ```
   blender -b -Y MyModel.blend -P tools/export_character.py -- <key>
   ```
4. **Add it to the list** at the top of `src/UI/ExtraCharacter.cs`: `new(990003, "<key>")`, with the next free number. The key is also what other players' mods are told, so don't rename it later.
5. **Add its texts** to `assets/lang/en.txt` (and `es.txt`): `<key>.name` and a short `<key>.desc`.

**Check in the game:** the tile and preview on the avatar screen, the "You are..." intro, walking, writing in the notebook, a meeting (its face), the name above its head, first person, and dying. Then a private room with a second PC. Each of these makes or shows the model in its own way, so one working says little about the others. `LogOutput.log` says `Extra character: <key> made`, or what went wrong.

**Known limits:** hats and other accessories move to the character's head but keep the size made for L's, so they can look off. A player without the mod or the character's files sees the real avatar.

## Text and translations
Every line players see is in `assets/lang/en.txt` as `key = text`. In code, use `Lang.T("key")`, or `Lang.T("key", name, number)` to fill `{0}`, `{1}`. Never write player-facing English in a `.cs` file.

The mod follows the game's language setting. A translation is a copy of `en.txt` named after the language (`ja`, `fr`, `it`, `de`, `es`, `ko`, `zh_TW`), with only the text after ` = ` translated; lines it leaves out stay English. Spanish (`es.txt`) is complete: when you add or change a line in `en.txt`, do the same there. Labels on buttons need to stay about as short as the English ones, since not all of them shrink to fit. The file's header explains this for translators. Role hints (`hint.<role>.N`) are in the language files too. The game's own hints are separate: `assets/hints/hints.txt` replaces them in English, and `hints.<language>.txt` is used for another language (without one, the game's own translated hints stay).

## Tips for patching
- **Copying one of the game's buttons:** call `TrainingCard.StripLocalizers` (or the game puts its own text back) and `MeetingButton.Detach` (or it still does what the original did).
- **Hiding something before a screenshot or in the same frame:** `SetActive(false)` first, because `Object.Destroy` only takes effect at the end of the frame.
- **Changing what a game method sees while it runs:** set a flag in a prefix and clear it in a `[HarmonyFinalizer]`, not a postfix, so an error can't leave it set (see `ExtraCharacter.Making`).
- **Files the mod loads itself** (meshes, textures) need `HideFlags.DontUnloadUnusedAsset`, or they disappear at a scene change.
- **Cutscenes** use copies of the characters that lack the usual components, so test anything visual there too.
- **Seeing the game's own errors:** set `WriteUnityLog = true` in `BepInEx\config\BepInEx.cfg`. Turn it off again afterwards: the log gets big.

## Rules
- Features run only offline (Training) or in private rooms (`ShinigamiBehaviour.InPrivateRoom`). Keep it that way.
- One feature per `[HarmonyPatch]` class: `Plugin.Load` patches them one at a time, so a game update that breaks one patch only loses that feature.
- Shared mod state goes in Photon custom properties named `mod_*` (room properties for match state the host owns, player properties for per-player choices). Don't use Photon event codes below 200: the game uses them.
- Never commit game files, `BepInEx\interop` DLLs, extracted game art (keep it in the git-ignored `extracted/`) or `decompiled/`.
