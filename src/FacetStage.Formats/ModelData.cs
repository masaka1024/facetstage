using System.Numerics;

namespace FacetStage.Formats;

public enum ModelFormat { Pmx, Pmd, X }

/// <summary>
/// A model as read from its file. Coordinates are the file's own left-handed values.
/// Index fields use -1 for "none".
/// </summary>
public sealed class ModelData
{
    public ModelFormat Format { get; init; }
    public string Name { get; set; } = "";
    public string NameEnglish { get; set; } = "";
    public string Comment { get; set; } = "";
    public string CommentEnglish { get; set; } = "";
    public bool IsAccessory => Format == ModelFormat.X;

    public Vertex[] Vertices { get; set; } = [];

    /// <summary>Per-vertex colours of a .x mesh, or null when the file has none.</summary>
    public Vector4[]? VertexColors { get; set; }

    public int[] Indices { get; set; } = [];
    public Material[] Materials { get; set; } = [];

    /// <summary>Texture names exactly as the file writes them.</summary>
    public string[] Textures { get; set; } = [];

    /// <summary>Full path of each entry of <see cref="Textures"/>, or null when it was not found. Set by <see cref="ModelLoader"/>.</summary>
    public string?[] TexturePaths { get; set; } = [];

    /// <summary>
    /// The name under which an accessory shows MMD's own picture. Where such a file really exists nothing was recorded; then the file counts.
    /// </summary>
    private const string ScreenName = "screen.bmp";

    /// <summary>Whether some material shows the picture of the program itself.</summary>
    public bool ShowsScreen
    {
        get
        {
            // Asked for in every frame: without new memory.
            for (var i = 0; i < Textures.Length; i++)
            {
                if (IsScreen(i))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Whether this entry of <see cref="Textures"/> stands for the picture of the program itself.</summary>
    public bool IsScreen(int index) =>
        IsAccessory && index >= 0 && index < Textures.Length && Textures[index].Equals(ScreenName, StringComparison.OrdinalIgnoreCase)
        && (index >= TexturePaths.Length || TexturePaths[index] is null);

    public Bone[] Bones { get; set; } = [];

    /// <summary>Bones that have IK, in the order the file solves them (PMD keeps its own IK list; PMX uses bone order).</summary>
    public int[] IkOrder { get; set; } = [];

    public Morph[] Morphs { get; set; } = [];
    public DisplayFrame[] DisplayFrames { get; set; } = [];
    public RigidBody[] RigidBodies { get; set; } = [];
    public Joint[] Joints { get; set; } = [];

    /// <summary>The 10 toon file names of a PMD; empty for other formats.</summary>
    public string[] ToonFiles { get; set; } = [];

    /// <summary>PMX only: how many bytes the numbers of its textures have. It says how many there can be.</summary>
    internal int PmxTextureSize { get; set; } = 4;

    /// <summary>Whether the file has a part with English names. A PMX always has.</summary>
    public bool HasEnglish { get; set; }

    /// <summary>Full path of the file that <see cref="ModelLoader"/> has read; null for a model from elsewhere.</summary>
    public string? SourceFile { get; internal set; }

    /// <summary>SHA-256 of the bytes that were read, for a model that can be saved as a new one: so nobody writes changes into another file than the one they were made for. Null for the others.</summary>
    public string? SourceStamp { get; internal set; }

    /// <summary>The model as its file has it; the same one when nothing of it was changed.</summary>
    public ModelData Original { get => field ?? this; private set; }

    public List<string> Warnings { get; } = [];

    /// <summary>Another model that is the same until something is put into it. Of what is in the arrays nothing may be changed, as both have it.</summary>
    internal ModelData Copy()
    {
        var copy = (ModelData)MemberwiseClone();
        copy.Original = Original;
        return copy;
    }
}
