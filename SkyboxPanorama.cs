using System;

namespace WorldCreator.Runtime;

internal static class SkyboxPanorama
{
    internal static (double U, double V) TextureCoordinates(int face, double horizontal, double vertical)
    {
        var (x, y, z) = face switch
        {
            0 => (horizontal, vertical, 1d),  // +Z
            1 => (-horizontal, vertical, -1d), // -Z
            2 => (1d, vertical, -horizontal), // +X
            3 => (-1d, vertical, horizontal), // -X
            4 => (horizontal, 1d, -vertical), // +Y
            _ => (horizontal, -1d, vertical)  // -Y
        };
        return (0.5 + Math.Atan2(x, z) / (2 * Math.PI), 0.5 + Math.Atan2(y, Math.Sqrt(x * x + z * z)) / Math.PI);
    }
}
