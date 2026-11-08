# Experiment Mod (Derail Valley)

A starter mod for Derail Valley, loaded by Unity Mod Manager (UMM). It uses Harmony to patch the game.

## Requirements
- Derail Valley with Unity Mod Manager installed
- .NET SDK 8 (builds the .NET Framework 4.8 target)

## Build
```
dotnet build ExperimentMod -p:DvInstallDir="C:\Program Files (x86)\Steam\steamapps\common\Derail Valley"
```
The build references the game's DLLs from your install. They are never committed to this repo.

## Install
Copy `ExperimentMod.dll` and `Info.json` from `ExperimentMod/bin/Debug/net48/` into
`<Derail Valley>/Mods/ExperimentMod/`, then enable the mod in the UMM menu in-game.

## Adding patches
Add Harmony patch classes (`[HarmonyPatch(typeof(SomeGameClass), "Method")]`) anywhere in the project.
`Main.OnToggle` applies them when the mod is enabled and removes them when it is disabled.
