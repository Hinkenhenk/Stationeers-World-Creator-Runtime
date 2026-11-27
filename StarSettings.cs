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
    internal string TexturePath { get; }
    internal float Diameter { get; }
    internal float Glow { get; }
    internal Color LightColour { get; }

    private StarSettings(string texturePath, float diameter, float glow, Color lightColour)
    {
        TexturePath = texturePath;
        Diameter = diameter;
        Glow = glow;
        LightColour = lightColour;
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

        var rgb = ((string?)root.Attribute("LightRgb"))?.Split(',');
        if (rgb?.Length != 3) throw new InvalidDataException("Custom star light colour must contain three RGB channels.");
        var colour = new Color(ReadNumber(rgb[0], 0, 1), ReadNumber(rgb[1], 0, 1), ReadNumber(rgb[2], 0, 1));
        var diameter = ReadNumber((string?)root.Attribute("Diameter"), .1f, 30);
        var glow = ReadNumber((string?)root.Attribute("Glow"), 0, 8);
        return new StarSettings(Path.Combine(directory, TextureName), diameter, glow, colour);
    }

    /// <summary>Bounds compressed size and pixel dimensions before handing the PNG to Unity.</summary>
    internal byte[] ReadTexture()
    {
        using var file = File.OpenRead(TexturePath);
        if (file.Length < 33 || file.Length > MaximumTextureBytes)
            throw new InvalidDataException("Custom star PNG is missing or exceeds 32 MiB.");
        using var reader = new BinaryReader(file);
        var data = reader.ReadBytes((int)file.Length);
        if (data.Length < 33 || data[0] != 137 || data[1] != 80 || data[2] != 78 || data[3] != 71 ||
            data[4] != 13 || data[5] != 10 || data[6] != 26 || data[7] != 10 ||
            ReadBigEndian(data, 8) != 13 || ReadBigEndian(data, 12) != 0x49484452)
            throw new InvalidDataException("Custom star texture is not a PNG.");

        var width = ReadBigEndian(data, 16);
        var height = ReadBigEndian(data, 20);
        if (width <= 0 || width > 4096 || height <= 0 || height > 4096)
            throw new InvalidDataException("Custom star PNG dimensions must be at most 4096 × 4096.");
        return data;
    }

    private static int ReadBigEndian(byte[] bytes, int i) => bytes[i] << 24 | bytes[i + 1] << 16 | bytes[i + 2] << 8 | bytes[i + 3];

    private static float ReadNumber(string? text, float minimum, float maximum)
    {
        if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            float.IsNaN(value) || value < minimum || value > maximum)
            throw new InvalidDataException($"Custom star value '{text}' must be between {minimum} and {maximum}.");
        return value;
    }
}
