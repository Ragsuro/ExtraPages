# Extra Pages: notes for Claude

Extra Pages is a BepInEx 6 (IL2CPP) mod for **DEATH NOTE Killer Within** (DNKW) that adds custom roles. It's C# on .NET 6, patching the game with Harmony through the Il2CppInterop proxies in `<game>\BepInEx\interop`.

**For anything about how the game works, or how to patch it, use the `dnkw-modding` skill** (`.claude/skills/dnkw-modding/`). It covers decompiling the game, finding classes and methods, reading the native method bodies, the game's networking and host authority, every major system, and the Il2CppInterop pitfalls. Don't guess game behavior from method names; check the decompiled bodies.

## Build and test
- Setup is in `CONTRIBUTING.md`: game folder in `ExtraPages.csproj.user`, BepInEx installed, game started once.
- `dotnet build -c Release` installs `ExtraPages.dll` and `assets/` into the game and makes `dist/ExtraPages.zip`. **Close the game first**, or the DLL is locked.
- Test in **Training** (offline: the other characters are dummies run by your PC acting as host) and in a **private room** with a second client for anything networked.
- Logs: `<game>\BepInEx\LogOutput.log`. Every patch logs `Patched X.Y` at startup. A missing line means the target signature changed.

## Layout
All `.cs` files are in `src/`: `Plugin.cs` at the top, then `Core/` (role and ability framework, settings), `Roles/` (each role's own mechanics), `Gameplay/` (changes for everyone) and `UI/` (cards and cosmetics).

| File | Role |
|---|---|
| `Plugin.cs` | Entry point (`BasePlugin.Load`): settings, patches one `[HarmonyPatch]` class at a time, name-label and intro-text patches, and `ShinigamiBehaviour`, the per-frame loop (once a second: find players, hand out roles, refresh abilities). |
| `Core/Roles.cs` | **The list of roles.** Add a role here. |
| `Core/CustomRole.cs` | Role framework: handing roles out (host → `mod_holder:<role>` room property, set as the game starts so intros can use it), renaming, cards, role-selection picks (`mod_role` player property). |
| `Core/Ability.cs` | Ability buttons cloned from the HUD's Command Card/Sabotage button: key, click, cooldown, uses, lock syncing. |
| `Core/Net.cs` | Shared state: `Net.Get/Set/Clear` for `mod_*` room values (kept locally in Training, so role code needs no offline copy), `Net.SetMine` for player values, `Net.Host`. |
| `Core/Players.cs` | Player helpers: `ById`, `PlainName`, `IsL`, `IsKira`, `IsKiraTeam`, `RunsHere` (this PC owns them), `Photon` (their Photon player), and `PlayerArray`. Never compare `ActorID` with Photon's `ActorNumber`: they differ once someone leaves and rejoins. |
| `Core/Assets.cs`, `UI/Overlay.cs` | Loading the mod's own files; a full-screen layer above the HUD. |
| `UI/TrainingCard.cs`, `UI/RoleSelectCard.cs` | Role cards in the Training menu and in multiplayer role selection. |
| `Roles/` | One file per role: `L` (Profile, his meeting ability), `Matsuda` (gun), `Mello` (conceal carry, NPCs who hear his shot), `Naomi` (fake ID), `Raye` (her notebook, and what the two share: intro, arrows, map), `Successor` (takeover and cut-in), `Takada` (scrap, reporting it to NPC witnesses), `Watari` (can take vindicating evidence, which the game allows only plain Investigators; once revealed, others see him as an Investigator). Misa's eyes are in `Core/Roles.cs`. |
| `UI/MeetingButton.cs` | An extra button next to Vote on the hovered meeting card (Matsuda's Shoot, L's Profile). |
| `UI/FactPanel.cs` | A window with an OK button over the meeting (Profile's result), copied from the game's Today's Tasks window. |
| `UI/SkipDeathScene.cs` | A Skip button on the death scene before each meeting (only skips on this PC). |
| `UI/Christmas.cs` | From 24 to 27 December (each PC's own date), Kira's role reads "Santa Claus" and every follower's "Santa's elf", wherever the game shows a player's role. |
| `Core/RoomRoleSettings.cs` | The mod's room and Training settings: role rows (Disabled/Enabled/Random) in the Role tab, and the Mod tab with per-role settings (`Counters`) under headings. |
| `Gameplay/DeathDelay.cs` | Delayed Death Note kills (the writer picks when the victim dies). |
| `Gameplay/NpcTestimony.cs` | Testimonies the mod gives NPCs (Takada's paper, Mello's gunshot): what they say, the logbook, the meeting chat and its made-up choices. To add one, add a `Kind` and call `Remember` on every PC. |
| `Gameplay/TeamProgress.cs` | The team progress multipliers (investigator kills, Command Cards, joint investigations). Their rows sit under "Multiplier Progress" in the game's Team Kira and Team L tabs (`Counter.Tab`), after the game's own two, which are renamed Criminal Kill and Task Multiplier. |
| `Gameplay/Blackout.cs` | Team Kira's Blackout Command Card, added to the game's own cards in memory (ID 250). While `TaskManager.CommandCardTask` is that card: a black layer with a hole for everyone but Team Kira, and no transceiver or cameras for L and Watari. Duration and radius are constants at the top. |
| `Gameplay/Sprint.cs` | Left Shift to run (+40%) and its stamina bar, for each PC's own player. Speed and stamina times are constants at the top. While moving, it hides Left Shift from the game's free-the-cursor action (`Ingame_TPS_Cursor`). |
| `Gameplay/FirstPerson.cs` | First-person view: the game's 3D mode with the camera moved to the eyes. A third choice in Training's view picker and the room's Viewpoint Selection (`mod_firstperson` room property). |
| `UI/HintsPatch.cs`, `UI/LoadingScreen.cs`, `UI/MenuBackground.cs`, `UI/OpeningMovie.cs` | Cosmetic: hint texts, loading tips and images, menu background, opening movie. |
| `UI/CustomMusic.cs` | Players' own music from `assets/music/<part>`, on their PC only. The game's track is paused, not stopped, so the game still decides which part is on. Loads files through the engine's audio loader, whose C# class the game was built without. |
| `UI/ExtraCharacter.cs`, `UI/ExtraCharacterSkin.cs` | Extra avatars (Freddy, Bonnie, Master Chief), drawn over chibi L: the list of them, their tiles on the avatar screen, the `mod_avatar` player property, and the skeleton that follows L's animations. Each has a folder in `assets/characters` (third-party models: Freddy from a FNaF: Help Wanted pack, Bonnie by Thudner, Master Chief from the "Master Chief High Poly" download, author still to be credited). Without its folder, a character is off. **To add one, follow "Adding a character" in `CONTRIBUTING.md`.** |
| `Core/VersionCheck.cs` | Shows in private rooms whether everyone has the same mod version (`mod_extrapages` player property). |
| `assets/` | Icons (white PNGs, tinted by the game), loading images, `hints/hints.txt`. |
| `tools/export_character.py` | Blender script: a rigged model → a character's `model.bin`. It checks the bones, weights and textures. |
| `launcher/` | A separate app for players (Avalonia, Windows and Linux): install, update, play, uninstall. Not part of the mod build; `release.ps1` builds it. See `launcher/README.md`. Its `art/` is official art and stays uncommitted. |

## Rules
- **Mod features run only offline (Training) or in private rooms whose host has the mod** (`ShinigamiBehaviour.InPrivateRoom`). Don't use Photon's `Room.IsVisible` for this: the game hides public rooms too once they're full or playing. Never let them reach public matchmaking.
- **Never commit** game files, `BepInEx/interop` DLLs, extracted game art, or `decompiled/` (the local decompile, git-ignored).
- One feature per `[HarmonyPatch]` class, so a game update that breaks one patch only loses that feature (`Plugin.Load` patches them one at a time and logs failures).
- Mod state shared between players goes in Photon custom properties named `mod_*`, through `Net` (`Core/Net.cs`): room properties for match state the host owns, player properties for per-player choices. The host clears its match keys in each feature's `ResetMatch()`. Don't use Photon event codes below 200: the game uses them.
- Anything that changes the game (kills, items, deaths) must run on the host, or on the PC that owns the object. Info-only effects can run on the local PC. See the skill's networking rules (Send vs On).
- Bump `Plugin.Version` for every release: players compare it in rooms.
- Code style: short comments that say *why*; `shortcut:` comments mark known limits; cache scene lookups (IL2CPP `FindObjectsOfType` is slow).
- Player-facing text (README, role descriptions, messages) is plain English for non-technical players. In-game text goes in `assets/lang/en.txt` and is read with `Lang.T("key")` (`Core/Lang.cs`), never hard-coded, so it can be translated. `es.txt` (Spanish) is complete: add or change the same line there, with the game's own Spanish terms.
