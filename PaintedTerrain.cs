using System;
using System.Collections.Generic;
using System.IO;
using TerrainSystem.Lods;
using UnityEngine;

namespace WorldCreator.Runtime;

internal sealed partial class PaintedTerrain : IDisposable
{
    private const int MaxMacroSize = 2048;
    private static readonly int PackedMapId = Shader.PropertyToID("_DisplacementMapPacked");
    private static readonly int MacroMapId = Shader.PropertyToID("_MacroTex");
    private static readonly int FadeStartId = Shader.PropertyToID("_DetailFadeStart");
    private static readonly int FadeEndId = Shader.PropertyToID("_DetailFadeEnd");
    private readonly TerrainPaintData _paint;
    private readonly Material _stock;
    private readonly Texture _originalPackedMap;
    private readonly Texture? _originalMacroMap;
    private readonly float _stockFadeStart;
    private readonly float _stockFadeEnd;
    private readonly Material?[] _materials = new Material?[TerrainPaintData.PaletteSize];
    private readonly List<UnityEngine.Object> _objects = new();
    private Texture2D? _sharedPackedMap;
    private Texture2D? _paintedMacroMap;

    internal PaintedTerrain(TerrainPaintData paint, Material stock)
    {
        _paint = paint;
        _stock = stock;
        _originalPackedMap = stock.GetTexture(PackedMapId);
        _originalMacroMap = stock.GetTexture(MacroMapId);
        _stockFadeStart = stock.GetFloat(FadeStartId);
        _stockFadeEnd = stock.GetFloat(FadeEndId);
        if (_originalPackedMap == null)
            throw new InvalidDataException("This terrain material has no stock displacement map.");

        try
        {
            // Both sides of a tile boundary must sample the same displacement at the same resolution.
            int size = TerrainPaintData.TextureSize;
            _sharedPackedMap = CopyMap(_originalPackedMap, size, size, false);
            var packedPixels = _sharedPackedMap.GetPixels32();
            var packedWorking = (Color32[])packedPixels.Clone();
            var roughnessSources = new Color32[paint.Recipes.Length + 1][];
            roughnessSources[0] = packedPixels;
            _sharedPackedMap.Apply(false, true);
            var swatches = new Color32[paint.Recipes.Length];
            for (var i = 0; i < paint.Recipes.Length; i++)
            {
                var recipe = paint.Recipes[i];
                if (recipe == null) continue;
                var color = DecodeMap(recipe.Maps[0], true, false);
                swatches[i] = AverageColour(color);
                FinishDetailMap(color);
                var normal = DecodeMap(recipe.Maps[1], true, true);
                var normalPixels = normal.GetPixels32();
                for (var j = 0; j < normalPixels.Length; j++)
                    (normalPixels[j].r, normalPixels[j].g) = (normalPixels[j].g, normalPixels[j].r);
                normal.SetPixels32(normalPixels);
                FinishDetailMap(normal);
                var roughness = PackRoughness(packedWorking, recipe.Maps[2], size);
                if (paint.FeatherEdges)
                    roughnessSources[i + 1] = (Color32[])packedWorking.Clone();
                var material = new Material(stock) { name = recipe.Name };
                _objects.Add(material);
                TerrainShaderScript.SetDetailAlbedoOne(material, color);
                TerrainShaderScript.SetDetailTexTwo(material, color);
                TerrainShaderScript.SetNormalMapOne(material, normal);
                TerrainShaderScript.SetNormalMapTwo(material, normal);
                TerrainShaderScript.SetPackedDisplacementMap(material, roughness);
                TerrainShaderScript.SetEmissionIntensityOne(material, 0);
                TerrainShaderScript.SetEmissionIntensityTwo(material, 0);
                _materials[i] = material;
                paint.Recipes[i] = null;
            }
            if (_originalMacroMap != null)
                _paintedMacroMap = BuildMacroMap(_originalMacroMap, swatches);

            TerrainShaderScript.SetPackedDisplacementMap(stock, _sharedPackedMap);
            if (paint.FeatherEdges)
                BuildTransitionMaterials(roughnessSources);
            if (_paintedMacroMap != null)
            {
                TerrainShaderScript.SetMacroTexture(stock, _paintedMacroMap);
                foreach (var material in _materials)
                    if (material != null) TerrainShaderScript.SetMacroTexture(material, _paintedMacroMap);
                foreach (var material in _transitions.Values)
                    TerrainShaderScript.SetMacroTexture(material, _paintedMacroMap);
                UpdateDetailFade();
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal Material? MaterialAt(Vector3 position)
    {
        var x = Mathf.FloorToInt(position.x);
        var z = Mathf.FloorToInt(position.z);
        if (_transitions.Count > 0 && _transitions.TryGetValue(_paint.EdgeBlendAt(x, z), out var transition))
            return transition;
        var tile = _paint.AtWorld(x, z);
        return tile == 0 ? null : _materials[tile - 1];
    }

    internal void SetTessellation(float tessellation)
    {
        foreach (var material in _materials)
            if (material != null) TerrainShaderScript.SetTessEdge(material, tessellation);
        foreach (var material in _transitions.Values)
            TerrainShaderScript.SetTessEdge(material, tessellation);
    }

    internal void UpdateDetailFade()
    {
        var levels = LodManager.PlayerLodInfo.Levels;
        if (_paintedMacroMap == null || levels == null || levels.Count == 0) return;
        var near = levels[0];
        var fade = TerrainPaintData.DetailFade(_stockFadeStart, _stockFadeEnd, near.Size, near.Radius);
        SetDetailFade(_stock, fade.Start, fade.End);
        foreach (var material in _materials)
            if (material != null) SetDetailFade(material, fade.Start, fade.End);
        foreach (var material in _transitions.Values)
            SetDetailFade(material, fade.Start, fade.End);
    }

    private static void SetDetailFade(Material material, float start, float end)
    {
        TerrainShaderScript.SetDetailFadeStart(material, start);
        TerrainShaderScript.SetDetailFadeEnd(material, end);
    }

    private Texture2D PackRoughness(Color32[] packedPixels, byte[] png, int size)
    {
        var source = DecodeMap(png, false, true);
        try
        {
            var roughness = source.GetPixels32();
            for (var i = 0; i < packedPixels.Length; i++)
            {
                packedPixels[i].b = roughness[i].r;
                packedPixels[i].a = roughness[i].r;
            }
            var packed = new Texture2D(size, size, TextureFormat.RGBA32, false)
                { filterMode = _originalPackedMap.filterMode, wrapMode = _originalPackedMap.wrapMode };
            _objects.Add(packed);
            packed.SetPixels32(packedPixels);
            packed.Apply(false, true);
            return packed;
        }
        finally
        {
            _objects.Remove(source);
            UnityEngine.Object.Destroy(source);
        }
    }

    private Texture2D BuildMacroMap(Texture stockMacro, Color32[] swatches)
    {
        var width = Math.Min(MaxMacroSize, Math.Max(stockMacro.width, _paint.TilesAcross));
        var height = Math.Min(MaxMacroSize, Math.Max(stockMacro.height, _paint.TilesAcross));
        var macro = CopyMap(stockMacro, width, height, true);
        var pixels = macro.GetPixels32();
        if (_paint.FeatherEdges)
            FeatherMacroMap(pixels, swatches, width, height);
        else foreach (var region in _paint.MacroRegions(width, height))
        {
            var swatch = swatches[region.Slot];
            for (var z = region.Bottom; z < region.Top; z++)
            for (var x = region.Left; x < region.Right; x++)
            {
                var index = z * width + x;
                var color = Color32.Lerp(pixels[index], swatch, .9f);
                color.a = pixels[index].a;
                pixels[index] = color;
            }
        }
        macro.SetPixels32(pixels);
        FinishDetailMap(macro);
        return macro;
    }

    private Texture2D CopyMap(Texture source, int width, int height, bool mipmaps, bool linear = false)
    {
        var copy = new Texture2D(width, height, TextureFormat.RGBA32, mipmaps, linear)
            { filterMode = source.filterMode, wrapMode = source.wrapMode };
        _objects.Add(copy);
        var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32,
            linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
        var active = RenderTexture.active;
        var srgbWrite = GL.sRGBWrite;
        try
        {
            GL.sRGBWrite = !linear && QualitySettings.activeColorSpace == ColorSpace.Linear;
            Graphics.Blit(source, target);
            RenderTexture.active = target;
            copy.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
        }
        finally
        {
            GL.sRGBWrite = srgbWrite;
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(target);
        }
        return copy;
    }

    private static Color32 AverageColour(Texture2D texture)
    {
        var average = new Color();
        for (var y = 0; y < 16; y++)
        for (var x = 0; x < 16; x++)
            average += texture.GetPixelBilinear((x + .5f) / 16, (y + .5f) / 16).linear;
        return (average / 256).gamma;
    }

    private Texture2D DecodeMap(byte[] png, bool mipmaps, bool linear)
    {
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipmaps, linear)
            { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear };
        _objects.Add(texture);
        if (!texture.LoadImage(png)) throw new InvalidDataException("A painted terrain texture could not be decoded.");
        return texture;
    }

    private static void FinishDetailMap(Texture2D texture)
    {
        texture.Apply(true);
        if (SystemInfo.SupportsTextureFormat(TextureFormat.DXT5) && texture.width % 4 == 0 && texture.height % 4 == 0)
            texture.Compress(false);
        texture.Apply(false, true);
    }

    public void Dispose()
    {
        if (_stock != null)
        {
            if (_sharedPackedMap != null && _stock.GetTexture(PackedMapId) == _sharedPackedMap)
                TerrainShaderScript.SetPackedDisplacementMap(_stock, _originalPackedMap);
            if (_paintedMacroMap != null && _stock.GetTexture(MacroMapId) == _paintedMacroMap)
            {
                TerrainShaderScript.SetMacroTexture(_stock, _originalMacroMap);
                SetDetailFade(_stock, _stockFadeStart, _stockFadeEnd);
            }
        }
        foreach (var item in _objects) UnityEngine.Object.Destroy(item);
        _objects.Clear();
    }
}
