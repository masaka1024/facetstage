using System.Numerics;

namespace FacetStage.Formats;

/// <summary>
/// Turns the data objects of a .x file into <see cref="ModelData"/>: applies the frame matrices, gives each
/// (position, normal) pair its own vertex, fans polygons into triangles and groups them by material.
/// </summary>
internal sealed class XMeshBuilder
{
    /// <summary>Longer than any path of Windows that MMD can open.</summary>
    private const int MaxTextureName = 2048;

    private readonly XDocument _document;
    private readonly List<Vertex> _vertices = [];
    private readonly List<Vector4> _colors = [];
    private readonly List<(Material Material, List<int> Indices)> _materials = [];
    private readonly TextureSpec _textures = new();
    private readonly List<string> _warnings = [];

    /// <summary>What was read of every material, because a file can use one with a million things in it a million times.</summary>
    private readonly Dictionary<XObject, Material> _read = [];
    private bool _hasColors;

    public XMeshBuilder(XDocument document) => _document = document;

    public ModelData Build()
    {
        Visit(_document.Root, Matrix4x4.Identity);

        var indices = new List<int>();
        foreach (var (material, own) in _materials)
        {
            material.IndexStart = indices.Count;
            material.IndexCount = own.Count;
            indices.AddRange(own);
        }

        var model = new ModelData
        {
            Format = ModelFormat.X,
            Vertices = [.. _vertices],
            VertexColors = _hasColors ? [.. _colors] : null,
            Indices = [.. indices],
            Materials = [.. _materials.Select(m => m.Material)],
            Textures = _textures.Names,
        };
        model.Warnings.AddRange(_warnings);
        return model;
    }

    private XValues Values(XObject node) => new(_document.Tokens, node);

    private void Visit(XObject node, Matrix4x4 world)
    {
        foreach (var child in node.Children)
        {
            if (child.Is("Frame"))
            {
                var local = Matrix4x4.Identity;
                if (child.Child("FrameTransformMatrix") is { } matrix)
                {
                    var v = Values(matrix);
                    local = new Matrix4x4(
                        v.Float(), v.Float(), v.Float(), v.Float(), v.Float(), v.Float(), v.Float(), v.Float(),
                        v.Float(), v.Float(), v.Float(), v.Float(), v.Float(), v.Float(), v.Float(), v.Float());
                }

                Visit(child, local * world); // row vectors: v * local * parent
            }
            else if (child.Is("Mesh"))
            {
                AddMesh(child, world);
            }
        }
    }

    private void AddMesh(XObject mesh, Matrix4x4 world)
    {
        var values = Values(mesh);
        var positions = values.Array(values.Count(3), () => Vector3.Transform(values.Vec3(), world));
        var faces = values.Faces(positions.Length);

        var uvs = new Vector2[positions.Length];
        var colors = Enumerable.Repeat(Vector4.One, positions.Length).ToArray();
        if (mesh.Child("MeshTextureCoords") is { } coords)
        {
            var v = Values(coords);
            var read = v.Array(v.Count(2), v.Vec2);
            read.AsSpan(0, Math.Min(read.Length, uvs.Length)).CopyTo(uvs);
        }

        if (mesh.Child("MeshVertexColors") is { } vertexColors)
        {
            var v = Values(vertexColors);
            for (var i = v.Count(5); i > 0; i--)
            {
                var index = v.Index(positions.Length);
                colors[index] = v.Vec4();
            }

            _hasColors = true;
        }

        var (normals, normalFaces) = Normals(mesh, positions, faces, world);
        var materials = Materials(mesh, out var faceMaterials);

        // Vertex i starts as position i; a position used with a second normal gets another vertex.
        var first = _vertices.Count;
        var assigned = new int[positions.Length];
        Array.Fill(assigned, -1);
        for (var i = 0; i < positions.Length; i++)
        {
            _vertices.Add(new Vertex
            {
                Position = positions[i],
                Normal = Vector3.UnitY,
                Uv = uvs[i],
                Bone0 = -1,
                Bone1 = -1,
                Bone2 = -1,
                Bone3 = -1,
                Weight0 = 1,
            });
            _colors.Add(colors[i]);
        }

        var split = new Dictionary<(int Position, int Normal), int>();

        int Corner(int position, int normal)
        {
            if (assigned[position] < 0)
            {
                assigned[position] = normal;
                split[(position, normal)] = first + position;
                SetNormal(first + position, normals[normal]);
            }

            if (!split.TryGetValue((position, normal), out var vertex))
            {
                split[(position, normal)] = vertex = _vertices.Count;
                _vertices.Add(_vertices[first + position]);
                _colors.Add(colors[position]);
                SetNormal(vertex, normals[normal]);
            }

            return vertex;
        }

        for (var f = 0; f < faces.Length; f++)
        {
            // The list may be shorter than the faces; the rest use its last entry.
            var material = faceMaterials.Length == 0 ? 0 : faceMaterials[Math.Min(f, faceMaterials.Length - 1)];
            var target = materials[material];
            for (var k = 2; k < faces[f].Length; k++)
            {
                target.Add(Corner(faces[f][0], normalFaces[f][0]));
                target.Add(Corner(faces[f][k - 1], normalFaces[f][k - 1]));
                target.Add(Corner(faces[f][k], normalFaces[f][k]));
            }
        }
    }

