using System.Numerics;

namespace FacetStage.Scene;

/// <summary>
/// MMD's camera: it looks at a target from a distance. Left-handed, row vectors.
/// <para>
/// <see cref="View"/> is the whole camera, translate(-target) * rotation * translate(0, 0, distance), so that
/// <c>ObjectState.World * View * Projection</c> takes a vertex to clip space. MMD itself splits it differently:
/// the Direct3D view it sets holds only the distance, and translate(-target) is multiplied into every object's
/// world matrix (see MMDExport.h). Only the products can be compared with MMD. The whole view is what MME
/// shows to effects, with <see cref="Position"/> in the models' own coordinates.
/// </para>
/// </summary>
public sealed class Camera
{
    private const float Near = 1;
    private const float Far = 100_000;

    /// <summary>At distance 0 nothing would fit into a picture without perspective.</summary>
    private const float SmallestWidth = 0.001f;

    /// <param name="rotation">Radians about X, Y and Z; see <see cref="MmdAssumptions.CameraTurn"/>.</param>
    /// <param name="fieldOfView">Vertical, in radians.</param>
    /// <param name="isPerspective">False shows everything in the same size, whatever its depth.</param>
    public Camera(Vector3 target, float distance, Vector3 rotation, float fieldOfView, float aspect, bool isPerspective = true)
    {
        var turn = MmdAssumptions.CameraTurn(rotation);
        Target = target;
        Distance = distance;
        Rotation = rotation;
        FieldOfView = fieldOfView;
        IsPerspective = isPerspective;
        Position = target + Vector3.Transform(new Vector3(0, 0, -distance), turn);

        // The inverse of a rotation is its transpose.
        View = Matrix4x4.CreateTranslation(-target) * Matrix4x4.Transpose(turn) * Matrix4x4.CreateTranslation(0, 0, distance);
        Projection = isPerspective
            ? Matrix4x4.CreatePerspectiveFieldOfViewLeftHanded(fieldOfView, aspect, Near, Far)
            : Orthographic(MathF.Max(MmdAssumptions.OrthographicWidth(distance), SmallestWidth), aspect);
    }

    private static Matrix4x4 Orthographic(float width, float aspect) =>
        Matrix4x4.CreateScale(2 / width, 2 * aspect / width, MmdAssumptions.OrthographicDepth);

    public Vector3 Target { get; }
    public float Distance { get; }
    public Vector3 Rotation { get; }
    public float FieldOfView { get; }
    public bool IsPerspective { get; }
    public Vector3 Position { get; }
    public Matrix4x4 View { get; }
    public Matrix4x4 Projection { get; }
}
