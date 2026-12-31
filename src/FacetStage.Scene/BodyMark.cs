using System.Numerics;

namespace FacetStage.Scene;

/// <summary>A rigid body where physics has it, for 剛体表示.</summary>
/// <param name="Model">Position in <see cref="Formats.PmmDocument.Models"/>.</param>
/// <param name="Body">Position in <see cref="Formats.ModelData.RigidBodies"/>.</param>
/// <param name="Shape">0 a ball, 1 a box, 2 a capsule, as in the file.</param>
/// <param name="Size">As in the file: the radius of a ball; half of each side of a box; the radius of a capsule and how long it is between its two halves of a ball.</param>
/// <param name="World">Where its middle is, and how it is turned. A capsule stands along Y.</param>
/// <param name="IsMoved">Whether physics moves it, by its kind in the file; else it follows its bone.</param>
public readonly record struct BodyMark(int Model, int Body, byte Shape, Vector3 Size, Matrix4x4 World, bool IsMoved);