    private void SetNormal(int vertex, Vector3 normal)
    {
        var copy = _vertices[vertex];
        copy.Normal = normal;
        _vertices[vertex] = copy;
    }

    private static Vector3 Unit(Vector3 v) => v.LengthSquared() > 1e-20f ? Vector3.Normalize(v) : Vector3.UnitY;

    /// <summary>The mesh's normals with their own face list, or smooth normals computed from the faces.</summary>
    private (Vector3[] Normals, int[][] Faces) Normals(XObject mesh, Vector3[] positions, int[][] faces, Matrix4x4 world)
    {
        if (mesh.Child("MeshNormals") is { } node)
        {
            // Normals go through the inverse transpose so that non-uniform scales keep them perpendicular.
            var toWorld = Matrix4x4.Invert(world with { Translation = default }, out var inverse)
                ? Matrix4x4.Transpose(inverse)
                : Matrix4x4.Identity;
            var v = Values(node);
            var normals = v.Array(v.Count(3), () => Unit(Vector3.TransformNormal(v.Vec3(), toWorld)));
            var normalFaces = v.Faces(normals.Length);
            if (normalFaces.Length != faces.Length || faces.Where((face, i) => face.Length != normalFaces[i].Length).Any())
            {
                throw v.Error("法線の面がメッシュの面と合いません");
            }

            return (normals, normalFaces);
        }

        // Front faces are clockwise in a left-handed system; cross(b-a, c-a) then points to the viewer. Each triangle counts with
        // its angle at the vertex, and vertices in the same place are not joined: both measured in a recorded stage.
        var sums = new Vector3[positions.Length];
        foreach (var face in faces)
        {
            for (var k = 2; k < face.Length; k++)
            {
                int[] corners = [face[0], face[k - 1], face[k]];
                for (var i = 0; i < 3; i++)
                {
                    var a = positions[corners[i]];
                    var (toNext, toLast) = (positions[corners[(i + 1) % 3]] - a, positions[corners[(i + 2) % 3]] - a);
                    var normal = Vector3.Cross(toNext, toLast);
                    var length = normal.Length();
                    if (length > 0)
                    {
                        sums[corners[i]] += normal / length * MathF.Atan2(length, Vector3.Dot(toNext, toLast));
                    }
                }
            }
        }

        return ([.. sums.Select(Unit)], faces);
    }

    /// <summary>Adds the mesh's materials and returns the index list each one collects.</summary>
    private List<int>[] Materials(XObject mesh, out int[] faceMaterials)
    {
        var added = new List<(Material Material, List<int> Indices)>();
        faceMaterials = [];
        if (mesh.Child("MeshMaterialList") is { } list)
        {
            var v = Values(list);
            var count = v.Int();
            var indices = v.Count(1);
            var objects = list.Children.Where(c => c.IsReference || c.Is("Material")).ToArray();
            if (count < 0 || count != objects.Length)
            {
                throw v.Error($"材質の数 {count} と中身 {objects.Length} 個が合いません");
            }

            faceMaterials = v.Array(indices, () => v.Index(count));
            added.AddRange(objects.Select(o => (Resolve(o), new List<int>())));
        }

        if (added.Count == 0)
        {
            added.Add((new Material(), []));
        }

        _materials.AddRange(added);
        return [.. added.Select(m => m.Indices)];
    }

    /// <summary>The material itself or the one that a reference names, as one of its own for every use.</summary>
    private Material Resolve(XObject node)
    {
        if (node.IsReference)
        {
            var names = _document.Materials;
            node = names.GetValueOrDefault(node.Name) ?? names.GetValueOrDefault(node.FirstWord!) ?? throw new FormatException("X: 参照された材質がありません。");
        }

        if (!_read.TryGetValue(node, out var material))
        {
            _read.Add(node, material = ReadMaterial(node));
        }

        return material.Copy();
    }

    private Material ReadMaterial(XObject node)
    {
        // Colours are kept as the file has them; how MMD lights accessories is the renderer's business. The file has no flags: as recorded, MMD draws
        // only the front also where it is half transparent, and all materials take part in the self shadow once the accessory itself does.
        var v = Values(node);
        var material = new Material
        {
            Name = node.Name,
            Diffuse = v.Vec4(),
            SpecularPower = v.Float(),
            Specular = v.Vec3(),
            Ambient = v.Vec3(), // the file's emissive colour
        };

        material.Flags = material.Diffuse.W == Material.ThrowsNoSelfShadow ? MaterialFlags.SelfShadow | MaterialFlags.GroundShadow : MaterialFlags.SelfShadow | MaterialFlags.GroundShadow | MaterialFlags.SelfShadowMap;
        if (node.Child("TextureFilename") is { } texture)
        {
            if (Values(texture).Text(MaxTextureName, out var start) is { } name)
            {
                // Backslashes are often doubled, as in a C string.
                _textures.Apply(material, name.Replace(@"\\", @"\"));
            }
            else
            {
                _warnings.Add($"テクスチャの名前「{start}」は長すぎます。テクスチャなしで描きます。");
            }
        }

        return material;
    }
}
