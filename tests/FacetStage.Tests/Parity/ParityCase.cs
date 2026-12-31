using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FacetStage.Tests.Parity;

/// <summary>
/// One pass of ray-mmd with all its inputs, and what Microsoft's Direct3D 9 drew with them. Written by
/// "tools\parity data" and read by the tests. The inputs come from the user's model and ray-mmd, so the files stay
/// under testdata, outside of the repository.
/// </summary>
internal sealed class ParityCase
{
    private const string Description = "case.json";

    private static readonly JsonSerializerOptions Options = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    /// <summary>In the folder of ray-mmd.</summary>
    public required string Effect { get; init; }

    public required string Technique { get; init; }

    public required string Pass { get; init; }

    /// <summary>Render states before the pass, by the names of Direct3D 9.</summary>
    public required Dictionary<string, double> States { get; init; }

    public required bool HasDepth { get; init; }

    /// <summary>A D3DCOLOR.</summary>
    public required uint Clear { get; init; }

    /// <summary>D3DPRIMITIVETYPE: 4 for triangles with indices, 6 for a fan without.</summary>
    public required int Topology { get; init; }

    public required Part[] Parts { get; init; }

    public required Picture[] Targets { get; init; }

    public required Dictionary<string, Picture> Textures { get; init; }

    /// <summary>Position, normal and texture coordinate: 8 numbers for each vertex.</summary>
    [JsonIgnore]
    public float[] Vertices { get; set; } = [];

    [JsonIgnore]
    public ushort[] Indices { get; set; } = [];

    public static ParityCase Load(string path)
    {
        using var file = ZipFile.OpenRead(path);
        var result = JsonSerializer.Deserialize<ParityCase>(Read(Description), Options)!;
        result.Vertices = MemoryMarshal.Cast<byte, float>(Read("vertices")).ToArray();
        result.Indices = MemoryMarshal.Cast<byte, ushort>(Read("indices")).ToArray();
        foreach (var (name, picture) in result.Textures)
        {
            picture.Data = Read($"texture {name}");
        }

        for (var i = 0; i < result.Targets.Length; i++)
        {
            result.Targets[i].Data = Read($"expected {i}");
            result.Targets[i].Before = file.GetEntry($"before {i}") is null ? null : Read($"before {i}");
        }

        return result;

        byte[] Read(string name)
        {
            using var stream = file.GetEntry(name)!.Open();
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            return bytes.ToArray();
        }
    }

    public void Save(string path)
    {
        using var file = new ZipArchive(File.Create(path), ZipArchiveMode.Create);
        Write(Description, JsonSerializer.SerializeToUtf8Bytes(this, Options));
        Write("vertices", MemoryMarshal.AsBytes(Vertices.AsSpan()));
        Write("indices", MemoryMarshal.AsBytes(Indices.AsSpan()));
        foreach (var (name, picture) in Textures)
        {
            Write($"texture {name}", picture.Data);
        }

        for (var i = 0; i < Targets.Length; i++)
        {
            Write($"expected {i}", Targets[i].Data);
            if (Targets[i].Before is { } before)
            {
                Write($"before {i}", before);
            }
        }

        void Write(string name, ReadOnlySpan<byte> bytes)
        {
            using var stream = file.CreateEntry(name).Open();
            stream.Write(bytes);
        }
    }

    /// <summary>One draw: what it takes from the indices, and the parameters by name.</summary>
    public sealed record Part(int Start, int Primitives, Dictionary<string, float[]> Values);

    /// <param name="Format">D3DFORMAT.</param>
    public sealed record Picture(int Width, int Height, int Format, int Levels)
    {
        /// <summary>All levels one after the other, without gaps. For a target what Direct3D 9 drew.</summary>
        [JsonIgnore]
        public byte[] Data { get; set; } = [];

        /// <summary>What a target holds before the draw; null when it is cleared.</summary>
        [JsonIgnore]
        public byte[]? Before { get; set; }
    }
}
