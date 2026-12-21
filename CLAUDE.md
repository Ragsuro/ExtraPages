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
| `Core/Ability.cs` | Ability buttons cloned from the HUD's Command Card/Sabotage button: key, click, cooldown, uses (`mod_uses:*` room property when shared), lock syncing. |
| `UI/TrainingCard.cs`, `UI/RoleSelectCard.cs` | Role cards in the Training menu and in multiplayer role selection. |
| `Roles/` | Role-specific mechanics: `NaomiFakeIdPatch`, `RayeNotebook`, `TakadaScrap`, `TakadaWitness`, `Successor`(`CutIn`), `MatsudaGun`, `NaomiRayeIntro` (their shared start-of-match intro). |
| `Core/RoomRoleSettings.cs` | The role rows (Disabled/Enabled/Random) in the room and Training settings. |
| `Gameplay/DeathDelay.cs` | Delayed Death Note kills (the writer picks when the victim dies). |
| `Gameplay/WatariEvidence.cs` | Lets Watari take vindicating evidence (the game allows only plain Investigators); once revealed, others see him as an Investigator. |
| `Gameplay/FirstPerson.cs` | First-person view: the game's 3D mode with the camera moved to the eyes. A third choice in Training's view picker and the room's Viewpoint Selection (`mod_firstperson` room property). |
| `UI/HintsPatch.cs`, `UI/LoadingScreen.cs`, `UI/MenuBackground.cs`, `UI/OpeningMovie.cs` | Cosmetic: hint texts, loading tips and images, menu background, opening movie. |
| `Core/VersionCheck.cs` | Shows in private rooms whether everyone has the same mod version (`mod_extrapages` player property). |
| `assets/` | Icons (white PNGs, tinted by the game), loading images, `hints/hints.txt`. |
| `launcher/` | A separate app for players (Avalonia, Windows and Linux): install, update, play, uninstall. Not part of the mod build; `release.ps1` builds it. See `launcher/README.md`. Its `art/` is official art and stays uncommitted. |

## Rules
- **Mod features run only offline (Training) or in private rooms** (`ShinigamiBehaviour.InPrivateRoom`). Never let them reach public matchmaking.
- **Never commit** game files, `BepInEx/interop` DLLs, extracted game art, or `decompiled/` (the local decompile, git-ignored).
- One feature per `[HarmonyPatch]` class, so a game update that breaks one patch only loses that feature (`Plugin.Load` patches them one at a time and logs failures).
- Mod state shared between players goes in Photon custom properties named `mod_*`: room properties for match state the host owns, player properties for per-player choices. The host clears its match keys in each feature's `ResetMatch()`. Don't use Photon event codes below 200: the game uses them.
- Anything that changes the game (kills, items, deaths) must run on the host, or on the PC that owns the object. Info-only effects can run on the local PC. See the skill's networking rules (Send vs On).
- Bump `Plugin.Version` for every release: players compare it in rooms.
- Code style: short comments that say *why*; `shortcut:` comments mark known limits; cache scene lookups (IL2CPP `FindObjectsOfType` is slow).
- Player-facing text (README, role descriptions, messages) is plain English for non-technical players. In-game text goes in `assets/lang/en.txt` and is read with `Lang.T("key")` (`Core/Lang.cs`), never hard-coded, so it can be translated.
