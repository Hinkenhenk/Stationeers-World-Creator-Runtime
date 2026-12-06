# World Creator Runtime Library

Loads custom stars, Janus black holes, and skyboxes for Stationeers worlds exported by [World Creator](https://github.com/Hinkenhenk/Stationeers-World-Creator). It applies custom textures, size, tint, glow and light colour. Companion stars can also contribute to daylight, solar panel output and temperature.

Worlds exported with terrain material paint can add close-up colour, normal and roughness maps and retain the painted colours at distance. With soft edges enabled, the runtime fades distant colours and mixes close-up materials along up to 24 different material pairs. Worlds with storm sunlight transitions settings can fade sunlight when weather changes.

Install [BepInEx and StationeersLaunchPad](https://github.com/StationeersLaunchPad/StationeersLaunchPad), extract the runtime ZIP into `Documents\My Games\Stationeers\mods`, and enable **World Creator Runtime Library** alongside the world that lists it as a dependency. Players can install the runtime independently of the editor.

Build against your own Stationeers installation:

```powershell
dotnet build WorldCreator.Runtime.csproj -c Release -p:GameDir='D:\Games\steamapps\common\Stationeers'
```

The project reads game and BepInEx assemblies from that installation. The release ZIP contains the runtime DLL and mod metadata.

`StarRuntimePlugin.cs` connects to the game's world lifecycle. `StarSettings.cs` validates the exported settings and PNG. `StarVisual.cs` and `BlackHoleVisual.cs` apply and restore the custom visuals.
