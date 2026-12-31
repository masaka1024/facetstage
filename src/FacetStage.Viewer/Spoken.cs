using System.Runtime.CompilerServices;
using FacetStage.Edit;

namespace FacetStage.Viewer;

/// <summary>What the parts of open windows say, so that they can say it again when the language is switched.</summary>
internal static class Spoken
{
    /// <summary>They go with their control.</summary>
    private static readonly ConditionalWeakTable<Control, List<Action>> Known = [];

    /// <param name="say">Gives the control its texts, now and each time that the language is another.</param>
    public static T Says<T>(this T control, Action<T> say) where T : Control
    {
        say(control);
        Known.GetOrCreateValue(control).Add(() => say(control));
        return control;
    }

    /// <summary>The name by which programs find a part of the window, and people who do not see it hear what it is. Only the second is translated.</summary>
    public static T SaysName<T>(this T control, Func<string> name) where T : Control
    {
        control.Name = Speech.In(Language.Japanese, name);
        return control.Says(c => c.AccessibleName = name());
    }

    /// <summary>In the language of now, with all parts of it. Their places are for whoever owns them.</summary>
    public static void SayAgain(Control control)
    {
        if (Known.TryGetValue(control, out var texts))
        {
            texts.ForEach(say => say());
        }

        foreach (Control part in control.Controls)
        {
            SayAgain(part);
        }
    }
}
