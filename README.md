# Stationeers World Creator Runtime

Loads custom star appearances for Stationeers worlds exported by [World Creator](https://github.com/Hinkenhenk/Stationeers-World-Creator). The runtime follows the game's native sun orbit and applies the exported surface texture, size, glow and light colour.

Install [BepInEx and StationeersLaunchPad](https://github.com/StationeersLaunchPad/StationeersLaunchPad), extract the runtime ZIP into `Documents\My Games\Stationeers\mods`, and enable **World Creator Runtime** and the custom-star world in LaunchPad. The editor is optional for players. Worlds using stock sun visuals have no runtime dependency.

Build against your own Stationeers installation:

```powershell
dotnet build WorldCreator.Runtime.csproj -c Release -p:GameDir='D:\Games\steamapps\common\Stationeers'
```

The project reads game and BepInEx assemblies from that installation. The release ZIP contains the runtime DLL and mod metadata.

`StarRuntimePlugin.cs` connects to the game's world lifecycle, `StarSettings.cs` validates the exported settings and PNG, and `StarVisual.cs` creates and releases Unity resources.
