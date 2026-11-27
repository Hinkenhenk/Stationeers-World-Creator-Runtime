using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace WorldCreator.Runtime;

internal sealed class StarVisual : IDisposable
{
    private readonly WorldSettingData _world;
    private readonly WorldManager.WorldLight _nativeSun;
    private readonly Light _light;
    private readonly bool _skyboxSun;
    private readonly Color _lightColour;
    private readonly Color _sunColour;
    private readonly Renderer[] _stockRenderers;
    private Texture2D? _texture;
    private Material? _material;
    private GameObject? _sphere;
    private bool _applied;

    private StarVisual(WorldSettingData world, WorldManager.WorldLight nativeSun)
    {
        _world = world;
        _nativeSun = nativeSun;
        _light = nativeSun.TargetLight;
        _skyboxSun = world.SetSunInSkybox;
        _lightColour = _light.color;
        _sunColour = nativeSun.Color;
        _stockRenderers = _light.GetComponentsInChildren<Renderer>(true).Where(renderer => renderer.enabled).ToArray();
    }

    /// <summary>Builds the new visual before suppressing the stock disk so failed loads can fall back cleanly.</summary>
    internal static StarVisual Create(WorldSettingData world, WorldManager.WorldLight nativeSun, StarSettings settings)
    {
        var visual = new StarVisual(world, nativeSun);
        try
        {
            visual.Build(settings);
            visual._applied = true;
            foreach (var renderer in visual._stockRenderers) renderer.enabled = false;
            world.SetSunInSkybox = false;
            nativeSun.Color = nativeSun.TargetLight.color = settings.LightColour;
            visual._sphere!.SetActive(true);
            return visual;
        }
        catch
        {
            visual.Dispose();
            throw;
        }
    }

    /// <summary>Parents one emissive sphere to the native sun so it follows Stationeers' orbit updates.</summary>
    private void Build(StarSettings settings)
    {
        var shader = Shader.Find("Standard");
        if (shader == null || !shader.isSupported) throw new InvalidOperationException("The Standard shader is unavailable.");

        var bytes = settings.ReadTexture();
        _texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "World Creator star surface" };
        if (!ImageConversion.LoadImage(_texture, bytes, markNonReadable: true))
            throw new InvalidDataException("Unity could not decode the custom star PNG.");

        _material = new Material(shader) { name = "World Creator star material", color = Color.black };
        _material.SetFloat("_Glossiness", 0);
        _material.SetTexture("_EmissionMap", _texture);
        _material.SetColor("_EmissionColor", Color.white * settings.Glow);
        _material.EnableKeyword("_EMISSION");
        _material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;

        _sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        _sphere.SetActive(false);
        _sphere.name = "World Creator custom star";
        var collider = _sphere.GetComponent<Collider>();
        collider.enabled = false;
        Object.Destroy(collider);

        var renderer = _sphere.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = _material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

        _sphere.transform.position = _light.transform.position;
        _sphere.transform.rotation = _light.transform.rotation;
        _sphere.transform.localScale = Vector3.one * settings.Diameter;
        _sphere.transform.SetParent(_light.transform, worldPositionStays: true);
    }

    /// <summary>Restores the game state and releases both the mesh object and the owned GPU resources.</summary>
    public void Dispose()
    {
        if (_applied)
        {
            _world.SetSunInSkybox = _skyboxSun;
            if (_light != null) _light.color = _lightColour;
            if (_nativeSun.TargetLight == _light) _nativeSun.Color = _sunColour;
            foreach (var renderer in _stockRenderers)
                if (renderer != null) renderer.enabled = true;
            _applied = false;
        }
        if (_sphere != null) _sphere.SetActive(false);
        Object.Destroy(_sphere);
        Object.Destroy(_material);
        Object.Destroy(_texture);
        _sphere = null;
        _material = null;
        _texture = null;
    }
}
