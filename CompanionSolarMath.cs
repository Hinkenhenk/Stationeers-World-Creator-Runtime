using System;

namespace WorldCreator.Runtime;

internal static class CompanionSolarMath
{
    internal static float IrradianceAtDistance(float irradiance, float referenceKm, double distanceAu)
    {
        if (!(irradiance > 0) || !(distanceAu > 0) || double.IsInfinity(distanceAu)) return 0;
        var ratio = referenceKm / (149597870.7 * distanceAu);
        return (float)Math.Min(100000, irradiance * ratio * ratio);
    }

    internal static (float Watts, float Capacity) PanelOutput(float irradiance, float area, float weatherRatio, float efficiency,
        float ratedPower, bool storm)
    {
        var input = irradiance * area * weatherRatio;
        if (!(input > 0) || !(ratedPower > 0)) return (0, 0);
        // Apply the game's existing panel efficiency curve to the companion's incoming light.
        var limit = storm ? 1.6f : 1.4f;
        var loss = (float)Math.Log(Math.Max(limit, input / ratedPower), limit);
        return (input * efficiency / loss, input / loss);
    }

    internal static float PanelRatio(float primaryWatts, float companionWatts, float capacity) =>
        capacity > 0 ? Math.Clamp((primaryWatts + companionWatts) / capacity, 0, 1) : 0;

    internal static double TemperatureWithSunlight(double temperatureKelvin, float absorbedWattsPerSquareMetre)
    {
        if (!(temperatureKelvin >= 0) || double.IsInfinity(temperatureKelvin) || !(absorbedWattsPerSquareMetre > 0))
            return temperatureKelvin;
        const double stefanBoltzmann = 5.670374419e-8;
        return Math.Sqrt(Math.Sqrt(Math.Pow(temperatureKelvin, 4) + absorbedWattsPerSquareMetre / stefanBoltzmann));
    }
}
