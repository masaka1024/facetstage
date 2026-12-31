using System.Numerics;
using FacetStage.Formats;

namespace FacetStage.Scene;

/// <param name="Color">0 to 1.</param>
/// <param name="Direction">As entered, not normalised, but never zero.</param>
public readonly record struct LightValues(Vector3 Color, Vector3 Direction)
{
    /// <summary>One small object, for a <see cref="FrameState"/>.</summary>
    public Light ToLight() => new(Vector3.Normalize(Direction), Color, Direction.Length());
}

/// <summary>The motion of the light. Colour and direction change evenly.</summary>
public sealed class ProjectLight(IReadOnlyList<PmmLightKey> keys)
{
    private const float ShortestDirection = 1e-6f;

    /// <summary>The light of a new project.</summary>
    private static readonly PmmLightKey Start = new(0, new Vector3(0.602f), new Vector3(-0.5f, -1, 0.5f), false);

    private readonly KeyTrack<PmmLightKey> _track = new(keys, k => k.Frame, Start);

    /// <summary>The frame of the last key.</summary>
    public int LastFrame => _track.LastFrame;

    public LightValues At(float frame)
    {
        var from = _track.Before(frame, out var to, out var t);
        t = MmdAssumptions.IsLightCut(from.Frame, to.Frame) ? 0 : t;
        var direction = Interpolation.Mix(from.Direction, to.Direction, t);
        return new LightValues(
            Interpolation.Mix(from.Color, to.Color, t),
            IsOne(direction) ? direction : IsOne(from.Direction) ? from.Direction : Start.Direction);
    }

    /// <summary>What the panel shows now.</summary>
    public static LightValues Of(PmmLightNow now) => new(now.Color, IsOne(now.Direction) ? now.Direction : Start.Direction);

    /// <summary>Half way between two opposite directions there is none, nor in a damaged file.</summary>
    private static bool IsOne(Vector3 direction) => direction.Length() is > ShortestDirection and < float.PositiveInfinity;
}
