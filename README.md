# Extra Pages

A BepInEx mod for DEATH NOTE Killer Within that adds custom roles and rules. Its features only run in training and private rooms.

## Features
- **Shinigami Eyes**: one Investigator per match gets a HUD ability (key `1`) that reveals the true role of the player they're looking at, with a cooldown. It also has its own card in the training menu.
- **Stand-still win** (joke rule): the first human to stand still for 10 seconds wins for their team.

## Install
1. Install [BepInEx 6 (IL2CPP, bleeding edge)](https://builds.bepinex.dev/projects/bepinex_be) into the game folder, then launch the game once so it generates `BepInEx\interop`.
2. Put `ExtraPages.dll` in `BepInEx\plugins`, and the `icons` folder in `BepInEx\plugins\ExtraPages\`.

Everyone in a private room needs the mod.

## Build
Clone this repository into `<game folder>\ModSource\ExtraPages`, then run:

```
dotnet build -c Release
```

The build copies the DLL and icons into the game's `BepInEx\plugins` folder. It needs the .NET 8 SDK and the generated `BepInEx\interop` DLLs.

## Settings
`BepInEx\config\extra.pages.cfg`: the ability key, the cooldown, and the stand-still rule (on/off and seconds).
