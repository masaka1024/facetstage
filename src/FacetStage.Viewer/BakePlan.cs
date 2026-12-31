using System.Collections.Immutable;
using FacetStage.Edit;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Scene;

namespace FacetStage.Viewer;

/// <summary>What is to be baked, and into which files.</summary>
/// <param name="Models">Positions in <see cref="PmmDocument.Models"/>.</param>
/// <param name="Last">The last frame. The first is always 0.</param>
/// <param name="Pmm">The baked project; null for none.</param>
/// <param name="MotionFolder">Gets a motion for each of the models, see <see cref="Baker.MotionNamesOf"/>; null for none.</param>
/// <param name="Part">Of the motions.</param>
internal sealed record BakePlan(ImmutableArray<int> Models, int Last, string? Pmm, string? MotionFolder, BakedPart Part)
{
    /// <summary>What the window begins with: the project beside the first one, of all models that can be baked, up to the last key.</summary>
    public static BakePlan Of(Project project) => new([.. Baker.ChoicesOf(project.Document).Where(choice => choice.WhyNot is null).Select(choice => choice.Model)], project.LastFrame,
        Path.Combine(Path.GetDirectoryName(project.File)!, PmmNameOf(project.File)), null, BakedPart.SwingOnly);

    /// <param name="project">Its file, with or without a folder.</param>
    public static string PmmNameOf(string project) => Baker.Named(Baker.NameOf(project), $"_{Texts.Baked}.pmm");
}

/// <param name="Model">Position in <see cref="PmmDocument.Models"/>.</param>
/// <param name="Bones">So many of its bones physics moves.</param>
/// <param name="WhyNot">For the user, why it cannot be baked; null when it can.</param>
internal sealed record BakeChoice(int Model, string Name, int Bones, string? WhyNot);

/// <param name="Refusal">For the user: why it cannot be done like this, and what to do. Then the rest is empty.</param>
/// <param name="Replaced">Full paths of the files that are there and would be replaced, also the .emm of a project that would be.</param>
/// <param name="Notes">For the user, only to know.</param>
internal sealed record BakeCheck(string? Refusal, ImmutableArray<string> Replaced, ImmutableArray<string> Notes);

/// <summary>What the window with the settings begins with.</summary>
/// <param name="Choices">Those that cannot be baked too, as the user looks for them.</param>
/// <param name="Last">The last frame that is proposed.</param>
/// <param name="LastKey">Of the project.</param>
internal sealed record BakeQuestion(ImmutableArray<BakeChoice> Choices, int Last, int LastKey)
{
    /// <summary>What the user has chosen the last time that he was asked; null for the first time.</summary>
    public BakeAnswer? Before { get; init; }

    /// <summary>What is to be said about a choice. It can take a while, and is called on another thread, though never twice at once.</summary>
    public Func<BakeAnswer, BakeCheck> Check { get; init; } = static _ => new BakeCheck(null, [], []);

    public static BakeQuestion Of(Project project, PlayOptions options) => new(Baker.ChoicesOf(project.Document), project.LastFrame, project.LastFrame)
    {
        // Which files there will be is known, but not yet where.
        Check = answer => Baker.CheckWithoutPlaces(project, answer.PlanFor("", ""), options),
    };

    /// <summary>For the case that it did not come to an end.</summary>
    public BakeQuestion After(BakeAnswer answer) => this with { Last = answer.Last, Before = answer };
}

/// <summary>What the user wants.</summary>
/// <param name="Models">Positions in <see cref="PmmDocument.Models"/>.</param>
/// <param name="Part">Of the motions.</param>
internal sealed record BakeAnswer(ImmutableArray<int> Models, int Last, bool WritesProject, bool WritesMotions, BakedPart Part)
{
    /// <param name="project">The place of the baked project, when it is wanted.</param>
    /// <param name="folder">The same for the motions.</param>
    public BakePlan PlanFor(string? project, string? folder) => new(Models, Last, WritesProject ? project : null, WritesMotions ? folder : null, Part);
}

internal enum BakeEnd { Done, Cancelled, Failed }

/// <param name="Files">Full paths of those that are written and have their names, also after <see cref="BakeEnd.Failed"/>.</param>
/// <param name="Error">For the user when it failed.</param>
/// <param name="Warnings">For the user: where the keys are not what physics had, and what else he should know of the files that are written; and which folder could not be deleted, also when there are none.</param>
internal sealed record BakeResult(BakeEnd End, ImmutableArray<string> Files, string? Error, ImmutableArray<string> Warnings);
