using System;
using System.IO;
using System.Xml;
using System.Xml.Linq;
using UnityEngine;

namespace WorldCreator.Runtime;

internal sealed class CompanionSun
{
    internal readonly CelestialBody Body;
    internal readonly string TexturePath;
    internal readonly float Glow;
    internal readonly float ReferenceIrradiance;
    internal readonly float ReferenceDistanceKm;
    internal readonly Color LightColour;
    internal readonly bool TerrainLight;
    internal readonly bool LensFlare;
    internal readonly bool SolarPower;
    internal readonly float HeatAbsorption;

    private CompanionSun(CelestialBody body, string texturePath, float glow, float referenceIrradiance,
        float referenceDistanceKm, Color lightColour, bool terrainLight, bool lensFlare, bool solarPower, float heatAbsorption)
    {
        Body = body;
        TexturePath = texturePath;
        Glow = glow;
        ReferenceIrradiance = referenceIrradiance;
        ReferenceDistanceKm = referenceDistanceKm;
        LightColour = lightColour;
        TerrainLight = terrainLight;
        LensFlare = lensFlare;
        SolarPower = solarPower;
        HeatAbsorption = heatAbsorption;
    }

    internal static CompanionSun? Read(string worldXml, WorldSettingData world)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(worldXml))!;
        var config = Path.Combine(directory, "worldcreator-companion-star.config");
        if (!File.Exists(config)) return null;
        using var reader = XmlReader.Create(config, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4096
        });
        var settings = XElement.Load(reader);
        if ((string?)settings.Attribute("WorldId") != world.Id) return null;
        if (settings.Name != "CompanionStar" || (string?)settings.Attribute("Version") != "1")
            throw new InvalidDataException("Unsupported companion star descriptor.");

        var bodyId = (string?)settings.Attribute("BodyId");
        if (string.IsNullOrWhiteSpace(bodyId) || bodyId == world.PlayableBody?.Id ||
            world.CelestialBodies.Find(bodyId) is not RockyBodyReference ||
            OrbitalSimulation.System.Find<CelestialBody>(bodyId) is not { } body)
            throw new InvalidDataException("The companion star requires an orbiting rocky-body reference.");

        var glow = StarSettings.ReadNumber((string?)settings.Attribute("Glow"), 0, 8);
        var irradiance = StarSettings.ReadNumber((string?)settings.Attribute("Irradiance") ?? "0", 0, 100000);
        var distance = irradiance > 0 ?
            StarSettings.ReadNumber((string?)settings.Attribute("ReferenceDistanceKm"), 1, 1e10f) : 1;
        var colour = StarSettings.ReadColour((string?)settings.Attribute("LightRgb") ?? "1,1,1");
        var terrainLight = (bool?)settings.Attribute("TerrainLight") ?? irradiance > 0;
        var lensFlare = (bool?)settings.Attribute("LensFlare") ?? irradiance > 0;
        var solarPower = (bool?)settings.Attribute("SolarPower") ?? irradiance > 0;
        var heat = (bool?)settings.Attribute("SolarHeating") == true
            ? StarSettings.ReadNumber((string?)settings.Attribute("HeatAbsorption") ?? "0.25", 0, 1) : 0;
        return new CompanionSun(body, Path.Combine(directory, "worldcreator-companion-star.png"), glow, irradiance, distance, colour,
            terrainLight, lensFlare, solarPower, heat);
    }

    internal float Irradiance => CompanionSolarMath.IrradianceAtDistance(ReferenceIrradiance, ReferenceDistanceKm, Body.DistanceToPlayer);

    internal bool TryGetDaylight(out Vector3 direction, out float irradiance)
    {
        direction = Body.WorldVector;
        irradiance = direction.y > 0 ? Irradiance : 0;
        return irradiance > 0;
    }
}
