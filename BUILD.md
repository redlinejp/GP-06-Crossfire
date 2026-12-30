# Building GP-06 Crossfire 0.4.8

Use a Windows x64 installation of Nuclear Option 0.35.4 with BepInEx 5.4.23.6 for Mono. The build uses Windows PowerShell 5.1 or PowerShell 7 and the 64-bit .NET Framework C# compiler. No other mod is required.

1. Download the source or clone the repository. Extract it outside the game folder.
2. Open PowerShell in the checkout. In Steam, browse Nuclear Option's local files and copy the game folder path.
3. Run these commands and paste the folder containing `NuclearOption.exe` when prompted.

```powershell
$game = Read-Host 'Nuclear Option folder'
.\Build.ps1 -GameDir $game
```

The script reads managed libraries from `NuclearOption_Data\Managed` and `BepInEx\core`. It writes [the plugin](#using-the-build) to `bin\GP06Crossfire.dll`. No game libraries are distributed here. The build runs locally and leaves the installed game unchanged.

## Using the build

With the game closed, follow the [installation instructions](README.md) using the new DLL in place of the one in the release. Keep only one active copy. Restore the release DLL to undo local changes.

## Source guide

[Plugin](src/Plugin.cs) registers the store. [Compatibility](src/Compatibility.cs) and [Clearance](src/Clearance.cs) handle airframes and mounts. [PodArt](src/PodArt.cs) reads the three mod-specific geometry and paint files in [resources](resources/). These are the runtime inputs. No 3D editor is required. The optional CI-22B integration uses the aircraft identifier at runtime. Harmony places the pod registration after the aircraft registration when both plugins are present. The pod plugin declares no loader dependency.

[PropellerSweep](src/PropellerSweep.cs) separates the barrel movement limit from the firing path. [SensorContacts](src/SensorContacts.cs) maintains the scan list for both manual and automatic operation.
