using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Motherboards;
using HarmonyLib;
using Objects.Electrical;
using TerrainSystem;
using UnityEngine;
using Weather;

namespace WorldCreator.Runtime;

internal static class CompanionSolarPanels
{
    private sealed class Exposure
    {
        internal CompanionSun Sun = null!;
        internal float Watts;
        internal float Capacity;
    }

    private static readonly ConditionalWeakTable<SolarPanel, Exposure> Exposures = new();
    private static readonly Vector3[] RayOffsets =
    {
        new Vector3(0, 0, .5f), new Vector3(.5f, .5f, .5f), new Vector3(-.5f, .5f, .5f),
        new Vector3(.5f, -.5f, .5f), new Vector3(-.5f, -.5f, .5f)
    };

    [HarmonyPatch(typeof(SolarPanel), nameof(SolarPanel.CalculateSolarEfficiency))]
    private static class ExposurePatch
    {
        private static void Postfix(SolarPanel __instance, List<SolarPanelArm> ____panelArms, float ____panelArea)
        {
            var sun = StarRuntimePlugin.ActiveCompanion;
            if (sun == null || !sun.SolarPower || sun.ReferenceIrradiance <= 0) return;
            if (!sun.TryGetDaylight(out var direction, out var irradiance) || ____panelArms.Count == 0)
            {
                Exposures.Remove(__instance);
                return;
            }

            var exposure = Exposures.GetValue(__instance, static _ => new Exposure());
            exposure.Sun = sun;
            var efficiency = 0f;
            foreach (var arm in ____panelArms)
                efficiency += MeasureArm(arm, direction, __instance.CollisionMask);
            var height = __instance.Position.y;
            (exposure.Watts, exposure.Capacity) = CompanionSolarMath.PanelOutput(irradiance, ____panelArea, WeatherManager.GetSolarRatioAt(height),
                efficiency / ____panelArms.Count, __instance.MaxPowerGenerated, WeatherManager.CurrentEventAffects(height));
        }
    }

    [HarmonyPatch(typeof(SolarPanel), "Efficiency", MethodType.Getter)]
    private static class TooltipEfficiencyPatch
    {
        private static void Postfix(SolarPanel __instance, ref int __result)
        {
            if (TryGetPanelReadings(__instance, out var ratio, out _))
                __result = Mathf.RoundToInt(ratio * (1 - __instance.RepairRatio) * 100);
        }
    }

    [HarmonyPatch(typeof(SolarPanel), nameof(SolarPanel.GetLogicValue), typeof(LogicType))]
    private static class LogicReadingsPatch
    {
        private static void Postfix(SolarPanel __instance, LogicType __0, ref double __result)
        {
            if ((__0 == LogicType.Ratio || __0 == LogicType.Maximum) &&
                TryGetPanelReadings(__instance, out var ratio, out var capacity))
                __result = __0 == LogicType.Ratio ? ratio : capacity;
        }
    }

    private static bool TryGetPanelReadings(SolarPanel panel, out float ratio, out float capacity)
    {
        ratio = capacity = 0;
        var sun = StarRuntimePlugin.ActiveCompanion;
        if (sun == null || !Exposures.TryGetValue(panel, out var exposure) || exposure.Sun != sun || !(exposure.Capacity > 0))
            return false;

        var primaryCapacity = panel.GenerationEfficiency > 0 || (OrbitalSimulation.WorldSunVector.y > 0 && !OrbitalSimulation.IsEclipse)
            ? panel.PowerGenerated() : 0;
        capacity = primaryCapacity + exposure.Capacity;
        ratio = CompanionSolarMath.PanelRatio(primaryCapacity * panel.GenerationEfficiency, exposure.Watts, capacity);
        return true;
    }

    [HarmonyPatch(typeof(SolarPanel), nameof(SolarPanel.GenerationRate), MethodType.Getter)]
    private static class GenerationPatch
    {
        private static void Postfix(SolarPanel __instance, ref float ____generated, ref float __result)
        {
            var sun = StarRuntimePlugin.ActiveCompanion;
            if (sun == null || !Exposures.TryGetValue(__instance, out var exposure) || exposure.Sun != sun ||
                !(exposure.Watts > 0) || __instance.IsBroken || __instance.CurrentBuildStateIndex != __instance.BuildStates.Count - 1)
                return;

            ____generated += exposure.Watts * (1 - __instance.RepairRatio);
            __result = ____generated > SolarPanel.MinimumToProvide ? ____generated : 0;
        }
    }

    private static float MeasureArm(SolarPanelArm arm, Vector3 direction, LayerMask mask)
    {
        var cells = arm.Cells;
        var facing = Mathf.Max(0, 1 - (cells.forward - direction).magnitude);
        if (!(facing > 0)) return 0;
        var terrain = VoxelTerrain.Instance;
        if (terrain != null && terrain.OctreeRaycast(cells.position, direction)) return 0;

        var count = arm.SingleRaycast ? 1 : RayOffsets.Length;
        var visible = 0;
        for (var i = 0; i < count; i++)
        {
            var origin = cells.position + cells.rotation * RayOffsets[i];
            if (!Physics.Raycast(origin, direction, Mathf.Infinity, mask, QueryTriggerInteraction.Ignore)) visible++;
        }
        return facing * visible / count;
    }
}
