// Moves the vertices of a model as its bones and morphs say. The formulas are those of Skinning.cs, against which the tests compare.

// Vertices that one thread group takes; also in MeshDeformer.cs.
#define GROUP 64

cbuffer Job : register(b0)
{
    uint First;     // vertex
    uint Count;
    uint Stride;    // of what is written, in bytes
    uint HasUvs;    // whether the additional texture coordinates are written too
    uint Color;     // of an outline, D3DCOLOR
    float Width;    // of an outline
};

struct Rest
{
    float3 Position;
    float3 Normal;
    float2 Uv;
    int4 Bones;     // -1 for none
    float4 Weights;
    float EdgeScale;
    int Kind;
    int Morph;      // place in Morphs, or -1
    int Sphere;     // place in Spheres, or -1 when Kind is not Spherical
};

struct Bone
{
    float4 X, Y, Z; // columns of the matrix for row vectors
    float4 Turn;    // the same as a dual quaternion, only for models that need it
    float4 Dual;
};

struct Sphere { float3 Centre, Centre0, Centre1; };
struct Uvs { float4 Uv[4]; };

StructuredBuffer<Rest> Vertices : register(t0);
StructuredBuffer<Bone> Bones : register(t1);
StructuredBuffer<Sphere> Spheres : register(t2);
StructuredBuffer<Uvs> ExtraUvs : register(t3);
ByteAddressBuffer Morphs : register(t4);    // position, texture coordinate, with HasUvs also the additional ones
ByteAddressBuffer Body : register(t5);      // for outlines: what deform has written
RWByteAddressBuffer Result : register(u0);

static const int Linear = 0, Spherical = 1, Dual = 2;

// Nothing here keeps a read inside its buffer: an "if" may be decided after the read. What protects is that MeshDeformer.cs binds each buffer
// as a view with its size, outside of which Direct3D 12 reads 0 and writes nothing.

float3 Place(float3 p, Bone b) { return float3(dot(float4(p, 1), b.X), dot(float4(p, 1), b.Y), dot(float4(p, 1), b.Z)); }
float3 Direction(float3 n, Bone b) { return float3(dot(n, b.X.xyz), dot(n, b.Y.xyz), dot(n, b.Z.xyz)); }
float3 Turned(float3 v, float4 q) { return v + (2 * cross(q.xyz, cross(q.xyz, v) + (q.w * v))); }

// Graphics cards may calculate sin and cos only roughly, and how roughly differs from one to the next; a large model multiplies the error.
// These are the same everywhere, and good to 1e-7 from 0 to a quarter turn.
float Sine(float x)
{
    float s = x * x;
    return x * (1 + (s * (-1 / 6.0 + (s * (1 / 120.0 + (s * (-1 / 5040.0 + (s * (1 / 362880.0 - (s / 39916800.0))))))))));
}

float Cosine(float x)
{
    float s = x * x;
    return 1 + (s * (-0.5 + (s * (1 / 24.0 + (s * (-1 / 720.0 + (s * (1 / 40320.0 + (s * (-1 / 3628800.0 + (s / 479001600.0)))))))))));
}

float4 Slerp(float4 a, float4 b, float amount)
{
    float c = dot(a, b);
    b = c < 0 ? -b : b;
    c = abs(c);
    float s = length(b - (a * c));
    if (s < 1e-3)
    {
        return lerp(a, b, amount);
    }

    float angle = atan2(s, c);
    angle += (s * Cosine(angle)) - (c * Sine(angle));
    return ((a * Sine((1 - amount) * angle)) + (b * Sine(amount * angle))) / Sine(angle);
}

