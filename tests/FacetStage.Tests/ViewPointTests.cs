using System.Numerics;
using FacetStage.Scene;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>The camera in the hand of the user.</summary>
public class ViewPointTests
{
    private static readonly ViewPoint Start = new(new Vector3(0, 10, 0), 45, Vector3.Zero, MathF.PI / 6);

    /// <summary>Where a point is seen, from -1 to 1; y goes up.</summary>
    private static Vector2 Seen(ViewPoint view, Vector3 point)
    {
        var camera = view.ToCamera(1280, 720);
        var clip = Vector4.Transform(point, camera.View * camera.Projection);
        return new Vector2(clip.X, clip.Y) / clip.W;
    }

    /// <summary>What is in front of the target goes where the mouse goes.</summary>
    [Fact]
    public void Rotated_TurnsTheSceneWithTheMouse()
    {
        var front = new Vector3(0, 10, -5);
        Assert.True(Seen(Start.Rotated(50, 0), front).X > 0.01f);
        Assert.True(Seen(Start.Rotated(-50, 0), front).X < -0.01f);
        Assert.True(Seen(Start.Rotated(0, 50), front).Y < -0.01f);
        Assert.Equal(Vector2.Zero, Seen(Start.Rotated(50, 70), Start.Target));
    }

    /// <summary>Exactly under the mouse, from any direction.</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(200, -90)]
    public void Moved_KeepsTheTargetUnderTheMouse(int turnX, int turnY)
    {
        var turned = Start.Rotated(turnX, turnY);
        var seen = Seen(turned.Moved(64, 36, 720), Start.Target);
        Assert.Equal(0.1f, seen.X, 4);
        Assert.Equal(-0.1f, seen.Y, 4);
    }

    [Fact]
    public void Zoomed_ForwardsBringsNearer_AndGoesThroughTheTarget()
    {
        Assert.Equal(40.5f, Start.Zoomed(1).Distance, 3);
        Assert.True(Start.Zoomed(-1).Distance > 45);
        var view = Start;
        for (var i = 0; i < 60; i++)
        {
            view = view.Zoomed(1);
        }

        Assert.True(view.Distance < 0);
    }

    [Theory]
    [InlineData(1e9f)]
    [InlineData(-1e9f)]
    public void AnythingStaysFinite(float much)
    {
        foreach (var start in new[] { Start, Start with { Distance = 0 } })
        {
            var view = start;
            for (var i = 0; i < 200; i++)
            {
                view = view.Rotated(much, much).Moved(much, much, 0).Zoomed(much);
            }

            var camera = view.ToCamera(1, 1);
            foreach (var matrix in new[] { camera.View, camera.Projection, camera.View * camera.Projection })
            {
                for (var i = 0; i < 16; i++)
                {
                    Assert.True(float.IsFinite(matrix[i / 4, i % 4]), $"{matrix}");
                }
            }
        }
    }
}
