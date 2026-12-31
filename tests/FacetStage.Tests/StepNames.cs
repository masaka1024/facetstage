using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Render;
using FacetStage.Scene;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>For tests, to which it does not matter in which language a step has its name. In the program itself each one has two.</summary>
internal static class StepNames
{
    public static void Do(this EditSession session, string name, Func<PmmDocument, PmmDocument> change) => session.Do(Wording.Same(name), change);

    public static void Do(this EditSession session, string name, Func<ProjectContent, ProjectContent> change) => session.Do(Wording.Same(name), change);

    public static IDisposable BeginGesture(this EditSession session, string name) => session.BeginGesture(Wording.Same(name));

    public static void Do(this Editor editor, string name, Func<PmmDocument, PmmDocument> change) => editor.Do(Wording.Same(name), change);

    public static void Do(this Editor editor, string name, Func<ProjectContent, ProjectContent> change) => editor.Do(Wording.Same(name), change);

    public static IDisposable? BeginGesture(this Editor editor, string name) => editor.BeginGesture(Wording.Same(name));

    public static Task<bool> EditEffects(this Editor editor, string name, Func<ProjectContent, AutomaticEffects?, ProjectContent> change, bool readsAgain = false) => editor.EditEffects(Wording.Same(name), change, readsAgain);

    public static void Tell(this NoticeBar notice, string text) => notice.Tell(Wording.Same(text));

    public static void Wait(this NoticeBar notice, string text, Action? giveUp = null) => notice.Wait(Wording.Same(text), giveUp);
}
