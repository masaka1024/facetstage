using System.Collections.Immutable;

namespace FacetStage.Formats;

/// <summary>Something cannot be written into a file of MMD.</summary>
/// <param name="message">For the user: what it is, and what to do.</param>
public sealed class WriteException(string message) : Exception(message)
{
    /// <summary>The items, or this exception when the array was never set.</summary>
    /// <param name="what">For the user.</param>
    internal static ImmutableArray<T> Items<T>(ImmutableArray<T> items, string what) =>
        items.IsDefault ? throw new WriteException($"{what}がありません。保存できません。") : items;

    internal static WriteException Missing(Both what) => new(Notice.Of($"{what.Japanese}がありません。保存できません。", $"There is nothing for this in {what.English}. It cannot be saved."));
}
