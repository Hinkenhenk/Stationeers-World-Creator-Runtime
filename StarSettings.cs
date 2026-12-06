using System;
using System.Globalization;
using System.IO;
using System.Xml;
using System.Xml.Linq;
using UnityEngine;

namespace WorldCreator.Runtime;

internal sealed class StarSettings
{
    private const string ConfigName = "worldcreator-star.config";
    private const string TextureName = "worldcreator-star.png";
    private const int MaximumTextureBytes = 32 * 1024 * 1024;
    private const int MaximumTextureDimension = 4096;
    internal string TexturePath { get; }
    internal float Diameter { get; }
    internal float Glow { get; }
    internal float FlareOpacity { get; }
    internal Color LightColour { get; }
    internal Color? SurfaceColour { get; }
    internal float?[]? BlackHoleValues { get; }

    private StarSettings(string texturePath, float diameter, float glow, Color lightColour, Color? surfaceColour,
        float?[]? blackHoleValues = null, float flareOpacity = 1f)
    {
        TexturePath = texturePath;
        Diameter = diameter;
        Glow = glow;
        FlareOpacity = flareOpacity;
        LightColour = lightColour;
        SurfaceColour = surfaceColour;
        BlackHoleValues = blackHoleValues;
    }

    /// <summary>Reads a versioned descriptor beside the actual world XML and matches both world and primary IDs.</summary>
    internal static StarSettings? Read(string worldXml, string worldId, string? primaryId)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(worldXml))!;
        var config = Path.Combine(directory, ConfigName);
        if (!File.Exists(config)) return null;

        using var reader = XmlReader.Create(config, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4096 });
        var root = XElement.Load(reader);
        if (root.Name != "CustomStar") throw new InvalidDataException("Invalid custom star descriptor.");
        if ((string?)root.Attribute("WorldId") != worldId || (string?)root.Attribute("PrimaryId") != primaryId) return null;
        if ((string?)root.Attribute("Version") != "1") throw new InvalidDataException("Unsupported custom star version.");

        var texture = Path.Combine(directory, TextureName);
        var template = (string?)root.Attribute("Template");
        if (template == "Janus")
        {
            var values = new float?[BlackHoleVisual.Controls.Length];
            for (var i = 0; i < values.Length; i++)
            {
                var control = BlackHoleVisual.Controls[i];
                var value = (string?)root.Attribute(control.Property);
                if (value != null) values[i] = ReadNumber(value, control.Min, control.Max);
            }
            var surfaceRgb = (string?)root.Attribute("SurfaceRgb");
            Color? tint = surfaceRgb == null ? null : ReadColour(surfaceRgb);
            return new StarSettings((bool?)root.Attribute("HasTexture") == true ? texture : "", 0, 0, Color.white, tint, values);
        }
        if (template != null) throw new InvalidDataException("Unsupported stellar template.");
        var colour = ReadColour((string?)root.Attribute("LightRgb"));
        var surface = ReadColour((string?)root.Attribute("SurfaceRgb") ?? "1,1,1");
        var diameter = ReadNumber((string?)root.Attribute("Diameter"), .1f, 180f);
        var glow = ReadNumber((string?)root.Attribute("Glow"), 0, 8);
        var flareOpacity = ReadNumber((string?)root.Attribute("FlareOpacity") ?? "1", 0, 1);
        return new StarSettings((bool?)root.Attribute("HasTexture") == false ? "" : texture, diameter, glow, colour, surface,
            flareOpacity: flareOpacity);
    }

    /// <summary>Parses bounded RGB channels for material emission or world light.</summary>
    internal static Color ReadColour(string? text)
    {
        var rgb = text?.Split(',');
        if (rgb?.Length != 3) throw new InvalidDataException("Custom appearance colours must contain three RGB channels.");
        return new Color(ReadNumber(rgb[0], 0, 1), ReadNumber(rgb[1], 0, 1), ReadNumber(rgb[2], 0, 1));
    }

    /// <summary>Bounds compressed size and pixel dimensions before handing the PNG to Unity.</summary>
    internal byte[] ReadTexture() => ReadTexture(TexturePath);

    internal static byte[] ReadTexture(string path, bool panorama = false)
    {
        using var file = File.OpenRead(path);
        var length = file.Length;
        if (length > MaximumTextureBytes)
            throw new InvalidDataException("Custom star PNG must be at most 32 MiB.");
        if (length < 33)
            throw new InvalidDataException("Custom star PNG header is incomplete.");

        using var reader = new BinaryReader(file);
        var data = reader.ReadBytes((int)length);
        if (data.Length != length || file.ReadByte() != -1)
            throw new InvalidDataException("Custom star PNG changed size while being read.");
        if (data[0] != 137 || data[1] != 80 || data[2] != 78 || data[3] != 71 ||
            data[4] != 13 || data[5] != 10 || data[6] != 26 || data[7] != 10 ||
            ReadBigEndian(data, 8) != 13 || ReadBigEndian(data, 12) != 0x49484452)
            throw new InvalidDataException("Custom star texture is not a PNG.");

        var width = ReadBigEndian(data, 16);
        var height = ReadBigEndian(data, 20);
        if (width <= 0 || width > MaximumTextureDimension || height <= 0 || height > MaximumTextureDimension)
            throw new InvalidDataException("Custom star PNG dimensions must be at most 4096 × 4096 pixels.");
        if (panorama && width != height * 2)
            throw new InvalidDataException("The skybox image must be a 2:1 panoramic PNG.");
        return data;
    }

    private static int ReadBigEndian(byte[] bytes, int i) => bytes[i] << 24 | bytes[i + 1] << 16 | bytes[i + 2] << 8 | bytes[i + 3];

    internal static float ReadNumber(string? text, float minimum, float maximum)
    {
        if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            float.IsNaN(value) || value < minimum || value > maximum)
            throw new InvalidDataException($"Custom star value '{text}' must be between {minimum} and {maximum}.");
        return value;
    }
}
