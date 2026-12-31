namespace FacetStage.Fx;

/// <summary>One state a pass sets.</summary>
/// <param name="Name">In capitals, as in the Direct3D 9 documentation without D3DRS_.</param>
/// <param name="Value">The D3D9 number: 0 or 1 for a switch, the enum value, or the number itself.</param>
/// <param name="Parameter">
/// Name of the effect parameter that supplies the value while drawing; <paramref name="Value"/> is then its default.
/// </param>
public sealed record RenderStateSetting(string Name, double Value, string? Parameter = null);

/// <summary>
/// The render states a pass sets. States it does not mention stay as they were, so this is not a complete set:
/// the renderer starts from what MME has set for the object and applies this to it.
/// </summary>
public sealed class RenderStateBlock(RenderStateSetting[] settings)
{
    public static RenderStateBlock Empty { get; } = new([]);

    public IReadOnlyList<RenderStateSetting> Settings { get; } = settings;

    /// <summary>The setting of the state with this name in any case; null when the pass leaves it alone.</summary>
    public RenderStateSetting? Find(string name) =>
        Settings.FirstOrDefault(setting => setting.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public bool IsSet(string name) => Find(name) is not null;

    /// <summary>
    /// <paramref name="start"/> with the settings of the pass on top. <paramref name="parameter"/> gives the current
    /// value of an effect parameter by name; where it gives none, the default counts.
    /// </summary>
    public RenderStates Apply(RenderStates start, Func<string, double?>? parameter = null)
    {
        foreach (var setting in Settings)
        {
            var definition = RenderStateTable.Find(setting.Name)!;
            var value = setting.Parameter is { } name ? parameter?.Invoke(name) ?? setting.Value : setting.Value;

            // A parameter can hold anything; like D3D9, keep the state when the value means nothing.
            start = definition.Accepts(value) ? definition.Set(start, value) : start;
        }

        return start;
    }
}
