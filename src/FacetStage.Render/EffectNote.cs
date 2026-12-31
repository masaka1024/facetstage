using FacetStage.Formats;
using FacetStage.Fx;

namespace FacetStage.Render;

/// <summary>What is wrong with an effect, for the user, in parts.</summary>
/// <param name="File">Full path of the file it is about: the effect, one that it includes, or a picture that it loads.</param>
/// <param name="Line">Counted from 1; 0 when it belongs to no line.</param>
public sealed record EffectNote(string File, int Line, string Reason)
{
    /// <param name="file">The effect.</param>
    internal static EffectNote Of(string file, Exception error, string consequence = "") =>
        error is FxException fault ? new EffectNote(fault.File, fault.Line, fault.Reason + consequence) : new EffectNote(file, 0, FileProblem.Reason(error) + consequence);
}
