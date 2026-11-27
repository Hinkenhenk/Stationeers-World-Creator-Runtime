using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace WorldCreator.Runtime;

[BepInPlugin(ModId, "World Creator Runtime", "0.1.0")]
public sealed class StarRuntimePlugin : BaseUnityPlugin
{
    private const string ModId = "worldcreator.stationeers.runtime";
    private static readonly ConditionalWeakTable<WorldSettingData, string> WorldSources = new();
    private static StarVisual? _visual;
    private Harmony? _harmony;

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
        _visual?.Dispose();
        _visual = null;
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
            if (Application.isBatchMode || world == null || nativeSun?.TargetLight == null ||
                !WorldSources.TryGetValue(world, out var source)) return;

            try
            {
                var primary = world.PrimaryBody?.Id;
                var settings = StarSettings.Read(source, world.Id, string.IsNullOrWhiteSpace(primary) ? "Sun" : primary);
                if (settings != null) _visual = StarVisual.Create(world, nativeSun, settings);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[World Creator Runtime] Using the stock sun in {world.Id}: {error.Message}");
            }
        }
    }

    [HarmonyPatch(typeof(WorldManager), nameof(WorldManager.ClearWorld))]
    private static class ClearWorldPatch
    {
        /// <summary>Releases Unity objects before the game tears down the world.</summary>
        private static void Prefix() => StopVisual();
    }
}
