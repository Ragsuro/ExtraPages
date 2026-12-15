# Extra Pages

A fan-made mod for **DEATH NOTE Killer Within** that adds new roles. It only works in **Training** and **private rooms**, with friends who have it installed too.

## Install

1. Download **`ExtraPages.zip`** from the [latest release](../../releases/latest).
2. Right-click the zip → **Extract All…** → **Extract**.
3. In the extracted folder, double-click **`Install Extra Pages.bat`**.

The installer finds your game by itself. If it can't, it asks you to pick the game folder.

Then start the game from Steam. **The first launch takes a few minutes, and the window may stay blank. That's normal, just wait.** After that, the game starts at its usual speed.

To check it worked, open **Training**: a **Shinigami Eyes** card appears next to the Investigator.

> **Windows protected your PC?** Click **More info** → **Run anyway**. This appears because the installer isn't from a known publisher.

**Update:** download the new zip and run the installer again.
**Uninstall:** double-click **`Uninstall Extra Pages.bat`**.

## Playing with friends

Everyone in the room needs the mod. The host creates a **private room**, and you play as usual.

## Roles

### Shinigami Eyes
One Investigator per match secretly gets the Shinigami Eyes.
- Look at a player and press **`1`** (or click the eye button on your HUD). Their true role appears above their head in their team's color, marked **(Revealed)**.
- It then recharges for 10 seconds. The countdown shows on the button.
- Try it alone with the **Shinigami Eyes** card in Training.

### Kira Follower (changed)
Every Kira Follower can use the Shinigami Eyes **once per match**, the same way (`1` or the eye button).

## Something wrong?

| Problem | Fix |
|---|---|
| The first launch is stuck on a blank window | Wait 5 minutes. If it's still stuck, close the game and start it again. |
| No Shinigami Eyes card in Training | Run `Install Extra Pages.bat` again, and check that the game folder it shows is right. |
| Nothing happens in a match | Everyone needs the mod, and the room must be private. |

Still stuck? Send us the file `BepInEx\LogOutput.log` from your game folder.

## Settings (optional)
After the first launch, open `BepInEx\config\extra.pages.cfg` in your game folder with Notepad:
- `[Shinigami Eyes]`: `Key`, the ability key (default `Digit1`). Every role with abilities has a section like this.
- `[Roles]`: one line per mod role, e.g. `Shinigami Eyes = true`. Set a role to `false` to remove it from the Training menu and role selection. In multiplayer, the host's setting decides whether it's handed out.

---
Want to work on the mod? See [CONTRIBUTING.md](CONTRIBUTING.md).

*An unofficial fan project, not affiliated with the game's developers or publishers.*
