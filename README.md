# GP-06 Crossfire

A standalone four-barrel 25 mm rotary gun pod for Nuclear Option single-player, with 220 rounds and forward or rear mounts on supported pylons.

**[Download the latest GP-06 Crossfire ZIP](https://github.com/redlinejp/GP-06-Crossfire/releases/latest/download/GP-06-Crossfire.zip)** · [All releases](https://github.com/redlinejp/GP-06-Crossfire/releases) · [Build from source](BUILD.md) · by redline_jp

## Version 0.4.7

The turret checks the actual barrel length as it moves. Firing still checks the path beyond the muzzle. The sensor clears stale contacts during manual operation too.

**Upgrading** — Replace the existing GP06Crossfire.dll. If you also fly the CI-22B, use 1.4.0 or newer.

## Screenshots

In-game frames from a Crossfire 0.4.5 pass with the optional CI-22B 1.3.4. Crossfire also works on compatible stock aircraft. [Jump to installation](#installation).

**Under the wing**

The barrels pivot below the pod housings as spent cases fall clear of the aircraft.

[![Crossfire pods firing below the wing with brass falling from the case ports](screenshots/crossfire-burst.jpg)](screenshots/crossfire-burst.jpg)

**On a firing pass**

The rear view shows the separate streams of brass and the impacts along the road.

[![The Cricket banking over a road as the gun pods fire and impacts appear below](screenshots/crossfire-pass.jpg)](screenshots/crossfire-pass.jpg)

## Installation

Built for single player on Windows with Nuclear Option 0.35.4 and BepInEx 5.4.23.6. Close the game and back up your current mod and active pack outside the game folder. Extract the downloaded ZIP in Downloads. Choose one installation method.

### Nuclear Option Mod Manager (NOMM 5.6.0)

1. Disable and remove the previous version of this mod in NOMM. Keep your backup.
2. In **Library → Add from File**, select the extracted **NOMM/GP06Crossfire.dll**. Keep the ZIP in case NOMM moves the file.
3. Enable the new entry in your active pack. If already enabled, toggle it off and on to refresh the pack. Launch Nuclear Option.

### Manual BepInEx installation

1. In Steam, right-click **Nuclear Option → Manage → Browse local files**. Make sure BepInEx 5 is installed and has run once.
2. Remove the previous version of this mod. Copy **GP06Crossfire.dll** from the extracted NOMM folder directly into **Nuclear Option/BepInEx/plugins/**. Keep only one copy. Leave the ZIP and README outside the game.

## Using Crossfire

In **Free Flight on Heartland**, choose a stock CI-22 or the optional [CI-22B](https://github.com/redlinejp/CI-22B/releases/latest). Keep the fixed gun and fit a forward pair on the inner wing pylons. Fully retract the landing gear.

- **Manual** — Select the Crossfire group and use the gun trigger. Clear the target list to fire straight ahead.
- **Automatic** — Select another weapon, enable **Turret Auto** and choose **Engage at Will**. Leave the target list empty for automatic acquisition. If the pods are your only weapon group, they stay under manual control.
- **Clearance** — Each pod checks its firing arc and case exit independently. A pod can hold fire while its partner fires.

## Uninstall

Close the game. Disable the entry in NOMM or remove **GP06Crossfire.dll** from the plugins folder for a manual install. Restore your backup if you need the previous version.

## Source and compatibility

[Plugin source](src/) · [Build instructions](BUILD.md)

This mod can be installed on its own. The five standalone plugins passed offline loader checks individually and together on Nuclear Option 0.35.4. Combined gameplay, multiplayer and Steam Deck operation remain unverified for this set.

Other Nuclear Option mods — [CI-22B](https://github.com/redlinejp/CI-22B) · [Flightview](https://github.com/redlinejp/Flightview) · [AceTargeting](https://github.com/redlinejp/AceTargeting) · [TracerCam](https://github.com/redlinejp/TracerCam)