void Bend(Rest v, inout float3 position, inout float3 normal)
{
    float3 sumPosition = 0, sumNormal = 0;
    float total = 0;
    for (int i = 0; i < 4; i++)
    {
        if (v.Bones[i] >= 0 && v.Weights[i] != 0)
        {
            Bone bone = Bones[v.Bones[i]];
            sumPosition += Place(position, bone) * v.Weights[i];
            sumNormal += Direction(normal, bone) * v.Weights[i];
            total += v.Weights[i];
        }
    }

    if (abs(total) > 1e-6)
    {
        position = sumPosition / total;
        normal = sumNormal;
    }
    else if (v.Bones[0] >= 0)
    {
        Bone bone = Bones[v.Bones[0]];
        position = Place(position, bone);
        normal = Direction(normal, bone);
    }
}

void BendAround(Rest v, inout float3 position, inout float3 normal)
{
    Sphere sphere = Spheres[v.Sphere];
    Bone a = Bones[v.Bones[0]], b = Bones[v.Bones[1]];
    float weight = v.Weights[0];
    float4 turn = Slerp(a.Turn, b.Turn, 1 - weight);
    position = Turned(position - sphere.Centre, turn) + (Place(sphere.Centre0, a) * weight) + (Place(sphere.Centre1, b) * (1 - weight));
    normal = Turned(normal, turn);
}

void BendDual(Rest v, inout float3 position, inout float3 normal)
{
    float4 turn = 0, dual = 0;
    for (int i = 0; i < 4; i++)
    {
        if (v.Bones[i] >= 0 && v.Weights[i] != 0)
        {
            Bone bone = Bones[v.Bones[i]];
            float weight = dot(turn, bone.Turn) < 0 ? -v.Weights[i] : v.Weights[i];
            turn += bone.Turn * weight;
            dual += bone.Dual * weight;
        }
    }

    float size = length(turn);
    if (size > 1e-6)
    {
        turn /= size;
        dual /= size;
        position = Turned(position, turn) + (2 * ((dual.xyz * turn.w) - (turn.xyz * dual.w) - cross(dual.xyz, turn.xyz)));
        normal = Turned(normal, turn);
    }
}

[numthreads(GROUP, 1, 1)]
void deform(uint id : SV_DispatchThreadID)
{
    uint index = First + min(id, Count - 1);    // the rest of the last group does the last one again
    Rest v = Vertices[index];
    float3 position = v.Position, normal = v.Normal;
    float2 uv = v.Uv;
    uint change = (uint)v.Morph * (Stride - 12);    // the same without the normal
    if (v.Morph >= 0)
    {
        position += asfloat(Morphs.Load3(change));
        uv += asfloat(Morphs.Load2(change + 12));
    }

    [branch]
    if (v.Kind == Spherical)
    {
        BendAround(v, position, normal);
    }
    else
    {
        [branch]
        if (v.Kind == Dual)
        {
            BendDual(v, position, normal);
        }
        else
        {
            Bend(v, position, normal);
        }
    }

    float size = dot(normal, normal);
    normal = size > 1e-20 ? normal / sqrt(size) : 0;

    uint place = index * Stride;
    Result.Store4(place, asuint(float4(position, normal.x)));
    Result.Store4(place + 16, asuint(float4(normal.yz, uv)));
    if (HasUvs)
    {
        Uvs extra = ExtraUvs[index];
        for (uint i = 0; i < 4; i++)
        {
            float4 more = v.Morph >= 0 ? asfloat(Morphs.Load4(change + 20 + (i * 16))) : 0;
            Result.Store4(place + 32 + (i * 16), asuint(extra.Uv[i] + more));
        }
    }
}

// Outlines and ground shadows: moved outwards, and with one colour.
[numthreads(GROUP, 1, 1)]
void outline(uint id : SV_DispatchThreadID)
{
    uint index = First + min(id, Count - 1);    // the rest of the last group does the last one again
    float3 position = asfloat(Body.Load3(index * Stride));
    float3 normal = asfloat(Body.Load3((index * Stride) + 12));
    Result.Store4(index * 16, uint4(asuint(position + (normal * (Width * Vertices[index].EdgeScale))), Color));
}
