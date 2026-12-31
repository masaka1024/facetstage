using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <param name="Strength">9.8 as on MMD's panel; the physics works with ten times that.</param>
/// <param name="Direction">As entered; can be zero.</param>
/// <param name="Noise">Null when it is off.</param>
public readonly record struct GravityValues(float Strength, Vector3 Direction, int? Noise);

/// <summary>A stretch of time in which the noise was chosen once and stays, see <see cref="ProjectGravity.NoiseAt"/>.</summary>
/// <param name="Step">The step with which it began, counted over the time in which noise is used.</param>
/// <param name="Frame">When that was.</param>
public readonly record struct NoiseStretch(long Step, float Frame);

public sealed class ProjectGravity(IReadOnlyList<PmmGravityKey> keys)
{
    /// <summary>Steps of physics in a frame.</summary>
    public const int StepsPerFrame = 2;

    /// <summary>Where noise is used: from which frame on, to which one, and how many steps with noise there were before. One after the other.</summary>
    private readonly (int From, double To, long Steps)[] _noisy = Noisy(keys);

    private readonly KeyTrack<PmmGravityKey> _track = new(keys, k => k.Frame, new PmmGravityKey(0, false, 10, 9.8f, -Vector3.UnitY, false));

    /// <summary>The frame of the last key.</summary>
    public int LastFrame => _track.LastFrame;

    public GravityValues At(float frame)
    {
        var from = _track.Before(frame, out var to, out var t);
        t = MmdAssumptions.GravityRate(t);
        return new GravityValues(
            Interpolation.Mix(from.Strength, to.Strength, t), Interpolation.Mix(from.Direction, to.Direction, t), from.UsesNoise ? Noise(from.Noise, to.Noise, t) : null);
    }

    /// <summary>
    /// The noise that was chosen last. Only time with noise counts for the next choice; where it is used again after a pause nothing is chosen until then, and gravity is as without. As recorded with the keys of
    /// <c>noise</c>, where a pause of 120 frames puts the choice off for as long.
    /// </summary>
    /// <param name="each">How many steps lie between two choices.</param>
    /// <returns>Null where gravity has no noise.</returns>
    public NoiseStretch? NoiseAt(int frame, int each)
    {
        var (low, high) = (0, _noisy.Length);    // the first after the frame
        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = _noisy[middle].From <= frame ? (middle + 1, high) : (low, middle);
        }

        if (low == 0)
        {
            return null;
        }

        var (from, to, before) = _noisy[low - 1];
        if (frame >= to)
        {
            return null;
        }

        var step = before + (StepsPerFrame * ((long)frame - from));
        var first = step - (step % each);
        return first < before ? null : new NoiseStretch(first, from + ((first - before) / (float)StepsPerFrame));
    }

    private static int Noise(int from, int to, float rate) => rate == 0 ? from : (int)Math.Round(from + (((double)to - from) * rate));

    private static (int From, double To, long Steps)[] Noisy(IReadOnlyList<PmmGravityKey> keys)
    {
        if (!keys.Any(k => k.UsesNoise))
        {
            return [];
        }

        var found = new List<(int From, double To, long Steps)>();
        var (steps, isUsed, since) = (0L, false, 0);
        foreach (var key in keys.OrderBy(k => k.Frame))
        {
            if (key.UsesNoise == isUsed)
            {
                continue;
            }

            // The first one counts from the beginning on.
            var frame = !isUsed && found.Count == 0 && key.Equals(keys.MinBy(k => k.Frame)) ? 0 : Math.Max(key.Frame, 0);
            if (isUsed && frame > since)
            {
                found.Add((since, frame, steps));
                steps += StepsPerFrame * ((long)frame - since);
            }

            (isUsed, since) = (key.UsesNoise, frame);
        }

        if (isUsed)
        {
            found.Add((since, double.PositiveInfinity, steps));
        }

        return [.. found];
    }

    /// <summary>What the panel shows now.</summary>
    public static GravityValues Of(PmmGravityNow now) => new(now.Strength, now.Direction, now.UsesNoise ? now.Noise : null);
}

/// <param name="Distance">As stored, see <see cref="PmmSelfShadowKey.Distance"/>.</param>
public readonly record struct SelfShadowValues(ShadowMode Mode, float Distance);

public sealed class ProjectSelfShadow(IReadOnlyList<PmmSelfShadowKey> keys)
{
    private readonly KeyTrack<PmmSelfShadowKey> _track = new(keys, k => k.Frame, new PmmSelfShadowKey(0, 1, 0.01125f, false));

    /// <summary>The frame of the last key.</summary>
    public int LastFrame => _track.LastFrame;

    public SelfShadowValues At(float frame)
    {
        var from = _track.Before(frame, out var to, out var t);
        return new SelfShadowValues(ModeOf(from.Mode), Interpolation.Mix(from.Distance, to.Distance, MmdAssumptions.ShadowRate(t)));
    }

    /// <summary>What the panel shows now.</summary>
    /// <param name="motion">What the keys say at this frame.</param>
    public static SelfShadowValues Of(PmmSettings settings, SelfShadowValues motion) =>
        new(settings.SelfShadowMode is { } mode ? ModeOf(mode) : motion.Mode, settings.SelfShadowDistance);

    private static ShadowMode ModeOf(int mode) => mode switch { 0 => ShadowMode.Off, 2 => ShadowMode.Mode2, _ => ShadowMode.Mode1 };
}
