using System.Numerics;

namespace FacetStage.Motions;

/// <summary>The two control points of an interpolation curve, from 0 to 127. The curve belongs to the key at its end.</summary>
public readonly record struct Curve(byte X1, byte Y1, byte X2, byte Y2)
{
    public static readonly Curve Straight = new(20, 20, 107, 107);

    /// <summary>The part of the way at a part of the time, both from 0 to 1.</summary>
    public double At(double time)
    {
        if (X1 == Y1 && X2 == Y2)
        {
            return time;
        }

        var (low, high) = (0.0, 1.0);
        for (var i = 0; i < 60; i++)
        {
            var middle = (low + high) / 2;
            (low, high) = Bezier(X1, X2, middle) < time ? (middle, high) : (low, middle);
        }

        return Bezier(Y1, Y2, low);
    }

    private static double Bezier(byte a, byte b, double t) =>
        (3 * (1 - t) * (1 - t) * t * a / 127) + (3 * (1 - t) * t * t * b / 127) + (t * t * t);
}

public abstract record Key(int Frame);

/// <summary>Each of the four parts of a bone's motion has a curve of its own.</summary>
public sealed record BoneKey(int Frame, Vector3 Move, Quaternion Turn) : Key(Frame)
{
    public Curve X { get; init; } = Curve.Straight;
    public Curve Y { get; init; } = Curve.Straight;
    public Curve Z { get; init; } = Curve.Straight;
    public Curve R { get; init; } = Curve.Straight;
    public bool Selected { get; init; }

    /// <summary>From this key on the bone follows its keys instead of physics, in the on/off mode.</summary>
    public bool PhysicsOff { get; init; }
}

public sealed record MorphKey(int Frame, float Value) : Key(Frame);

/// <summary>What a bone or a whole model hangs on. Model is the number of the model in the project, or -1 for nothing.</summary>
public readonly record struct Parent(int Model, int Bone)
{
    public static readonly Parent None = new(-1, 0);
}

/// <param name="Ik">For each IK bone of the model whether it works.</param>
/// <param name="Parents">For each entry of <see cref="ModelInfo.ParentableBones"/>.</param>
public sealed record DisplayKey(int Frame, bool Visible, bool[] Ik, Parent[] Parents) : Key(Frame);

/// <param name="Distance">Negative in front of the model, as MMD saves it.</param>
/// <param name="Angle">Radians, as MMD saves it.</param>
public sealed record CameraKey(int Frame, float Distance, Vector3 Position, Vector3 Angle) : Key(Frame)
{
    public Parent Follow { get; init; } = Parent.None;
    public Curve X { get; init; } = Curve.Straight;
    public Curve Y { get; init; } = Curve.Straight;
    public Curve Z { get; init; } = Curve.Straight;
    public Curve R { get; init; } = Curve.Straight;
    public Curve L { get; init; } = Curve.Straight;
    public Curve V { get; init; } = Curve.Straight;
    public bool Perspective { get; init; } = true;
    public int ViewAngle { get; init; } = 30;
    public bool Selected { get; init; }
}

public sealed record LightKey(int Frame, Vector3 Color, Vector3 Direction) : Key(Frame)
{
    public bool Selected { get; init; }
}

/// <param name="Transparency">Percent; 0 is opaque.</param>
public sealed record AccessoryKey(int Frame, Vector3 Position, Vector3 Turn, float Size) : Key(Frame)
{
    public bool Visible { get; init; } = true;
    public int Transparency { get; init; }

    /// <summary>影 of the panel: off in a project that MMD made anew, on in the samples.</summary>
    public bool Shadow { get; init; }
    public Parent Parent { get; init; } = Parent.None;
}

/// <param name="Mode">0 is off.</param>
/// <param name="Distance">As stored: 0.1 minus a hundred thousandth of the number on MMD's panel.</param>
public sealed record SelfShadowKey(int Frame, byte Mode, float Distance) : Key(Frame);

public sealed record GravityKey(int Frame, float Strength, Vector3 Direction) : Key(Frame);
