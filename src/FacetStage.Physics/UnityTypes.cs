#nullable enable

// The engine is made for Unity and can turn its vectors and matrices into Unity's. Nothing here does that; these are only the names and fields that
// Engine/Core/MathTypes.cs needs to be compiled as it is.
namespace UnityEngine;

public struct Vector3(float x, float y, float z)
{
    public float x = x, y = y, z = z;
}

public struct Matrix4x4
{
    public float m00, m01, m02, m03, m10, m11, m12, m13, m20, m21, m22, m23, m30, m31, m32, m33;
}
