using System.Numerics;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>
/// The arithmetic of bones against the same in double precision. That it rounds as MMD does is what the recordings say; here only that
/// it is right, and what happens at the ends.
/// </summary>
public sealed class MmdMathTests
{
    [Fact]
    public void Trigonometry_IsRightToTheLastBits()
    {
        for (var i = -20000; i <= 20000; i++)
        {
            var angle = i * 0.001f;
            Assert.Equal(Math.Sin(angle), MmdTrigonometry.Sin(angle), 1.2e-7);
            Assert.Equal(Math.Cos(angle), MmdTrigonometry.Cos(angle), 1.2e-7);
            var ratio = i / 20000f;
            Assert.Equal(Math.Acos(ratio), MmdTrigonometry.Acos(ratio), 3e-7);
            Assert.Equal(Math.Asin(ratio), MmdTrigonometry.Asin(ratio), 2e-7);
        }

        Assert.Equal((0f, 1f, 0f, MathF.PI), (MmdTrigonometry.Sin(0), MmdTrigonometry.Cos(0), MmdTrigonometry.Acos(1), MmdTrigonometry.Acos(-1)));
    }

    /// <summary>What the functions say where they have nothing to say: callers rely on it, or must not come there.</summary>
    [Fact]
    public void Trigonometry_AtItsEnds()
    {
        foreach (var beyond in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1e9f, -2e9f, float.MaxValue })
        {
            Assert.Equal((0f, 1f), (MmdTrigonometry.Sin(beyond), MmdTrigonometry.Cos(beyond)));
            Assert.Equal((0f, 1f), MmdTrigonometry.Exact(beyond));
        }

        foreach (var outside in new[] { float.NaN, MathF.BitIncrement(1), -1.5f, 2, float.PositiveInfinity })
        {
            Assert.True(float.IsNaN(MmdTrigonometry.Acos(outside)) && float.IsNaN(MmdTrigonometry.Asin(outside)), $"{outside}");
        }

        Assert.Equal((-MathF.PI / 2, MathF.PI / 2), (MmdTrigonometry.Asin(-1), MmdTrigonometry.Asin(1)));
    }

    /// <summary>Those that round to the nearest number: like the ones of .NET in double precision, but the same on every computer.</summary>
    [Fact]
    public void Trigonometry_Exact_IsTheNearestNumber()
    {
        var random = new Random(1);
        for (var i = 0; i < 300000; i++)
        {
            var (angle, x) = ((random.NextSingle() - 0.5f) * 20, (random.NextSingle() - 0.5f) * 2);
            Assert.Equal(((float)Math.Sin(angle), (float)Math.Cos(angle)), MmdTrigonometry.Exact(angle));
            Assert.Equal((float)Math.Atan2(angle, x), MmdTrigonometry.Angle(angle, x));
            Assert.Equal((float)Math.Atan2(x, angle), MmdTrigonometry.Angle(x, angle));
        }

        foreach (var (y, x) in new[] { (0f, 0f), (0f, 1f), (0f, -1f), (1f, 0f), (-1f, 0f), (-0f, -1f), (-0f, 1f), (0f, -0f), (1e-30f, 1f), (1e-30f, -1f), (1f, 1e-30f), (1e30f, 1e30f), (float.Epsilon, float.Epsilon) })
        {
            Assert.Equal((float)Math.Atan2(y, x), MmdTrigonometry.Angle(y, x));
        }

        Assert.True(float.IsNaN(MmdTrigonometry.Angle(float.NaN, 1)));
    }

    /// <summary>From quaternion to matrix and back, through all four ways to take a matrix apart.</summary>
    [Fact]
    public void Turn_OfAMatrix_IsTheQuaternion()
    {
        foreach (var axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, Vector3.Normalize(new(1, -2, 3)), Vector3.Normalize(new(-3, 1, 1)), Vector3.Normalize(new(1, 5, -2)) })
        {
            for (var degrees = -350; degrees <= 350; degrees += 10)
            {
                var turn = BoneModels.Around(axis, degrees);
                BoneModels.IsTurned(MmdMath.Matrix(turn), axis, degrees, 0.000001f);

                var back = MmdMath.Turn(MmdMath.Matrix(turn));

                Assert.Equal(1, Math.Abs(Quaternion.Dot(turn, back)), 0.000001f);
                Assert.True(back.W > 0 || Math.Max(back.X, Math.Max(back.Y, back.Z)) > 0.49f, $"{back}");
            }
        }
    }

    [Theory]
    [InlineData(0.25f, 20)]
    [InlineData(0, 10)]
    [InlineData(1, 50)]
    public void Between_GoesEvenly(float rate, double expected)
    {
        var (from, to) = (BoneModels.Around(Vector3.UnitY, 10), BoneModels.Around(Vector3.UnitY, 50));
        BoneModels.IsTurned(MmdMath.Matrix(MmdMath.Between(from, to, rate)), Vector3.UnitY, expected, 0.000001f);
        BoneModels.IsTurned(MmdMath.Matrix(MmdMath.Between(from, -to, rate)), Vector3.UnitY, expected, 0.000001f);
        Assert.Equal(1, Quaternion.Dot(from, MmdMath.Between(from, from, rate)), 0.000001f);
    }

    [Fact]
    public void Part_WithoutATurnOrNumbers_IsNone()
    {
        Assert.Equal(Quaternion.Identity, MmdMath.Part(Quaternion.Identity, 0.5f));
        Assert.Equal(Quaternion.Identity, MmdMath.Part(BoneModels.Around(Vector3.UnitX, 30), float.NaN));
        Assert.Equal(Quaternion.Identity, MmdMath.Part(BoneModels.Around(Vector3.UnitX, 30), float.PositiveInfinity));
        Assert.Equal(Quaternion.Identity, MmdMath.Part(new Quaternion(float.NaN, 0, 0, 1), 1));
    }
}
