namespace FacetStage.Edit;

/// <summary>An edit that is refused; nothing was changed.</summary>
/// <param name="message">For the user.</param>
public sealed class EditException(string message) : Exception(message)
{
    /// <summary>What stood in the way, without that nothing was changed; null when the message has only both together.</summary>
    public string? Reason { get; init; }
}
