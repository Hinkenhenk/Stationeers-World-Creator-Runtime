using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace WorldCreator.Runtime;

internal sealed class TerrainPaintData
{
    internal const int TileSize = 8;
    internal const int TextureSize = 512;
    internal const int PaletteSize = 16;
    internal const string ConfigFile = "worldcreator-terrain-materials.config";
    private const string DataFolder = "worldcreator-terrain-materials";
    internal static readonly string[] MapNames = { "Color.png", "Normal.png", "Roughness.png" };

    internal sealed class Recipe
    {
        internal readonly string Name;
        internal readonly byte[][] Maps;

        internal Recipe(string name, byte[][] maps)
        {
            Name = name;
            Maps = maps;
        }
    }

    internal readonly int Size;
    private readonly int _width;
    private readonly byte[] _tiles;
    internal readonly Recipe?[] Recipes = new Recipe?[PaletteSize];
    internal bool FeatherEdges;

    private TerrainPaintData(int size)
    {
        if (size < 16 || size > 16384 || (size & (size - 1)) != 0)
            throw new InvalidDataException("Terrain painting requires a power-of-two world size between 16 and 16,384 m.");
        Size = size;
        _width = size / TileSize;
        _tiles = new byte[_width * _width];
    }

    internal byte AtWorld(int worldX, int worldZ)
    {
        var x = worldX + Size / 2;
        var z = worldZ + Size / 2;
        if ((uint)x >= Size || (uint)z >= Size) return 0;
        return _tiles[z / TileSize * _width + x / TileSize];
    }

    internal int TilesAcross => _width;

    internal byte TileAt(int x, int z) => (uint)x < _width && (uint)z < _width ? _tiles[z * _width + x] : (byte)0;

    internal (byte First, byte Second, int Quarter) EdgeBlendAt(int worldX, int worldZ)
    {
        var x = worldX + Size / 2;
        var z = worldZ + Size / 2;
        if (!FeatherEdges || (uint)x >= Size || (uint)z >= Size) return default;
        x /= TileSize;
        z /= TileSize;
        byte center = TileAt(x, z);
        for (var distance = 1; distance <= 2; distance++)
        {
            byte other = TileAt(x - distance, z);
            if (other == center) other = TileAt(x + distance, z);
            if (other == center) other = TileAt(x, z - distance);
            if (other == center) other = TileAt(x, z + distance);
            if (other == center) continue;
            return center < other ? (center, other, 3 - distance) : (other, center, 1 + distance);
        }
        return default;
    }

    internal IEnumerable<(byte First, byte Second)> CommonEdgePairs(int count)
    {
        var borders = new int[PaletteSize + 1, PaletteSize + 1];
        for (var z = 0; z < _width; z++)
        for (var x = 0; x < _width; x++)
        {
            var current = TileAt(x, z);
            Count(current, TileAt(x + 1, z));
            Count(current, TileAt(x, z + 1));
            if (x == 0) Count(current, 0);
            if (z == 0) Count(current, 0);
        }
        var pairs = new List<(byte First, byte Second, int Length)>();
        for (byte first = 0; first < PaletteSize; first++)
        for (var second = (byte)(first + 1); second <= PaletteSize; second++)
            if (borders[first, second] > 0) pairs.Add((first, second, borders[first, second]));
        return pairs.OrderByDescending(pair => pair.Length).Take(count).Select(pair => (pair.First, pair.Second));

        void Count(byte first, byte second)
        {
            if (first < second) borders[first, second]++;
            else if (second < first) borders[second, first]++;
        }
    }

    internal static (float Start, float End) DetailFade(float stockStart, float stockEnd, int chunkSize, int radius)
    {
        // Leave two chunks for grid alignment and for movement between LOD updates.
        var end = Math.Min(stockEnd, Math.Max(chunkSize, (radius - 2) * chunkSize));
        if (end >= stockEnd) return (stockStart, stockEnd);
        return (Math.Min(stockStart, end * .6f), end);
    }

    internal IEnumerable<(int Slot, int Left, int Right, int Bottom, int Top)> MacroRegions(int width, int height)
    {
        for (var z = 0; z < _width; z++)
        for (var x = 0; x < _width; x++)
        {
            var slot = _tiles[z * _width + x];
            if (slot != 0)
                yield return (slot - 1, x * width / _width, (x + 1) * width / _width,
                    z * height / _width, (z + 1) * height / _width);
        }
    }

    internal static TerrainPaintData? Read(string sourceXml, string worldId)
    {
        var gameData = Path.GetDirectoryName(sourceXml)!;
        var configPath = Path.Combine(gameData, ConfigFile);
        if (!File.Exists(configPath)) return null;
        using var settings = XmlReader.Create(configPath, new XmlReaderSettings { MaxCharactersInDocument = 16384, DtdProcessing = DtdProcessing.Prohibit });
        var root = XElement.Load(settings);
        if (root.Name != "TerrainPaint" || (int?)root.Attribute("Version") != 1)
            throw new InvalidDataException("Unsupported terrain paint format.");
        if ((string?)root.Attribute("WorldId") != worldId) return null;
        var data = new TerrainPaintData((int?)root.Attribute("Size") ?? 0)
            { FeatherEdges = (bool?)root.Attribute("FeatherEdges") ?? true };
        var folder = Path.Combine(gameData, DataFolder);
        using (var input = File.OpenRead(Path.Combine(folder, "tiles.bin")))
        {
            if (input.Length != data._tiles.Length)
                throw new InvalidDataException("Terrain paint grid does not match the map size.");
            using var reader = new BinaryReader(input);
            var offset = 0;
            while (offset < data._tiles.Length)
            {
                var count = reader.Read(data._tiles, offset, data._tiles.Length - offset);
                if (count == 0) throw new EndOfStreamException("Terrain paint grid changed while reading it.");
                offset += count;
            }
        }
        foreach (var element in root.Elements("Recipe"))
        {
            var slot = (int?)element.Attribute("Slot") ?? 0;
            if (slot < 1 || slot > PaletteSize || data.Recipes[slot - 1] != null)
                throw new InvalidDataException("Invalid or repeated terrain paint slot.");
            var material = Path.Combine(folder, slot.ToString(System.Globalization.CultureInfo.InvariantCulture));
            data.Recipes[slot - 1] = new Recipe((string?)element.Attribute("Name") ?? "Material",
                MapNames.Select(name => ReadBakedMap(Path.Combine(material, name))).ToArray());
        }
        foreach (var tile in data._tiles)
            if (tile > PaletteSize || (tile > 0 && data.Recipes[tile - 1] == null))
                throw new InvalidDataException("Terrain paint grid refers to a missing material.");
        return data;
    }

    private static byte[] ReadBakedMap(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length < 33 || input.Length > TextureSize * TextureSize * 5)
            throw new InvalidDataException("Invalid baked terrain texture size.");
        using var reader = new BinaryReader(input);
        var bytes = reader.ReadBytes((int)input.Length);
        var signature = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82 };
        if (bytes.Length < 33 || !bytes.Take(signature.Length).SequenceEqual(signature) ||
            Dimension(16) != TextureSize || Dimension(20) != TextureSize)
            throw new InvalidDataException($"Baked terrain textures must be {TextureSize} × {TextureSize} PNGs.");
        return bytes;

        uint Dimension(int offset) =>
            ((uint)bytes[offset] << 24) | ((uint)bytes[offset + 1] << 16) | ((uint)bytes[offset + 2] << 8) | bytes[offset + 3];
    }
}
