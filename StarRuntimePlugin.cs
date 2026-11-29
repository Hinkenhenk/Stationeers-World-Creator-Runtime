using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace WorldCreator.Runtime;

[BepInPlugin(ModId, "World Creator Runtime Library", "0.1.013")]
public sealed class StarRuntimePlugin : BaseUnityPlugin
{
    private const string ModId = "worldcreator.stationeers.runtime";
    private static readonly ConditionalWeakTable<WorldSettingData, string> WorldSources = new();
    private static IDisposable? _visual;
    private static CompanionStarVisual? _companion;
    private static CompanionDaylight? _companionDaylight;
    private static SkyboxVisual? _skybox;
    private Harmony? _harmony;
    internal static CompanionSun? ActiveCompanion { get; private set; }

    /// <summary>Installs the hooks that connect authored worlds to the stock sun lifecycle.</summary>
    private void Awake()
    {
        _harmony = new Harmony(ModId);
        _harmony.PatchAll(typeof(StarRuntimePlugin).Assembly);
    }

    /// <summary>Restores the stock sun and releases the current appearance when the plugin is unloaded.</summary>
    private void OnDestroy()
    {
        StopVisual();
        _harmony?.UnpatchSelf();
    }

    /// <summary>Disposes of the previous visual before a world replacement or unload.</summary>
    private static void StopVisual()
    {
        ActiveCompanion = null;
        _companionDaylight?.Dispose();
        _companionDaylight = null;
        _visual?.Dispose();
        _visual = null;
        _companion?.Dispose();
        _companion = null;
        _skybox?.Dispose();
        _skybox = null;
    }

    [HarmonyPatch(typeof(WorldManager), "SetWorldPresetSettings")]
    private static class WorldSourcePatch
    {
        /// <summary>Associates each registered world object with the file the game used to load it.</summary>
        private static void Postfix(List<WorldSettingData> worldSettingData, string xmlFile)
        {
            if (worldSettingData == null || string.IsNullOrWhiteSpace(xmlFile)) return;
            foreach (var world in worldSettingData)
            {
                WorldSources.Remove(world);
                WorldSources.Add(world, xmlFile);
            }
        }
    }

    [HarmonyPatch(typeof(WorldManager), nameof(WorldManager.InitializeWorldEnvironment))]
    private static class EnvironmentPatch
    {
        /// <summary>Removes the prior visual before the game initializes a new sun.</summary>
        private static void Prefix() => StopVisual();

        /// <summary>Applies the custom star only to the matching world after Stationeers creates its native sun.</summary>
        private static void Postfix(WorldManager __instance)
        {
            var world = WorldSetting.Current?.Data;
            var nativeSun = __instance.WorldSun;
            if (world == null || !WorldSources.TryGetValue(world, out var source)) return;

            try { ActiveCompanion = CompanionSun.Read(source, world); }
            catch (Exception error)
            {
                Debug.LogWarning($"[World Creator Runtime Library] Could not read the companion star in {world.Id}: {error.Message}");
            }
            if (Application.isBatchMode) return;

            try { _skybox = SkyboxVisual.Read(source, world.Id); }
            catch (Exception error)
            {
                Debug.LogWarning($"[World Creator Runtime Library] Using the stock skybox in {world.Id}: {error.Message}");
            }
            if (ActiveCompanion is { } companion)
            {
                try { _companion = CompanionStarVisual.Create(companion); }
                catch (Exception error)
                {
                    Debug.LogWarning($"[World Creator Runtime Library] Could not display the companion star in {world.Id}: {error.Message}");
                }
                if (nativeSun?.TargetLight != null && companion.ReferenceIrradiance > 0 && (companion.TerrainLight || companion.LensFlare))
                {
                    try { _companionDaylight = CompanionDaylight.Create(companion, nativeSun.TargetLight); }
                    catch (Exception error)
                    {
                        Debug.LogWarning($"[World Creator Runtime Library] Could not start companion lighting in {world.Id}: {error.Message}");
                    }
                }
            }
            if (nativeSun?.TargetLight == null) return;
            try
            {
                var primary = world.PrimaryBody?.Id;
                var settings = StarSettings.Read(source, world.Id, string.IsNullOrWhiteSpace(primary) ? "Sun" : primary);
                if (settings?.BlackHoleValues != null) _visual = BlackHoleVisual.Create(settings);
                else if (settings != null) _visual = StarVisual.Create(world, nativeSun, settings);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[World Creator Runtime Library] Using the stock appearance in {world.Id}: {error.Message}");
            }
        }
    }

    [HarmonyPatch(typeof(OrbitalSimulation), "SetSunState")]
    private static class CompanionDaylightPatch
    {
        private static void Postfix() => _companionDaylight?.Update();
    }

    [HarmonyPatch(typeof(AtmosphericScattering), nameof(AtmosphericScattering.UpdateStaticUniforms))]
    private static class ScatteringPatch
    {
        private static void Postfix(AtmosphericScattering __instance)
        {
            if (_visual is StarVisual star) star.TintAtmosphericScattering(__instance);
        }
    }

    [HarmonyPatch(typeof(WorldManager), nameof(WorldManager.ClearWorld))]
    private static class ClearWorldPatch
    {
        /// <summary>Releases Unity objects before the game tears down the world.</summary>
        private static void Prefix() => StopVisual();
    }
}
