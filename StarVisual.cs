using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using ch.sycoforge.Flares;
using ch.sycoforge.Flares.Persistence;
using Object = UnityEngine.Object;

namespace WorldCreator.Runtime;

internal sealed class StarVisual : IDisposable
{
    private static readonly int[] ScatteringColours =
    {
        Shader.PropertyToID("u_HeightRayleighColor"),
        Shader.PropertyToID("u_RayleighColorM20"),
        Shader.PropertyToID("u_RayleighColorM10"),
        Shader.PropertyToID("u_RayleighColorO00"),
        Shader.PropertyToID("u_RayleighColorP10"),
        Shader.PropertyToID("u_RayleighColorP20"),
        Shader.PropertyToID("u_MieColorM20"),
        Shader.PropertyToID("u_MieColorO00"),
        Shader.PropertyToID("u_MieColorP20")
    };
    private readonly WorldSettingData _world;
    private readonly WorldManager.WorldLight _nativeSun;
    private readonly Light _light;
    private readonly Light? _planetarySun;
    private readonly bool _skyboxSun;
    private readonly Color _lightColour;
    private readonly Color _planetarySunColour;
    private readonly Color _sunColour;
    internal float FlareOpacity { get; }
    private readonly Renderer[] _stockRenderers;
    private Texture2D? _texture;
    private Material? _material;
    private SunBackground? _background;
    private EasyFlares? _flare;
    private FlareStyle? _stockFlare;
    private FlareStyle? _customFlare;
    private AtmosphericScattering? _tintedAtmosphere;
    private bool _applied;

    private StarVisual(WorldSettingData world, WorldManager.WorldLight nativeSun, float flareOpacity)
    {
        _world = world;
        FlareOpacity = flareOpacity;
        _nativeSun = nativeSun;
        _light = nativeSun.TargetLight;
        _skyboxSun = world.SetSunInSkybox;
        _lightColour = _light.color;
        var planetarySun = OrbitalSimulation.PlanetarySun;
        if (planetarySun != null && planetarySun.transform.parent == _light.transform)
        {
            _planetarySun = planetarySun;
            _planetarySunColour = planetarySun.color;
        }
        _sunColour = nativeSun.Color;
        _stockRenderers = _light.GetComponentsInChildren<Renderer>(true).Where(renderer => renderer.enabled).ToArray();
    }

    /// <summary>Builds the new visual before suppressing the stock disk so failed loads can fall back cleanly.</summary>
    internal static StarVisual Create(WorldSettingData world, WorldManager.WorldLight nativeSun, StarSettings settings)
    {
        var visual = new StarVisual(world, nativeSun, settings.FlareOpacity);
        try
        {
            var replaceSurface = !string.IsNullOrEmpty(settings.TexturePath) || settings.Diameter != 4f || settings.Glow != 1f
                || (settings.SurfaceColour ?? Color.white) != Color.white;
            if (replaceSurface) visual.Build(settings);
            visual._applied = true;
            if (replaceSurface)
            {
                foreach (var renderer in visual._stockRenderers) renderer.enabled = false;
                world.SetSunInSkybox = false;
            }
            if (settings.SurfaceColour is Color tint && tint != Color.white)
                visual.TintFlare(tint);
            nativeSun.Color = nativeSun.TargetLight.color = settings.LightColour;
            if (visual._planetarySun != null) visual._planetarySun.color = settings.LightColour;
            return visual;
        }
        catch
        {
            visual.Dispose();
            throw;
        }
    }

    internal void TintAtmosphericScattering(AtmosphericScattering atmosphere)
    {
        if (!_applied || !_world.AtmosphericScattering || !ReferenceEquals(WorldSetting.Current?.Data, _world) || _light == null)
            return;
        var tint = _nativeSun.Color;
        // A weather override supplies its own lighting and scattering colours.
        if (tint == Color.white || _light.color != tint) return;

        var multiplier = new Vector4(tint.r, tint.g, tint.b, 1f);
        foreach (var property in ScatteringColours)
            Shader.SetGlobalVector(property, Vector4.Scale(Shader.GetGlobalVector(property), multiplier));
        _tintedAtmosphere = atmosphere;
    }

    private void TintFlare(Color tint)
    {
        _flare = _light.GetComponent<EasyFlares>();
        if (_flare == null || _flare.Style == null) return;

        _stockFlare = _flare.Style;
        _customFlare = CreateTintedFlareStyle(_stockFlare, tint);
        _flare.Style = _customFlare;
    }

