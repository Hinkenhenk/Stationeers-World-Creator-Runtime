using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Assets.Scripts;
using BepInEx;
using HarmonyLib;
using TerrainSystem;
using TerrainSystem.Lods;
using UnityEngine;

namespace WorldCreator.Runtime;

[BepInPlugin(ModId, "World Creator Runtime Library", "0.1.020")]
public sealed class StarRuntimePlugin : BaseUnityPlugin
{
    private const string ModId = "worldcreator.stationeers.runtime";
    private static readonly ConditionalWeakTable<WorldSettingData, string> WorldSources = new();
    private static IDisposable? _visual;
    private static CompanionStarVisual? _companion;
    private static CompanionDaylight? _companionDaylight;
    private static SkyboxVisual? _skybox;
    private static PaintedTerrain? _paintedTerrain;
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
        StopPaintedTerrain();
        _harmony?.UnpatchSelf();
    }

    private static void StopPaintedTerrain()
    {
        _paintedTerrain?.Dispose();
        _paintedTerrain = null;
    }

    [HarmonyPatch(typeof(TerrainShaderScript), nameof(TerrainShaderScript.ApplyMaterialSettings))]
    private static class TerrainMaterialSettingsPatch
    {
        private static void Prefix() => StopPaintedTerrain();

        private static void Postfix(Material terrainMaterial, TerrainSettings terrainSettings)
        {
            var world = WorldSetting.Current?.Data;
            if (Application.isBatchMode || world == null || !WorldSources.TryGetValue(world, out var source)) return;
            try
            {
                var paint = TerrainPaintData.Read(source, world.Id);
                if (paint == null) return;
                if (paint.Size != terrainSettings.Size)
                    throw new System.IO.InvalidDataException("Terrain paint grid does not match the loaded terrain.");
                _paintedTerrain = new PaintedTerrain(paint, terrainMaterial);
                Debug.Log($"[World Creator Runtime Library] Applied terrain paint to {world.Id}.");
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[World Creator Runtime Library] Using stock terrain materials in {world.Id}. {error.Message}");
            }
        }
    }

    [HarmonyPatch(typeof(LodManager), nameof(LodManager.UpdateRenderDistance))]
    private static class PaintedTerrainDistancePatch
    {
        private static void Postfix() => _paintedTerrain?.UpdateDetailFade();
    }

    [HarmonyPatch(typeof(LodMeshRenderer), nameof(LodMeshRenderer.SetMesh))]
    private static class PaintedMeshPatch
    {
        private static void Prefix(LodMeshRenderer __instance, bool shouldRenderMesh, ref Material sharedMaterial)
        {
            if (_paintedTerrain == null || !shouldRenderMesh || __instance is not LodMeshRendererWithCollision) return;
            sharedMaterial = _paintedTerrain.MaterialAt(__instance.Transform.position) ?? sharedMaterial;
        }
    }

    [HarmonyPatch(typeof(TerrainShaderScript), nameof(TerrainShaderScript.SetTerrainDetail))]
    private static class PaintedTerrainDetailPatch
    {
        private static void Postfix()
        {
            if (_paintedTerrain != null)
                _paintedTerrain.SetTessellation(VoxelTerrain.Instance.TerrainMaterial.GetFloat("_TessEdge"));
        }
    }

    /// <summary>Disposes of the previous visual before a world replacement or unload.</summary>
    private static void StopVisual()
    {
        StormSunlight.Current = null;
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

            try { StormSunlight.Current = StormSunlight.Read(source, world.Id); }
            catch (Exception error)
            {
                Debug.LogWarning($"[World Creator Runtime Library] Using stock storm lighting in {world.Id}. {error.Message}");
            }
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
    private static class SunStatePatch
    {
        private static void Postfix()
        {
            StormSunlight.Current?.UpdatePrimaryLight();
            if (_visual is StarVisual { FlareOpacity: < 1f } star &&
                CursorManager.DefaultEasyFlareEnabled && OrbitalSimulation.WorldSunFlare)
            {
                OrbitalSimulation.WorldSunFlare.Opacity *= star.FlareOpacity;
            }
            _companionDaylight?.Update();
        }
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
        private static void Prefix()
        {
            StopVisual();
            StopPaintedTerrain();
        }
    }
}
