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

### Naomi Misora
One Investigator per match secretly carries a fake ID. The first time Kira writes the name from her stolen ID, nothing happens and she gets her ID back. After that, her real ID can be stolen like anyone else's.

### Raye Penber
Another Investigator is Naomi's fiancé. If Naomi really dies, he gets a copy of her notebook, whether or not anyone picks it up. Kira's team is only told that her notes were passed on, not to whom. Raye can't pass her notes on, and they're lost when he dies. Naomi and Raye know each other: the start-of-match intro shows them together, each sees the other's role above their head, and like L and Watari they get a blue arrow and a map icon pointing to each other.

### Kiyomi Takada
Kira's spokesperson hides a scrap of the Death Note. She starts with a scrap item. Her Death Note Scrap button opens the game's Death Note screen with it and write one name, the same way Kira does. She can write anyone whose ID Kira has, and NPCs. Writing an investigator's name uses up the scrap for good; criminals are free (they still count toward the NPC kill limit). NPCs in the same room when she writes remember it: talk to one and it testifies "I saw someone writing on a piece of paper.", which goes into your logbook and can be shared in the meeting chat like any other testimony. The victim dies at a random death location (truck, chandelier and so on) instead of the one picked.

### L's Successor
Another Investigator is secretly trained to take over. If Kira kills L while the Successor is alive, the match goes on: L's death plays out like an Investigator's, everyone is told someone has taken over (a banner and a Light-and-L cut-in), and the Successor becomes N (or L again, if N was the one killed), with the meeting guidance and Watari's identity that come with it. There's only one takeover per match: killing the new N ends it.

### Misa Amane
One Kira Follower has the Shinigami Eyes. **Once per match** she can look at a player and press `1` (or the eye button) to see their true role above their head.

### Touta Matsuda
One Investigator carries a gun. **Once per match**, during a meeting, he can hover any player's meeting card and press **Shoot**. If the target is on Kira's team, they die. If not, Matsuda dies instead. Everyone hears the shot, and if he shoots Kira himself, Kira's death scene plays and the Investigators win.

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
- `[Roles]`: one line per mod role, e.g. `Naomi Misora = Enabled`. Each is `Disabled`, `Enabled` or `Random` (about half of the matches). The host can also change them in the game's room settings, next to Mello, Watari and NPA Chief. In a room, every player's settings are switched to the host's, so a role the host turned off can't appear.

---
Want to work on the mod? See [CONTRIBUTING.md](CONTRIBUTING.md).

*An unofficial fan project, not affiliated with the game's developers or publishers.*
