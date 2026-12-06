using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace WorldCreator.Runtime;

internal sealed partial class PaintedTerrain
{
    // shortcut: the 24 longest boundaries get close-up blends, increase the texture budget if worlds need more.
    private const int MaxTransitionPairs = 24;
    private const int TransitionDetailSize = 256;
    private static readonly int[] AlbedoMaps = { Shader.PropertyToID("_MainTex1"), Shader.PropertyToID("_MainTex2") };
    private static readonly int[] NormalMaps = { Shader.PropertyToID("_BumpMap1"), Shader.PropertyToID("_BumpMap2") };
    private readonly Dictionary<(byte First, byte Second, int Quarter), Material> _transitions = new();

    private void BuildTransitionMaterials(Color32[][] roughnessSources)
    {
        var pixels = new Dictionary<Texture, Color32[]>();
        var packedDisplacement = roughnessSources[0];
        foreach (var pair in _paint.CommonEdgePairs(MaxTransitionPairs))
        {
            var first = pair.First == 0 ? _stock : _materials[pair.First - 1]!;
            var second = _materials[pair.Second - 1]!;
            try
            {
                var packedFirst = roughnessSources[pair.First];
                var packedSecond = roughnessSources[pair.Second];
                for (var quarter = 1; quarter <= 3; quarter++)
                {
                    var weight = quarter / 4f;
                    var material = new Material(_stock) { name = $"{first.name} / {second.name} ({quarter}/4)" };
                    _objects.Add(material);
                    var albedo = BlendDetail(AlbedoMaps[0], linear: false);
                    var normal = BlendDetail(NormalMaps[0], linear: true);
                    TerrainShaderScript.SetDetailAlbedoOne(material, albedo);
                    TerrainShaderScript.SetNormalMapOne(material, normal);
                    TerrainShaderScript.SetDetailTexTwo(material, pair.First == 0 ? BlendDetail(AlbedoMaps[1], linear: false) : albedo);
                    TerrainShaderScript.SetNormalMapTwo(material, pair.First == 0 ? BlendDetail(NormalMaps[1], linear: true) : normal);
                    TerrainShaderScript.SetEmissionIntensityOne(material, pair.First == 0 ? first.GetFloat("_EmissionIntensityOne") * (1f - weight) : 0f);
                    TerrainShaderScript.SetEmissionIntensityTwo(material, pair.First == 0 ? first.GetFloat("_EmissionIntensityTwo") * (1f - weight) : 0f);

                    // Keep the displacement channels identical to the surrounding terrain.
                    var packed = new Color32[packedDisplacement.Length];
                    for (int i = 0; i < packed.Length; i++)
                    {
                        var roughness = Color32.Lerp(packedFirst[i], packedSecond[i], weight);
                        var displacement = packedDisplacement[i];
                        packed[i] = new Color32(displacement.r, displacement.g, roughness.b, roughness.a);
                    }
                    var pack = new Texture2D(TerrainPaintData.TextureSize, TerrainPaintData.TextureSize, TextureFormat.RGBA32, false)
                        { filterMode = _originalPackedMap.filterMode, wrapMode = _originalPackedMap.wrapMode };
                    _objects.Add(pack);
                    pack.SetPixels32(packed);
                    pack.Apply(false, true);
                    TerrainShaderScript.SetPackedDisplacementMap(material, pack);
                    _transitions.Add((pair.First, pair.Second, quarter), material);

                    Texture2D BlendDetail(int property, bool linear)
                    {
                        var size = TransitionDetailSize;
                        var a = ReadPixels(first.GetTexture(property), size, linear);
                        var b = ReadPixels(second.GetTexture(property), size, linear);
                        var mixed = new Color32[a.Length];
                        for (var i = 0; i < mixed.Length; i++)
                            mixed[i] = Color32.Lerp(a[i], b[i], weight);
                        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, linear)
                            { filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Repeat };
                        _objects.Add(texture);
                        texture.SetPixels32(mixed);
                        FinishDetailMap(texture);
                        return texture;
                    }
                }
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[World Creator Runtime Library] Could not blend {first.name} and {second.name}. {error.Message}");
            }
        }

        Color32[] ReadPixels(Texture source, int size, bool linear)
        {
            if (source == null) throw new InvalidOperationException("The terrain material is missing a texture.");
            if (pixels.TryGetValue(source, out var cached)) return cached;
            var copy = CopyMap(source, size, size, false, linear);
            try { return pixels[source] = copy.GetPixels32(); }
            finally
            {
                _objects.Remove(copy);
                Object.Destroy(copy);
            }
        }
    }

    private void FeatherMacroMap(Color32[] pixels, Color32[] swatches, int width, int height)
    {
        var colours = new Color[swatches.Length + 1];
        for (var i = 0; i < swatches.Length; i++)
            colours[i + 1] = new Color(swatches[i].r / 255f, swatches[i].g / 255f, swatches[i].b / 255f, 1f);
        for (var z = 0; z < height; z++)
        {
            var tileZ = (z + .5f) * _paint.TilesAcross / height - .5f;
            var bottom = Mathf.FloorToInt(tileZ);
            for (var x = 0; x < width; x++)
            {
                var tileX = (x + .5f) * _paint.TilesAcross / width - .5f;
                var left = Mathf.FloorToInt(tileX);
                var a = Color.Lerp(colours[_paint.TileAt(left, bottom)], colours[_paint.TileAt(left + 1, bottom)], tileX - left);
                var b = Color.Lerp(colours[_paint.TileAt(left, bottom + 1)], colours[_paint.TileAt(left + 1, bottom + 1)], tileX - left);
                var tint = Color.Lerp(a, b, tileZ - bottom) * .9f;
                if (tint.a <= 0f) continue;
                var i = z * width + x;
                var original = pixels[i];
                var blended = (Color)original * (1f - tint.a) + tint;
                blended.a = original.a / 255f;
                pixels[i] = blended;
            }
        }
    }
}
