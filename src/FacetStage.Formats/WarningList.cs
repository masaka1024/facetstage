using System.Collections.Immutable;

namespace FacetStage.Formats;

/// <summary>Messages for the user. A damaged file could cause millions; after the first ones they are only counted.</summary>
internal sealed class WarningList
{
    private const int Limit = 200;

    private readonly List<string> _messages = [];
    private int _more;
    private WarningList? _losses;

    /// <param name="message">Is not even put together when the list is full.</param>
    public void Add(Func<string> message)
    {
        if (_messages.Count < Limit)
        {
            _messages.Add(message());
        }
        else
        {
            _more++;
        }
    }

    /// <summary>The same for something of the file that the result does not have: writing over the file makes that final.</summary>
    public void AddLoss(Func<string> message)
    {
        Add(message);
        (_losses ??= new WarningList()).Add(message);
    }

    /// <summary>Only those of <see cref="AddLoss"/>.</summary>
    public ImmutableArray<string> Losses => _losses?.ToImmutable() ?? [];

    public ImmutableArray<string> ToImmutable() => _more == 0 ? [.. _messages] : [.. _messages, $"ほかに {_more} 件の問題があります。"];
}
