using System;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.Util;
using HarmonyLib;
using UnityEngine;
using Weather;

namespace WorldCreator.Runtime;

internal static class CompanionHeating
{
    private static readonly Action<Atmosphere, float> SetThingSolarEnergy =
        AccessTools.MethodDelegate<Action<Atmosphere, float>>(
            AccessTools.PropertySetter(typeof(Atmosphere), nameof(Atmosphere.SolarEnergyReceived)));

    [HarmonyPatch(typeof(GlobalGasMix), nameof(GlobalGasMix.GetGlobalGasMixTemperature), typeof(GlobalAtmosphereData))]
    private static class TemperaturePatch
    {
        private static void Postfix(GlobalGasMix __instance, GlobalAtmosphereData __0, ref TemperatureKelvin __result)
        {
            if (StarRuntimePlugin.ActiveCompanion is not { HeatAbsorption: > 0 } sun ||
                !ReferenceEquals(__0, WorldSetting.Current?.Data.GlobalAtmosphereData) || __instance.TotalQuantity() <= MoleQuantity.Zero)
                return;
            __result = ApplyAmbientHeat(sun, __result);
        }
    }

    [HarmonyPatch(typeof(PlanetaryAtmosphereSimulation), nameof(PlanetaryAtmosphereSimulation.CacheTemperatureCurveOffsets))]
    private static class TemperatureDisplayPatch
    {
        private static void Postfix()
        {
            if (StarRuntimePlugin.ActiveCompanion is { HeatAbsorption: > 0 } sun &&
                WorldSetting.Current?.Data.GlobalAtmosphereData.TotalMolesGasses() > MoleQuantity.Zero)
                PlanetaryAtmosphereSimulation.AggregateTemperature = ApplyAmbientHeat(sun, PlanetaryAtmosphereSimulation.AggregateTemperature);
        }
    }

    [HarmonyPatch(typeof(Atmosphere), nameof(Atmosphere.ReactWithCell))]
    private static class ExposedAtmospherePatch
    {
        private static void Postfix(Atmosphere __instance)
        {
            if (StarRuntimePlugin.ActiveCompanion is not { HeatAbsorption: > 0 } sun ||
                !sun.TryGetDaylight(out var direction, out var irradiance))
                return;
            var atmosphere = __instance;
            var scale = .05f;
            if (atmosphere.Mode == AtmosphereHelper.AtmosphereMode.Thing)
            {
                var thing = atmosphere.Thing;
                if (!thing || (thing.AsDynamicThing && thing.AsDynamicThing.IsChild && thing.AsDynamicThing.IsHiddenInParentSlot()))
                    return;
                scale = thing.SurfaceArea / LightManager.GridSurfaceArea * thing.SolarHeatingFactor *
                    LightManager.SolarHeatingCurve(atmosphere.Temperature.ToFloat());
            }
            else if (atmosphere.Mode != AtmosphereHelper.AtmosphereMode.World || (atmosphere.Room == null && atmosphere.Cell == null))
                return;

            var heatExchange = atmosphere.HeatExchangeRatio();
            if (!(scale > 0) || !(heatExchange > 0)) return;
            var position = atmosphere.Cell?.Position ?? atmosphere.WorldPosition;
            var energy = irradiance * sun.HeatAbsorption * scale * heatExchange *
                AtmosphericsManager.Instance.TickSpeedSeconds * Mathf.Max(0, WeatherManager.GetSolarRatioAt(position.y));
            if (!(energy > 0) || float.IsInfinity(energy) || !CanSeeSun(position, direction)) return;

            lock (atmosphere)
            {
                atmosphere.GasMixture.AddEnergy(new MoleEnergy(energy));
                if (atmosphere.Mode == AtmosphereHelper.AtmosphereMode.Thing)
                {
                    SetThingSolarEnergy(atmosphere, atmosphere.SolarEnergyReceived + energy);
                    atmosphere.Thing.EnergyRadiated -= energy;
                }
                else atmosphere.SolarEnergy += energy;
            }
        }
    }

    private static bool CanSeeSun(Vector3 position, Vector3 direction)
    {
        var manager = LightManager.Instance;
        if (manager == null || !manager.IsRunning) return false;
        var end = position + direction * LightManager.LightCastDistance;
        var cell = position.GridCenter();
        var previous = position;
        var steps = new Vector3(2 / Mathf.Abs(direction.x), 2 / Mathf.Abs(direction.y), 2 / Mathf.Abs(direction.z));
        var offset = position - cell;
        var next = new Vector3(FirstBoundary(direction.x, offset.x), FirstBoundary(direction.y, offset.y),
            FirstBoundary(direction.z, offset.z));
        while (true)
        {
            if (!LightManager.CanSee(position, end, cell, previous)) return false;
            if (Mathf.Min(next.x, Mathf.Min(next.y, next.z)) >= LightManager.LightCastDistance) return true;
            previous = cell;
            if (next.x <= next.y && next.x <= next.z) { cell.x += Mathf.Sign(direction.x) * 2; next.x += steps.x; }
            else if (next.y <= next.z) { cell.y += Mathf.Sign(direction.y) * 2; next.y += steps.y; }
            else { cell.z += Mathf.Sign(direction.z) * 2; next.z += steps.z; }
        }
    }

    private static float FirstBoundary(float direction, float offset) => direction == 0 ? float.PositiveInfinity :
        Mathf.Max(0, 1 - Mathf.Sign(direction) * offset) / Mathf.Abs(direction);

    private static TemperatureKelvin ApplyAmbientHeat(CompanionSun sun, TemperatureKelvin temperature)
    {
        if (!sun.TryGetDaylight(out var direction, out var irradiance))
            return temperature;
        var heat = irradiance * direction.y * sun.HeatAbsorption * Mathf.Max(0, WeatherManager.GetSolarRatioAt(0));
        return new TemperatureKelvin(CompanionSolarMath.TemperatureWithSunlight(temperature.ToDouble(), heat));
    }
}
