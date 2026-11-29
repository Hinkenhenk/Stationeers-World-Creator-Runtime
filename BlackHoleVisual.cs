using System;
using System.IO;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace WorldCreator.Runtime;

internal sealed class BlackHoleVisual : IDisposable
{
    internal static readonly (string Property, float Min, float Max)[] Controls =
    {
        ("_AccretionRadius", .01f, 40f), ("_Twist", -40f, 40f), ("_Speed", -.1f, .1f),
        ("_Temperature", .01f, 8f), ("_Redshift", 0f, 1f), ("_Emissive", 0f, 8f)
    };
    private readonly Renderer _renderer;
    private readonly int _index;
    private readonly MaterialPropertyBlock _original = new MaterialPropertyBlock();
    private Texture2D? _texture;

    /// <summary>Captures the properties of the world instance without changing a shared material.</summary>
    private BlackHoleVisual(Renderer renderer, int index)
    {
        _renderer = renderer;
        _index = index;
        renderer.GetPropertyBlock(_original, index);
    }

    /// <summary>Tints the game-instantiated Janus renderer using its existing shader and geometry.</summary>
    internal static BlackHoleVisual Create(StarSettings settings)
    {
        var planet = SkyBoxController.Instance?.Planets.FirstOrDefault(body => body != null && body.name == "Janus");
        if (planet == null) throw new InvalidDataException("The Janus skybox prefab is missing.");
        foreach (var renderer in planet.GetComponentsInChildren<MeshRenderer>(true))
        {
            var index = Array.FindIndex(renderer.sharedMaterials, material => material != null && material.shader.name == "Custom/Blackhole");
            if (index < 0) continue;
            var visual = new BlackHoleVisual(renderer, index);
            try
            {
                visual.Apply(settings);
                return visual;
            }
            catch
            {
                visual.Dispose();
                throw;
            }
        }
        throw new InvalidDataException("Janus's native black hole material was not found.");
    }

    /// <summary>Applies only the supported shader values and optional bounded PNG.</summary>
    private void Apply(StarSettings settings)
    {
        var properties = new MaterialPropertyBlock();
        _renderer.GetPropertyBlock(properties, _index);
        if (settings.SurfaceColour is Color tint) properties.SetColor("_Color", tint);
        for (var i = 0; i < Controls.Length; i++)
            if (settings.BlackHoleValues![i] is float value) properties.SetFloat(Controls[i].Property, value);
        if (!string.IsNullOrEmpty(settings.TexturePath))
        {
            var bytes = settings.ReadTexture();
            _texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "World Creator Janus disk" };
            if (!ImageConversion.LoadImage(_texture, bytes, markNonReadable: true))
                throw new InvalidDataException("Unity could not decode the accretion disk PNG.");
            properties.SetTexture("_AccretionTexture", _texture);
        }
        _renderer.SetPropertyBlock(properties, _index);
    }

    /// <summary>Restores the native renderer before releasing the optional texture.</summary>
    public void Dispose()
    {
        if (_renderer != null) _renderer.SetPropertyBlock(_original.isEmpty ? null : _original, _index);
        Object.Destroy(_texture);
        _texture = null;
    }
}
