using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace WorldCreator.Runtime;

internal sealed class CompanionStarVisual : IDisposable
{
    private readonly RockyBody _body;
    private readonly Renderer _renderer;
    private readonly Material _originalMaterial;
    private readonly ShadowCastingMode _originalShadows;
    private readonly bool _originalProjector;
    private Texture2D? _surface;
    private Material? _material;

    private CompanionStarVisual(RockyBody body)
    {
        _body = body;
        _renderer = body.SphereRenderer.Renderer;
        _originalMaterial = _renderer.sharedMaterial;
        _originalShadows = _renderer.shadowCastingMode;
        _originalProjector = body.ShadowProjector.enabled;
    }

    internal static CompanionStarVisual Create(CompanionSun sun)
    {
        if (sun.Body.Prefab is not RockyBody body)
            throw new InvalidOperationException($"Stationeers did not create the companion body '{sun.Body.Id}'.");
        var png = StarSettings.ReadTexture(sun.TexturePath);
        var visual = new CompanionStarVisual(body);
        try
        {
            visual._surface = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "World Creator companion star surface" };
            if (!ImageConversion.LoadImage(visual._surface, png, markNonReadable: true))
                throw new InvalidDataException("Unity could not decode the companion star PNG.");
            visual._material = StarVisual.CreateEmissionMaterial(visual._surface, Color.white * sun.Glow);
            visual._renderer.sharedMaterial = visual._material;
            visual._renderer.shadowCastingMode = ShadowCastingMode.Off;
            body.ShadowProjector.enabled = false;
            Debug.Log($"[World Creator Runtime Library] Applied companion star material to {sun.Body.Id}.");
            return visual;
        }
        catch
        {
            visual.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_material != null && _renderer != null && _renderer.sharedMaterial == _material)
        {
            _renderer.sharedMaterial = _originalMaterial;
            _renderer.shadowCastingMode = _originalShadows;
            if (_body != null) _body.ShadowProjector.enabled = _originalProjector;
        }
        Object.Destroy(_material);
        Object.Destroy(_surface);
    }
}
