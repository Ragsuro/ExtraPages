# Extra Pages

A fan-made mod for **DEATH NOTE Killer Within** that adds new roles. It only works in **Training** and **private rooms**, with friends who have it installed too.

## Install

### With the launcher (easiest)

1. Download the launcher from the [latest release](../../releases/latest): **`ExtraPagesLauncher.exe`** on Windows, **`ExtraPagesLauncher-linux`** on Linux.
2. Open it. It finds the game through Steam (if it can't, click **Find the game** and pick the game folder).
3. Click **Install the mod**, then **Play**.

**The first launch takes a few minutes, and the game window may stay blank. That's normal, just wait.** After that, the game starts at its usual speed.

The launcher checks for new versions every time you open it: when one is out, click **Update to vX**. When there's a new version of the launcher itself, it shows **Update the launcher to vX**: click it and the launcher restarts as the new one. In its corner you'll also find **Repair** (reinstalls the mod), **Uninstall**, **Open log**, **Your music** (the folders for [your own music](#your-own-music)) and **Game folder**. Untick **Show launcher** to have it start the game on its own after 3 seconds (it still stops to show you an update).

Windows may warn that the launcher is from an unknown publisher: click **More info** → **Run anyway**. On Linux, make the file executable first (right-click → Properties → Permissions, or `chmod +x ExtraPagesLauncher-linux`).

### By hand

1. Download **`ExtraPages.zip`** from the [latest release](../../releases/latest).
2. Open your game folder: in Steam, right-click **DEATH NOTE Killer Within** → **Manage** → **Browse local files**.
3. Open the zip and drag **everything inside it** into the game folder (next to `DEATH NOTE Killer Within.exe`). If Windows asks, choose **Replace the files**.

Then start the game from Steam (the first launch is slow, as above).

**Update:** close the game, download the new zip and drag its contents in again, replacing the files.
**Uninstall:** close the game and delete these from the game folder: the `BepInEx` and `dotnet` folders, and `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version` and `changelog.txt`. The game is then back to normal.

### Linux (Steam Deck, Proton)

The mod works through Proton, but Steam has to be told to load it. In Steam, right-click the game → **Properties** → **Launch Options**, and paste:

```
WINEDLLOVERRIDES="winhttp=n,b" %command%
```

The Linux launcher shows this line with a **Copy** button.

### Did it work?

Open **Training** and its settings: the **Role** tab has a row for each mod role (Naomi Misora, Raye Penber and so on), each set to Disabled, Enabled or Random.

## Playing with friends

Everyone in the room needs the mod. The host creates a **private room**, and you play as usual. In the room's lobby, a line at the top of the screen shows whether everyone has the same version of the mod.

In public matchmaking the mod does nothing, so you can still play normal matches with it installed.

## Roles

Every mod role is secretly given to one player at the start of each match, on top of their normal role: a Naomi is still an Investigator underneath, and plays by the Investigator's rules. Who gets which role is random every match. A role only appears if there's a player of its base role free to take it. If Kira's team recruits Matsuda or the Successor, they become a normal Kira Follower and nobody else gets their role.

### Naomi Misora
An Investigator who carries a fake ID. The first time Kira writes the name from her stolen ID, nothing happens and she gets her ID back. At the next meeting she's told her fake ID went missing. After that, her real ID can be stolen like anyone else's.

### Raye Penber
An Investigator, and Naomi's fiancé. If Naomi really dies, he gets a copy of her notebook, whether or not anyone picks it up. Kira's team is only told that her notes were passed on, not to whom. Raye can't pass her notes on, and they're lost when he dies.

**Naomi and Raye know each other**, just like L and Watari:
- the start-of-match intro shows them together ("You are Naomi Misora", with Raye and his name below),
- each sees the other's role above their head and in the Investigation Log,
- a blue arrow on screen and an icon on the map point to each other.

If Kira's team recruits one of them, the other isn't told: they still see Naomi or Raye, as before.

If only one of them is in a match, there's nothing to share: Naomi's notebook stays on her body as usual.

### Touta Matsuda
An Investigator with a gun. **Once per match**, during a meeting, he can hover any player's meeting card and press **Shoot** (next to Vote, or `F`). He can't shoot once he has voted or skipped. If the target is on Kira's team, they die. If not, Matsuda dies instead. Whoever dies is out for the rest of the meeting: if they haven't voted yet their vote counts as a skip, they can't use the text chat, they talk in the dead players' voice chat and their card shows as dead. The body appears when the meeting ends. Everyone hears the shot. If he shoots Kira himself, Kira's death scene plays and the Investigators win at once.

### L's Successor
An Investigator secretly trained to take over. If Kira kills L while the Successor is alive, the match goes on: L's death plays out like an Investigator's, everyone is told someone has taken over (a banner and a Light-and-L cut-in), and the Successor becomes N (or L again, if N was the one killed), with the meeting guidance and Watari's identity that come with it. There's only one takeover per match: killing the new N ends it. A Successor who is dead or already dying when L is killed can't take over, and if Kira kills them right as they take over, Kira wins.

### Misa Amane
A Kira Follower with the Shinigami Eyes. **Once per match** she can look at a player and press `1` (or the eye button) to see their true role above their head.

### Kiyomi Takada
Kira's spokesperson, who hides a scrap of the Death Note. Her **Death Note Scrap** button opens the game's Death Note screen, where she writes names the same way Kira does. She can write anyone whose ID Kira has, and NPCs. Each match she can write **one player** and up to **5 criminals**, in any order; the scrap is gone once both are used. The room can change both numbers (up to 5 players and 8 criminals, the same daily criminal limit as Kira) in the settings' **Mod** tab. Her scrap kills can't be delayed. An ID she takes herself can only be written the next day, and she carries it until then (so she can be arrested with it). NPCs in the same room remember seeing her: talk to one and it testifies that it saw someone nearby "writing on a piece of paper". A few NPCs elsewhere may only have heard of it: "Supposedly someone wrote something on a piece of paper", naming where she wrote. Either way it goes into your logbook with the time and place, and can be shared in the meeting chat like any other testimony. Anyone can also pick that line as a made-up testimony in the meeting chat, so hearing it doesn't prove she exists. NPCs forget what they know when the day ends, as they do in the normal game. The victim dies at a random death location (truck, chandelier and so on) instead of the one picked.

### L (changed)
**Once per meeting**, before voting, L (or N) can hover a player's meeting card and press **Profile** (next to Vote, or `F`) to get one random fact about how they've played so far, compared with everyone else still alive: how many players they got close to, how much time they spent alone, or how many tasks they finished. The fact is always true but never says which side they're on, and only L sees it: it opens in a window (`E` or OK closes it) and stays in L's Investigation Log. L can't profile the same player two meetings in a row (the button is greyed out). The task fact only appears when Kira's fake tasks are on in the room settings, since without them it would give Kira away.

### Mello (changed)
Once both teams reach level 20 (the room can change this in the **Mod** tab), Mello can **conceal carry** once per match (a new button on his HUD, key 3). Using it costs him his gun for the rest of that round. If he's arrested at the next meeting, he's treated as an Investigator: handcuffed instead of thrown out of the match, and he can't use his gun the following round either. If the meeting passes without arresting him, it's used up anyway.

NPCs close to Mello's shot also **hear it**. Talk to one and it testifies "I heard a gunshot during the day around Cafe." It names the place the NPC was in, which can be next door to the shot, so compare a few of them. They never say who fired. It goes into your logbook and the meeting chat like any other testimony, and anyone can pick that line as a made-up one. The room can turn this off in the **Mod** tab.

## Other changes

- **Delayed deaths:** whoever writes in the Death Note picks when the victim dies: at once, or after 5, 10 or 15 seconds. Every death still waiting happens right before the next meeting.
- **Blackout card (in development):** Team Kira gets one extra Command Card per match. For 30 seconds, everyone else only sees a circle around their character, and L and Watari can't use the transceiver or the cameras. It can be turned off in the **Mod** tab.
- **Sprint (in development):** hold `Left Shift` while moving to run 40% faster. A full stamina bar lasts 5 seconds. It starts refilling 1 second after you stop running, and takes about 8 seconds, or 12 if you emptied it. In the 3D and first-person views, `Left Shift` still frees the mouse cursor while you stand still. The room can turn sprinting off in the **Mod** tab.
- **Separate progress multipliers:** the game has one multiplier per team. In a private room or Training, the **Team Kira** and **Team L** tabs now have a **Multiplier Progress** section with one for each source, from 0.5 to 2.0. Team Kira: criminal kills, investigator kills and Command Cards. Team L: tasks, joint investigations and Command Cards (this one also scales the bonus from Enhance Investigation Power).
- **Vindicating evidence:** Watari can now take it too. Whoever it clears (Watari, Naomi, Raye, Matsuda or the Successor) shows as a plain **Investigator** to everyone else, so it proves their side without telling Kira who they really are. They still see their own role, their partner still sees it (L's team for Watari, Naomi and Raye for each other), and so does anyone who saw it with Misa's eyes. Dead players and spectators see the actual role, and so do you in Training after using the option that shows everyone's role. A faked reveal shows what the game shows.
- **First person:** a third view, next to the game's default and 3D views. Pick **First Person** in Training's view picker, or under **Viewpoint Selection** in the settings of a private room you host: everyone in the room then plays in first person. Meetings, binoculars and watching others after you die keep the game's own camera. In a public room it plays as the normal 3D view.
- **Look:** hints and loading tips for the new roles, new loading images, an animated menu background and a new opening movie.
- **Your own music (in development):** replace the game's music with yours, see [below](#your-own-music).

## Your own music

Click **Your music** in the launcher, or open `BepInEx\plugins\ExtraPages\assets\music` in your game folder. Each folder there is one part of the game. Put an `.mp3`, `.ogg` or `.wav` file in it and it plays instead of the game's music.

| Folder | Plays during |
|---|---|
| `main_menu` | The title screen, menus, lobby and role selection |
| `investigation` | The investigation, also after you die |
| `investigation_id_stolen` | The investigation once you know your ID was stolen |
| `meeting` | Meetings |
| `command_card_kira` | The investigation while a Team Kira Command Card is active |
| `command_card_l` | The investigation while an L Command Card is active |
| `death_scene` | The start of the death scene, before a meeting |

- An empty folder keeps the game's own music. With several files, a random one plays each time, then another when it ends.
- Only you hear it. The game's Master and Music volume sliders work on it.
- You can add files while the game is running: they're used the next time that part starts.
- Updating the mod keeps your music, but **Uninstall** removes it. If your launcher is older than v0.3.3, download the newest one first: older ones delete your music when they update or repair the mod.
- In public rooms the game's own music plays, like the rest of the mod.

## Something wrong?

| Problem | Fix |
|---|---|
| The first launch is stuck on a blank window | Wait 5 minutes. If it's still stuck, close the game and start it again. |
| The launcher says "Close the game first." | Quit the game completely, then click again. The mod's files can't be replaced while the game is running. |
| On Linux, no mod roles in Training | Add the launch option from [Linux](#linux-steam-deck-proton) above. |
| No mod roles in the Training settings | Check that `winhttp.dll` and the `BepInEx` folder are right next to `DEATH NOTE Killer Within.exe`, not in a subfolder. If not, click **Repair** in the launcher, or drag the zip's contents in again. |
| Nothing happens in a match | Everyone needs the mod, the host above all (it turns itself off if the host doesn't have it), the room must be private, and the roles must be Enabled or Random. A role also needs a free player of its base role (an Investigator for Naomi, Raye, Matsuda and the Successor; a Kira Follower for Misa and Takada). |

Still stuck? Send us the file `BepInEx\LogOutput.log` from your game folder (the launcher's **Open log** opens it).

## Settings (optional)
After the first launch, open `BepInEx\config\extra.pages.cfg` in your game folder with Notepad:
- `[Misa Amane]`: `Shinigami Eyes Key`, the key for her eyes (default `Digit1`). Every role with a key has a section like this.
- `[Roles]`: one line per mod role, e.g. `Naomi Misora = Enabled`. Each is `Disabled`, `Enabled` or `Random` (about half of the matches). The host can also change them in the room settings: in a private room, mod roles are in the **Role** tab and their other settings in the **Mod** tab. In a room, every player's settings are switched to the host's, so a role the host turned off can't appear.
- `[First Person]`: how fast the view tilts with the mouse or a gamepad, whether up and down are swapped, and how much wider the view is than the game's 3D view.

## Translations
The mod uses the language you picked in the game. Its own text is in English and Spanish; other languages show English for now. Want to translate it? Copy `BepInEx\plugins\ExtraPages\assets\lang\en.txt`, rename the copy for your language (for example `fr.txt`) and translate the text after each ` = `. The top of the file explains the rest. Send it to us and we'll add it.

---
Want to work on the mod? See [CONTRIBUTING.md](CONTRIBUTING.md).

*An unofficial fan project, not affiliated with the game's developers or publishers.*
