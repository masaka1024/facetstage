namespace FacetStage.Formats;

/// <summary>Collects texture names and splits the "texture*sphere" notation of PMD and .x.</summary>
internal sealed class TextureSpec
{
    private readonly List<string> _names = [];
    private readonly Dictionary<string, int> _indices = [];

    public string[] Names => [.. _names];

    public int Add(string name)
    {
        if (!_indices.TryGetValue(name, out var index))
        {
            _indices[name] = index = _names.Count;
            _names.Add(name);
        }

        return index;
    }

    /// <summary>Sets the texture and sphere map of a material. ".sph" multiplies, ".spa" adds.</summary>
    public void Apply(Material material, string spec)
    {
        foreach (var part in spec.Split('*', StringSplitOptions.RemoveEmptyEntries))
        {
            var isSph = part.EndsWith(".sph", StringComparison.OrdinalIgnoreCase);
            var isSpa = part.EndsWith(".spa", StringComparison.OrdinalIgnoreCase);

            // A second part is a sphere map even without a telling extension; MMD then multiplies.
            if (isSph || isSpa || material.TextureIndex >= 0)
            {
                material.SphereIndex = Add(part);
                material.SphereMode = isSpa ? SphereMode.Add : SphereMode.Multiply;
            }
            else
            {
                material.TextureIndex = Add(part);
            }
        }
    }
}