    internal static FlareStyle CreateTintedFlareStyle(FlareStyle template, Color tint)
    {
        var style = ScriptableObject.CreateInstance<FlareStyle>();
        style.Name = template.Name + " (World Creator)";
        style.ColorBase = template.ColorBase;
        style.IsLinear = template.IsLinear;
        style.Force_SM_2_0 = template.Force_SM_2_0;
        style.SoloFlares = template.SoloFlares;
        foreach (var source in template.FlareElements)
        {
            if (source == null) continue;
            var element = Object.Instantiate(source);
            style.FlareElements.Add(element);
            element.TintColor = new Color(tint.r, tint.g, tint.b, source.TintColor.a);
        }
        return style;
    }

    internal static void DestroyFlareStyle(FlareStyle? style)
    {
        if (style == null) return;
        foreach (var element in style.FlareElements) Object.Destroy(element);
        Object.Destroy(style);
    }

    /// <summary>Draws the emissive sun after the skybox at far depth.</summary>
    private void Build(StarSettings settings)
    {
        LoadSurface(settings);
        _material = CreateEmissionMaterial(_texture!, (settings.SurfaceColour ?? Color.white) * settings.Glow);
        _background = new SunBackground(_world, _light, _material, settings.Diameter);
    }

    internal static Material CreateEmissionMaterial(Texture2D surface, Color emission)
    {
        var shader = Shader.Find("Standard");
        if (shader == null || !shader.isSupported) throw new InvalidOperationException("The Standard shader is unavailable.");

        var material = new Material(shader) { name = "World Creator star material", color = Color.black };
        material.SetFloat("_Glossiness", 0);
        material.SetTexture("_EmissionMap", surface);
        material.SetColor("_EmissionColor", emission);
        material.EnableKeyword("_EMISSION");
        material.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
        material.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        return material;
    }

    /// <summary>Uses the exported PNG or generates a warm surface with a neutral base for explicit tints.</summary>
    private void LoadSurface(StarSettings settings)
    {
        if (!string.IsNullOrEmpty(settings.TexturePath))
        {
            var bytes = settings.ReadTexture();
            _texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "World Creator star surface" };
            if (!ImageConversion.LoadImage(_texture, bytes, markNonReadable: true))
                throw new InvalidDataException("Unity could not decode the custom star PNG.");
            return;
        }

        const int width = 256;
        const int height = 128;
        var neutral = (settings.SurfaceColour ?? Color.white) != Color.white;
        _texture = new Texture2D(width, height, TextureFormat.RGBA32, true) { name = "World Creator tinted star" };
        var pixels = new Color[width * height];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var grain = Mathf.PerlinNoise(x * .075f, y * .075f) * .5f + Mathf.PerlinNoise(x * .025f + 7f, y * .025f + 11f) * .5f;
                pixels[y * width + x] = neutral ? Color.Lerp(new Color(.35f, .35f, .35f), Color.white, grain)
                    : Color.Lerp(new Color(1f, .24f, .025f), new Color(1f, .82f, .22f), .35f + grain * .65f);
            }
        _texture.SetPixels(pixels);
        _texture.Apply(true, true);
    }

    /// <summary>Restores the game state and releases the background draw and owned GPU resources.</summary>
    public void Dispose()
    {
        if (_applied)
        {
            _applied = false;
            if (_flare != null && _stockFlare != null && ReferenceEquals(_flare.Style, _customFlare))
                _flare.Style = _stockFlare;
            if (_background != null)
            {
                _world.SetSunInSkybox = _skyboxSun;
                foreach (var renderer in _stockRenderers)
                    if (renderer != null) renderer.enabled = true;
            }
            if (_light != null) _light.color = _lightColour;
            if (_planetarySun != null) _planetarySun.color = _planetarySunColour;
            if (_nativeSun.TargetLight == _light) _nativeSun.Color = _sunColour;
            if (_tintedAtmosphere != null && ReferenceEquals(WorldSetting.Current?.Data, _world))
                _tintedAtmosphere.UpdateStaticUniforms();
            _tintedAtmosphere = null;
        }
        _background?.Dispose();
        _background = null;
        Object.Destroy(_material);
        Object.Destroy(_texture);
        DestroyFlareStyle(_customFlare);
        _material = null;
        _texture = null;
        _customFlare = null;
        _stockFlare = null;
        _flare = null;
    }
}
