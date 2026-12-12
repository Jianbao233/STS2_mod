using System;

namespace SpireInstrument.Core;

/// <summary>All remote audio paths use the same listener policy.</summary>
public static class AudiencePolicy
{
    public static float Gain(int volumePercent, bool muteAll, bool mutePeer, bool muteCombat, bool inCombat)
        => muteAll || mutePeer || (muteCombat && inCombat) ? 0f : Math.Clamp(volumePercent, 0, 100) / 100f;
}
