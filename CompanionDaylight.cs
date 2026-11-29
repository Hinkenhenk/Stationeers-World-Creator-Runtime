using System;
using Assets.Scripts;
using Assets.Scripts.Serialization;
using ch.sycoforge.Flares;
using ch.sycoforge.Flares.Persistence;
using TerrainSystem;
using UnityEngine;
using Weather;
using Object = UnityEngine.Object;

namespace WorldCreator.Runtime;

internal sealed class CompanionDaylight : IDisposable
{
    private readonly CompanionSun _sun;
    private readonly GameObject _source;
    private Light? _light;
    private EasyFlares? _flare;
    private FlareStyle? _style;

    private CompanionDaylight(CompanionSun sun)
    {
        _sun = sun;
        _source = new GameObject("World Creator companion daylight");
        _source.SetActive(false);
    }

    internal static CompanionDaylight Create(CompanionSun sun, Light primary)
    {
        var daylight = new CompanionDaylight(sun);
        try
        {
            if (sun.TerrainLight)
            {
                var light = daylight._source.AddComponent<Light>();
                daylight._light = light;
                light.type = LightType.Directional;
                light.intensity = 0;
                light.color = sun.LightColour;
                light.renderMode = LightRenderMode.ForcePixel;
                light.cullingMask = primary.cullingMask;
                light.shadows = primary.shadows;
                light.shadowStrength = primary.shadowStrength;
                light.shadowBias = primary.shadowBias;
                light.shadowNormalBias = primary.shadowNormalBias;
            }
            if (sun.LensFlare) daylight.CreateFlare(primary.GetComponent<EasyFlares>());
            daylight._source.SetActive(true);
            return daylight;
        }
        catch
        {
            daylight.Dispose();
            throw;
        }
    }

    private void CreateFlare(EasyFlares? template)
    {
        if (template == null || template.Style == null) return;
        var flare = _source.AddComponent<EasyFlares>();
        _flare = flare;
        _style = StarVisual.CreateTintedFlareStyle(template.Style, _sun.LightColour);
        flare.Style = _style;
        flare.CameraMode = template.CameraMode;
        flare.RenderCamera = template.RenderCamera;
        flare.RenderCameras = template.RenderCameras;
        flare.Layer = template.Layer;
        flare.OcclusionMode = template.OcclusionMode;
        flare.OcclusionMask = template.OcclusionMask;
        flare.OcculsionResolution = template.OcculsionResolution;
        flare.OcculsionRadius = template.OcculsionRadius;
        flare.Opacity = 0;
    }

    internal void Update()
    {
        var camera = CameraController.CurrentCamera;
        if (camera == null || !_sun.TryGetDaylight(out var direction, out var irradiance))
        {
            if (_light != null) _light.enabled = false;
            if (_flare != null) _flare.enabled = false;
            return;
        }

        var origin = CameraController.EffectiveCameraPosition;
        _source.transform.SetPositionAndRotation(origin + direction * 190, Quaternion.LookRotation(-direction));
        var weatherRatio = Mathf.Max(0, WeatherManager.GetSolarRatioAt(origin.y));
        var intensity = Mathf.Clamp01(direction.y / .01f) * Mathf.Min(3, irradiance / 1367f) *
            weatherRatio * WorldSetting.Current.MaxSunIntensity;
        if (_light != null)
        {
            _light.intensity = intensity;
            _light.enabled = intensity > 0;
        }
        if (_flare != null)
        {
            _flare.enabled = Settings.CurrentData.LensFlares;
            var terrain = VoxelTerrain.Instance;
            _flare.Opacity = _flare.enabled && (terrain == null || !terrain.OctreeRaycast(origin, direction)) ? Mathf.Clamp01(intensity) : 0;
        }
    }

    public void Dispose()
    {
        _source.SetActive(false);
        Object.Destroy(_source);
        StarVisual.DestroyFlareStyle(_style);
    }
}
