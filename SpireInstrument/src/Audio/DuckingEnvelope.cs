using System;

namespace SpireInstrument.Audio;

/// <summary>
/// 演奏时的背景音压低包络。这里的增益是实际输出幅度（不是游戏音量滑块值），
/// 因此 Godot SFX 与 FMOD 都能按同一强度平滑变化。
/// </summary>
public sealed class DuckingEnvelope
{
    public const double AttackSeconds = 0.12;
    public const double ReleaseSeconds = 0.35;
    public const double QuietHoldSeconds = 0.35;

    private double _quietSeconds = QuietHoldSeconds;

    public float Gain { get; private set; } = 1f;

    /// <summary>游戏的 FMOD 音量入口会把滑块值平方，输入需乘增益的平方根。</summary>
    public static float ToSquaredSliderMultiplier(float outputGain)
        => MathF.Sqrt(Math.Clamp(outputGain, 0f, 1f));

    public float Step(double deltaSeconds, bool sounding, bool enabled, int reductionPercent)
    {
        double dt = Math.Clamp(deltaSeconds, 0, 0.25);
        _quietSeconds = sounding ? 0 : Math.Min(QuietHoldSeconds, _quietSeconds + dt);

        float reduced = 1f - Math.Clamp(reductionPercent, 0, 90) / 100f;
        float target = enabled && (sounding || _quietSeconds < QuietHoldSeconds) ? reduced : 1f;
        double duration = target < Gain ? AttackSeconds : ReleaseSeconds;
        float weight = (float)(1 - Math.Exp(-dt / duration));
        Gain += (target - Gain) * weight;
        if (Math.Abs(Gain - target) < 0.001f) Gain = target;
        return Gain;
    }

    public void Reset()
    {
        Gain = 1f;
        _quietSeconds = QuietHoldSeconds;
    }
}
