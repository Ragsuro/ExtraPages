# Extra Pages

A fan-made mod for **DEATH NOTE Killer Within** that adds new roles and abilities.

> **Training and private rooms only.** The mod switches itself off in public matchmaking. Play with friends who also have the mod installed.

---

## Features

### Shinigami Eyes (new role)
- At the start of each match in a private room, the host's mod picks **one Investigator** and makes them the Shinigami Eyes. Only that player sees the role.
- They get a new button on their HUD, **Shinigami Eyes**, with the key **`1`**.
- **To use it:** look at a player and press `1` (or click the button). That player's true role appears above their head in their team's color (Kira red, L blue, Mello purple), tagged **(Revealed)**.
- The ability then recharges for **180 seconds**. The countdown shows on the button.
- The role has its own card in the **Training** menu, so you can try it on your own.

---

## Installing (for players)

You need two things: **BepInEx** (the mod loader) and the **Extra Pages** files.

### 1. Find your game folder
In Steam, right-click **DEATH NOTE Killer Within** → **Manage** → **Browse local files**. This is the folder that contains `DEATH NOTE Killer Within.exe`.

### 2. Install BepInEx
1. Download this exact version (other versions may not work):
   [BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793](https://builds.bepinex.dev/projects/bepinex_be/793/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793%2Bdbc82f0.zip)
2. Extract **everything** in the zip into the game folder. Afterwards the folder should look like this:
   ```
   DEATH NOTE Killer Within\
   ├─ BepInEx\
   ├─ dotnet\
   ├─ DEATH NOTE Killer Within.exe
   ├─ doorstop_config.ini
   └─ winhttp.dll
   ```
3. **Start the game once and wait.** The first launch takes a few minutes while BepInEx prepares itself. The window may stay blank or see-through for a while. If it hangs for more than about 5 minutes, close the game and start it again. Once you reach the main menu, close the game.

### 3. Install Extra Pages
1. Download `ExtraPages.dll` and the `icons` folder from the [Releases](../../releases) page.
2. Put them here:
   ```
   DEATH NOTE Killer Within\BepInEx\plugins\
   ├─ ExtraPages.dll
   └─ ExtraPages\
      └─ icons\
         └─ shinigami_eyes.png
   ```
3. Start the game. To check it worked, open **Training**: a **Shinigami Eyes** card should be next to the Investigator.

### Uninstalling
- **Turn mods off temporarily:** open `doorstop_config.ini` and set `enabled = false`.
- **Remove completely:** delete `BepInEx\`, `dotnet\`, `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version` and `changelog.txt` from the game folder. Then in Steam, run **Properties → Installed Files → Verify integrity of game files**.

---

## Playing with friends
1. **Everyone** in the room installs the mod (the steps above).
2. The host creates a **private room**.
3. Start the match as normal. One Investigator is quietly given Shinigami Eyes.

In public rooms the mod does nothing.

---

## Settings
After the first launch with the mod, a settings file appears at `BepInEx\config\extra.pages.cfg`. Open it in Notepad:

| Setting | Default | What it does |
|---|---|---|
| `RevealKey` | `Digit1` | The key for Shinigami Eyes. Use [Unity key names](https://docs.unity3d.com/Packages/com.unity.inputsystem@1.7/api/UnityEngine.InputSystem.Key.html), e.g. `F6` or `Digit2`. |
| `CooldownSeconds` | `180` | Seconds before the ability can be used again. |

Restart the game after changing a setting.

---

## Troubleshooting
| Problem | Fix |
|---|---|
| The game window is blank on the first launch | Wait a few minutes. If it's still stuck, restart the game. |
| No Shinigami Eyes card in Training | Check that `ExtraPages.dll` is in `BepInEx\plugins`, then look at `BepInEx\LogOutput.log` for errors. |
| The button has no eye icon | Check that `shinigami_eyes.png` is in `BepInEx\plugins\ExtraPages\icons\`. |
| Nothing happens in a match with friends | Everyone needs the mod, and the room must be private. |

When you report a bug, attach `BepInEx\LogOutput.log`.

---

## Building from source (for developers)

**Requirements**
- The [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).
- The game, with BepInEx installed and launched once. The build uses the game's generated `BepInEx\interop` DLLs, which aren't included in this repository.

**Steps**
1. Clone this repository into the game folder, at `ModSource\ExtraPages`:
   ```
   cd "<game folder>"
   git clone <this repo url> ModSource\ExtraPages
   ```
2. Build:
   ```
   cd ModSource\ExtraPages
   dotnet build -c Release
   ```
   The build copies `ExtraPages.dll` and `icons\` straight into `BepInEx\plugins`. **Close the game first**, because a running game locks the DLL and the build will fail.

**Project layout**
| File | What it does |
|---|---|
| `Plugin.cs` | Mod entry point and settings; the Shinigami Eyes role (who gets it, the reveal, renaming the role and the intro text). |
| `Ability.cs` | The ability framework: copies the game's HUD button, and handles the icon, key, click and cooldown. |
| `TrainingCard.cs` | Adds the Shinigami Eyes card to the Training menu. |
| `icons/` | Ability icons: white PNGs, which the game tints. |

**Adding an ability:** add an entry to `Ability.All` (see the Shinigami Eyes one in `Plugin.cs`) with its name, icon file, key, cooldown, who can use it (`CanUse`) and what it does (`Use`).

---

*This is an unofficial fan project, not affiliated with or endorsed by the game's developers or publishers.*
