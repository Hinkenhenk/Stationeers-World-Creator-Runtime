using System;
using System.IO;
using System.Xml;
using System.Xml.Linq;
using Assets.Scripts;
using Assets.Scripts.Inventory;
using Assets.Scripts.Objects.Electrical;
using HarmonyLib;
using TerrainSystem;
using UnityEngine;
using Weather;

namespace WorldCreator.Runtime;

internal sealed class StormSunlight(string eventId, float seconds)
{
    private sealed class State(StormSunlightFade fade, bool active, bool affectsOrbit, float stormRatio, float directRatio)
    {
        internal readonly StormSunlightFade Fade = fade;
        internal readonly bool Active = active;
        internal readonly bool AffectsOrbit = affectsOrbit;
        internal readonly float StormRatio = stormRatio;
        internal readonly float DirectRatio = directRatio;
    }

    internal static volatile StormSunlight? Current;
    private volatile State? _state;

    internal static StormSunlight? Read(string worldXml, string worldId)
    {
        var path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(worldXml))!, "worldcreator-storm-sunlight.config");
        if (!File.Exists(path)) return null;
        using var reader = XmlReader.Create(path, new XmlReaderSettings
            { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4096 });
        var config = XElement.Load(reader);
        if ((string?)config.Attribute("WorldId") != worldId) return null;
        var id = (string?)config.Attribute("WeatherId");
        var duration = (float?)config.Attribute("Seconds") ?? 0;
        if (config.Name != "StormSunlight" || (int?)config.Attribute("Version") != 1 ||
            string.IsNullOrWhiteSpace(id) || !(duration > 0 && duration <= 120))
            throw new InvalidDataException("A storm sunlight transition needs a weather ID and a duration between 0 and 120 seconds.");
        var result = new StormSunlight(id!, duration);
        result.ObserveWeather(alreadyLoaded: true);
        return result;
    }

    private void ObserveWeather(bool alreadyLoaded = false)
    {
        var weather = WeatherManager.CurrentWeatherEvent;
        var previous = _state;
        var now = GameManager.GameTime;
        if (WeatherManager.IsWeatherEventRunning)
        {
            if (weather?.Id != eventId || weather.SolarRatio == null) { _state = null; return; }
            if (previous?.Active == true) return;
            float ratio = weather.SolarRatio;
            var directRatio = weather.DirectionalLight == null ? ratio : Math.Max(ratio, weather.DirectionalLight.GetIntensity());
            var from = previous?.Fade.Amount(now) ?? (alreadyLoaded ? 1f : 0f);
            var startedAt = previous == null && GameManager.RunSimulation && WeatherManager.WeatherStartTime > 0
                ? Math.Min(now, WeatherManager.WeatherStartTime) : now;
            _state = new State(new StormSunlightFade(from, 1, startedAt, seconds), true, weather.ActiveInOrbit, ratio, directRatio);
        }
        else if (previous?.Active == true)
        {
            _state = new State(new StormSunlightFade(previous.Fade.Amount(now), 0, now, seconds), false,
                previous.AffectsOrbit, previous.StormRatio, previous.DirectRatio);
        }
    }

    private bool TryGetTransition(float height, out (float Ratio, float DirectRatio, float PanelLimit) sample)
    {
        sample = default;
        var state = _state;
        var now = GameManager.GameTime;
        if (state == null || !state.Fade.IsMoving(now) || (!state.AffectsOrbit && WeatherManager.IsAboveStormHeight(height)))
            return false;
        var amount = state.Fade.Amount(now);
        sample = (StormSunlightFade.Ratio(state.StormRatio, amount), StormSunlightFade.Ratio(state.DirectRatio, amount),
            StormSunlightFade.PanelLimit(amount));
        return true;
    }

    internal static (float Ratio, float PanelLimit) SolarExposure(float height)
    {
        if (Current?.TryGetTransition(height, out var fade) == true) return (fade.Ratio, fade.PanelLimit);
        return (WeatherManager.GetSolarRatioAt(height), WeatherManager.CurrentEventAffects(height) ? 1.6f : 1.4f);
    }

    internal void UpdatePrimaryLight()
    {
        var height = InventoryManager.ParentPosition.y;
        if (!TryGetTransition(height, out var fade) || !OrbitalSimulation.WorldSun) return;
        var maximum = WorldSetting.Current.MaxSunIntensity;
        var sun = WorldManager.HasGravityAtHeight(height)
            ? Mathf.Clamp(OrbitalViewController.AdjustSunElevation(OrbitalSimulation.WorldSunVector.y) / .01f, 0, maximum)
            : maximum;
        var intensity = sun * (1f - OrbitalSimulation.EclipseRatio) * fade.DirectRatio;
        OrbitalSimulation.SolarIntensity = intensity;
        OrbitalSimulation.WorldSun.intensity = intensity;
        if (CursorManager.DefaultEasyFlareEnabled && OrbitalSimulation.WorldSunFlare)
            OrbitalSimulation.WorldSunFlare.Opacity = VoxelTerrain.TerrainIsBlockingSun ? 0
                : Mathf.Clamp01(intensity - WeatherManager.Instance.weatherFlareIntensityOffset);
    }

    [HarmonyPatch(typeof(WeatherManager), nameof(WeatherManager.IsWeatherEventRunning), MethodType.Setter)]
    private static class WeatherRunningPatch
    {
        private static void Postfix() => Current?.ObserveWeather();
    }

    [HarmonyPatch(typeof(SolarPanel), nameof(SolarPanel.PowerGenerated))]
    private static class SolarPanelPatch
    {
        private static void Postfix(SolarPanel __instance, float ____panelArea, ref float __result)
        {
            if (Current?.TryGetTransition(__instance.Position.y, out var fade) == true)
                __result = CompanionSolarMath.PanelOutput(OrbitalSimulation.SolarIrradiance, ____panelArea,
                    fade.Ratio, 1f, __instance.MaxPowerGenerated, fade.PanelLimit).Watts;
        }
    }
}
