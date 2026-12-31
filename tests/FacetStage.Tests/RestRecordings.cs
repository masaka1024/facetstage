using FacetStage.Motions;

namespace FacetStage.Tests;

/// <summary>
/// Recordings of the rest of MMD 9.32: ways to look, windows, lips, eyes, bodies, noise, changed models, English. A folder for each in the folder "rest" of testdata.json.
/// "tools\motions rest" writes what they start from, a person in MMD the rest. A test that asks for one that is missing is skipped with its name; what is there but
/// cannot be read lets it fail.
/// </summary>
internal static class RestRecordings
{
    private const string What = "残りの働きの記録";

    public static OutputRecording Get(string name) => Get(TestPaths.Rest, name);

    /// <summary>Skips the test when MMD has not been there, but lets it fail when only a part of the recording is there.</summary>
    internal static OutputRecording Get(string? folder, string name)
    {
        var recipe = RestRecipes.All.SingleOrDefault(r => r.Name == name) ?? throw new ArgumentException($"「{name}」という{What}は、一覧にありません。");
        Assert.SkipWhen(folder is null, $"{What}「{name}」がありません（testdata.json に rest がありません）。");
        var recording = new OutputRecording(recipe, Path.Combine(folder!, name), What);
        Assert.SkipUnless(File.Exists(Path.Combine(recording.Folder, "before.pmm")), $"{What}「{name}」がありません（dotnet run --project tools\\motions -- rest で作る）。");
        Assert.SkipUnless(recording.IsRecorded, $"{What}「{name}」は、MMDでまだ記録していません（手順は、そのフォルダーの 手順.md）。");
        return recording;
    }
}
