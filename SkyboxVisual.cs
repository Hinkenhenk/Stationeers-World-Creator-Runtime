using System;
using System.IO;
using System.Xml;
using System.Xml.Linq;
using Assets.Scripts;
using UnityEngine;
using Object = UnityEngine.Object;

namespace WorldCreator.Runtime;

internal sealed class SkyboxVisual : IDisposable
{
    private static readonly string[] FaceProperties = { "_FrontTex", "_BackTex", "_LeftTex", "_RightTex", "_UpTex", "_DownTex" };
    private static readonly string[] TintProperties = { "_SkyTint", "_Tint", "_TintColor", "_SkyColor" };
    private static readonly string[] LiveProperties = { "_Exposure", "_AtmosphereThickness", "_Eclipse" };
    private readonly Texture2D?[] _faces = new Texture2D?[6];
    private readonly Material _worldMaterial;
    private readonly Material _material;
    private readonly bool _usesPanorama;
    private Skybox? _cameraSkybox;
    private Camera? _camera;
    private Material? _previousCameraMaterial;
    private bool _cameraSkyboxEnabled;
    private bool _addedComponent;

    private SkyboxVisual(Material worldMaterial, Material material, bool usesPanorama)
    {
        _worldMaterial = worldMaterial;
        _material = material;
        _usesPanorama = usesPanorama;
    }

    internal static SkyboxVisual? Read(string worldXml, string worldId)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(worldXml))!;
        var path = Path.Combine(directory, "worldcreator-skybox.config");
        if (!File.Exists(path)) return null;
        using var reader = XmlReader.Create(path, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4096
        });
        var settings = XElement.Load(reader);
        if ((string?)settings.Attribute("WorldId") != worldId) return null;
        if (settings.Name != "CustomSkybox" || (string?)settings.Attribute("Version") != "1")
            throw new InvalidDataException("Unsupported custom skybox descriptor.");

        var worldMaterial = RenderSettings.skybox;
        if (worldMaterial == null) throw new InvalidOperationException("The world skybox material is unavailable.");
        var tint = StarSettings.ReadColour((string?)settings.Attribute("Tint"));
        var panorama = (bool?)settings.Attribute("HasTexture") == true;
        var shader = panorama ? Shader.Find("Skybox/6 Sided") : worldMaterial.shader;
        if (shader == null || !shader.isSupported) throw new InvalidOperationException("The skybox shader is unavailable.");
        var material = panorama ? new Material(shader) : new Material(worldMaterial);
        var visual = new SkyboxVisual(worldMaterial, material, panorama);
        try
        {
            material.name = "World Creator skybox";
            if (panorama) visual.BuildFaces(Path.Combine(directory, "worldcreator-skybox.png"));
            visual.ApplyTint(tint);
            Camera.onPreCull += visual.BeforeCameraCull;
            return visual;
        }
        catch
        {
            visual.Dispose();
            throw;
        }
    }

    private void ApplyTint(Color tint)
    {
        if (tint == Color.white) return;
        foreach (var property in TintProperties)
        {
            if (!_material.HasProperty(property)) continue;
            var colour = _material.GetColor(property);
            _material.SetColor(property, new Color(colour.r * tint.r, colour.g * tint.g, colour.b * tint.b, colour.a));
            return;
        }
        throw new InvalidOperationException("The installed skybox shader has no sky tint property.");
    }

    private void BuildFaces(string path)
    {
        var bytes = StarSettings.ReadTexture(path, panorama: true);
        var panorama = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            if (!ImageConversion.LoadImage(panorama, bytes, markNonReadable: false))
                throw new InvalidDataException("Unity could not decode the skybox PNG.");
            var width = panorama.width;
            var height = panorama.height;
            var pixels = panorama.GetPixels32();
            var size = Math.Max(1, width / 4);
            var facePixels = new Color32[size * size];
            for (var face = 0; face < _faces.Length; face++)
            {
                for (var y = 0; y < size; y++)
                    for (var x = 0; x < size; x++)
                    {
                        var horizontal = size == 1 ? 0 : 2d * x / (size - 1) - 1;
                        var vertical = size == 1 ? 0 : 2d * y / (size - 1) - 1;
                        var (u, v) = SkyboxPanorama.TextureCoordinates(face, horizontal, vertical);
                        var colour = pixels[Math.Min(height - 1, (int)(v * height)) * width + ((int)(u * width) % width)];
                        colour.a = 255;
                        facePixels[y * size + x] = colour;
                    }
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
                {
                    name = "World Creator skybox face",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                _faces[face] = texture;
                texture.SetPixels32(facePixels);
                texture.Apply(true, true);
                _material.SetTexture(FaceProperties[face], texture);
            }
        }
        finally { Object.Destroy(panorama); }
    }

    private void BeforeCameraCull(Camera camera)
    {
        if (camera != CameraController.CurrentCamera) return;
        if (RenderSettings.skybox != _worldMaterial || camera.clearFlags != CameraClearFlags.Skybox)
        {
            RestoreCamera();
            return;
        }
        if (_camera != camera || _cameraSkybox == null)
        {
            RestoreCamera();
            _camera = camera;
            var existing = camera.GetComponent<Skybox>();
            _addedComponent = existing == null;
            var component = _addedComponent ? camera.gameObject.AddComponent<Skybox>() : existing!;
            _cameraSkybox = component;
            _previousCameraMaterial = component.material;
            _cameraSkyboxEnabled = component.enabled;
            component.material = _material;
            component.enabled = true;
        }
        if (!_usesPanorama)
            foreach (var property in LiveProperties)
                if (_worldMaterial.HasProperty(property))
                    _material.SetFloat(property, _worldMaterial.GetFloat(property));
    }

    private void RestoreCamera()
    {
        if (_cameraSkybox != null && _cameraSkybox.material == _material)
        {
            _cameraSkybox.material = _previousCameraMaterial;
            _cameraSkybox.enabled = !_addedComponent && _cameraSkyboxEnabled;
            if (_addedComponent) Object.Destroy(_cameraSkybox);
        }
        _cameraSkybox = null;
        _previousCameraMaterial = null;
        _camera = null;
        _addedComponent = false;
    }

    public void Dispose()
    {
        Camera.onPreCull -= BeforeCameraCull;
        RestoreCamera();
        foreach (var face in _faces) Object.Destroy(face);
        Object.Destroy(_material);
    }
}
