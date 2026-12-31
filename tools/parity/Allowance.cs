/// What may be over the limits, each with its case, its target and how many pixels at most with either effect compiler. Everything else that is
/// over makes the exit code 1. An entry needs a reason that was looked into; see the report of task 6b.
static class Allowance
{
    static readonly (string Case, int Target, int With43, int With47)[] Pixels =
    [
        // With inputs moved by 1 or 2 steps of a float Direct3D 9 puts such pixels over against itself, among them 1 of our 2 in
        // each case. Probably rounding of the interpolated inputs, made larger; not proven.
        ("Point light (synthetic)", 1, 2, 2),
        ("Directional light (synthetic)", 1, 2, 2),
        // 9.289 against 9.266. Moved in the same way, Direct3D 9 puts this very pixel over against itself.
        // Compiler 47 makes other instructions than D3DX 9. When Direct3D 9 runs those too, the two pixels that are over only
        // with 47 are gone.
        ("ShadingTransparent (synthetic, hostile 1)", 0, 0, 1),
        ("ShadingTransparent (synthetic, hostile 2)", 0, 1, 2),
    ];

    /// The one deliberate error that must not show, because it cancels.
    const string Harmless = "camera matrix 1 % larger (cancels in the division by w)";

    public static IEnumerable<string> Unexpected(string mode, string name, Runner.Output output)
    {
        foreach (var problem in output.Problems) yield return $"{name}: {problem}";
        if (mode == "faults")
        {
            var harmless = name.EndsWith(" FAULT " + Harmless, StringComparison.Ordinal);
            if (output.Results.All(r => r.Same) != harmless) yield return $"{name}: {(harmless ? "reported" : "not reported")}";
            yield break;
        }
        for (var i = 0; i < output.Results.Length; i++)
        {
            var allowed = Pixels.Where(p => p.Case == name && p.Target == i).Sum(p => Runner.Compiler.Version.StartsWith("D3DCOMPILER_43", StringComparison.OrdinalIgnoreCase) ? p.With43 : p.With47);
            if (output.Results[i].Over > allowed) yield return $"{name}: target {i} has {output.Results[i].Over} pixels over, {allowed} are allowed";
        }
    }
}
