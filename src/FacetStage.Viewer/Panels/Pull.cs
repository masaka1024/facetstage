using FacetStage.Edit;
using FacetStage.Formats;

namespace FacetStage.Viewer;

/// <summary>What the mouse does from taking hold of a slider or a point until it lets go: one step of undo, seen in the picture meanwhile.</summary>
internal sealed class Pull(Editor editor)
{
    private (IDisposable Gesture, Wording Name, EditSession Edit)? _now;

    /// <summary>Nothing begins when nothing can be edited now; then the rest does nothing.</summary>
    /// <param name="name">Of the step.</param>
    public void Begin(Wording name)
    {
        End(true);
        if (editor.BeginGesture(name) is { } gesture)
        {
            _now = (gesture, name, editor.Edit!);
        }
    }

    /// <param name="change">Of the project as it was at the beginning.</param>
    public void Do(Func<PmmDocument, PmmDocument> change)
    {
        if (_now is var (_, name, edit) && edit == editor.Edit)
        {
            editor.Do(name, change);
        }
    }

    /// <param name="isKept">Off when all is to be as before.</param>
    /// <returns>Whether there was something to end.</returns>
    public bool End(bool isKept)
    {
        if (_now is not var (gesture, name, edit))
        {
            return false;
        }

        // First this: what follows can come back here.
        _now = null;
        if (!isKept && edit == editor.Edit)
        {
            editor.Do(name, (PmmDocument document) => document);
        }

        gesture.Dispose();
        return true;
    }
}
