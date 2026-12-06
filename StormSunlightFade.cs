using System;

namespace WorldCreator.Runtime;

internal readonly struct StormSunlightFade(float from, float to, float startedAt, float seconds)
{
    internal bool IsMoving(float now) => from != to && now < startedAt + seconds;

    internal float Amount(float now)
    {
        var t = Math.Clamp((now - startedAt) / seconds, 0f, 1f);
        var eased = t * t * (3 - 2 * t);
        return from + (to - from) * eased;
    }

    internal static float Ratio(float stormRatio, float amount) => 1f + (stormRatio - 1f) * amount;
    internal static float PanelLimit(float amount) => 1.4f + (1.6f - 1.4f) * amount;
}
