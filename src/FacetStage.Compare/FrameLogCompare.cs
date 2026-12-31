using System.Globalization;
using System.Text.Json;

namespace FacetStage.Compare;

/// <param name="Draw">Number of the draw that differs. For another event, such as a Clear, the number of the next draw;
/// for a field outside the events, the number of draws.</param>
/// <param name="Field">Path of the field, such as "states.CULLMODE" or "textures[2].format"; "kind" if the events themselves differ. Fields
/// outside the events, such as "backBuffer.format", have the same form.</param>
/// <param name="Reference">The value in the reference log, as JSON.</param>
/// <param name="Actual">The value in the actual log, as JSON.</param>
/// <param name="NotCompared">Fields found in only one log up to here, without array indexes.</param>
public sealed record FrameLogDifference(int Draw, string Field, string Reference, string Actual, IReadOnlyList<string> NotCompared);

/// <summary>
/// Compares two frame.json logs event by event, then the fields outside the events. Whole numbers must be equal; floats
/// a and b are equal if |a - b| &lt;= 1e-4 * max(1, |a|, |b|). Values of "id" only have to stand for the same objects
/// throughout.
/// </summary>
public static class FrameLogCompare
{
    private const double Tolerance = 1e-4;
    private const string DrawKind = "Draw";
    private const string Absent = "(なし)";

    /// <summary>
    /// Compares everything except the position numbers "event" and "draw", which follow from the order. Null means equal in
    /// every field: when no value differs but something exists in only one log,
    /// the first such field is returned as the difference.
    /// </summary>
    /// <exception cref="FormatException">One of the logs cannot be read.</exception>
    public static FrameLogDifference? Compare(string referenceJson, string actualJson)
    {
        var comparison = new Comparison(null);
        return comparison.Run(referenceJson, actualJson) ?? comparison.FirstAbsent();
    }

    /// <summary>Returns the first differing value, or null. What could not be compared is only listed.</summary>
    /// <param name="fields">
    /// Paths without array indexes, such as "states", "states.CULLMODE" or "textures.format"; each includes everything
    /// below it. Null compares all fields.
    /// </param>
    /// <param name="notCompared">
    /// Fields that only one log has, event kinds that one log never has ("kind=Clear"), "dumps" if only one log was made
    /// with saved render targets, and chosen fields that no log has.
    /// </param>
    /// <exception cref="FormatException">One of the logs cannot be read.</exception>
    public static FrameLogDifference? Compare(
        string referenceJson, string actualJson, IReadOnlyCollection<string>? fields, out IReadOnlyList<string> notCompared)
    {
        var comparison = new Comparison(fields);
        var difference = comparison.Run(referenceJson, actualJson);
        notCompared = comparison.NotCompared;
        return difference;
    }

    private sealed class Comparison(IReadOnlyCollection<string>? fields)
    {
        private readonly List<string> _notCompared = [];
        private readonly HashSet<string> _unusedFields = [.. fields ?? []];
        private readonly Dictionary<string, string> _actualIds = [];
        private readonly Dictionary<string, string> _referenceIds = [];
        private FrameLogDifference? _firstAbsent;
        private int _draw;
        private bool _skipDumps;

        public IReadOnlyList<string> NotCompared => _notCompared;

        public FrameLogDifference? FirstAbsent() => _firstAbsent is null ? null : _firstAbsent with { NotCompared = _notCompared };

        public FrameLogDifference? Run(string referenceJson, string actualJson)
        {
            using var referenceDocument = Parse(referenceJson, "基準");
            using var actualDocument = Parse(actualJson, "比較する側");
            var reference = Events(referenceDocument, "基準");
            var actual = Events(actualDocument, "比較する側");
            (reference, actual) = (WithoutKindsMissingFrom(actual, reference), WithoutKindsMissingFrom(reference, actual));

            for (var i = 0; i < Math.Max(reference.Count, actual.Count); i++)
            {
                var (referenceKind, actualKind) = (KindAt(reference, i), KindAt(actual, i));
                if (referenceKind != actualKind)
                {
                    return Difference("kind", referenceKind, actualKind);
                }

                if (CompareObjects(reference[i], actual[i], "", "") is { } difference)
                {
                    return difference;
                }

                if (referenceKind == DrawKind)
                {
                    _draw++;
                }
            }

            // Whether render targets were saved is a choice made when recording, not a property of the frame.
            var (referenceDumps, actualDumps) = (HasDumps(referenceDocument), HasDumps(actualDocument));
            if (referenceDumps != actualDumps && IsChosen("dumps"))
            {
                AddNotCompared("dumps", referenceDumps ? "あり" : Absent, actualDumps ? "あり" : Absent);
                _skipDumps = true;
            }

            if (CompareObjects(referenceDocument.RootElement, actualDocument.RootElement, "", "") is { } headerDifference)
            {
                return headerDifference;
            }

            if (_draw == 0)
            {
                AddNotCompared($"kind={DrawKind}", Absent, Absent);
            }

            foreach (var field in (fields ?? []).Where(_unusedFields.Contains))
            {
                AddNotCompared(field, Absent, Absent);
            }

            return null;
        }

        // A log that never has some kind of event does not record it. Draws are always recorded.
        private List<JsonElement> WithoutKindsMissingFrom(List<JsonElement> other, List<JsonElement> events)
        {
            var kinds = other.Select(Kind).Append(DrawKind).ToHashSet();
            foreach (var kind in events.Select(Kind).Distinct().Where(k => !kinds.Contains(k)))
            {
                AddNotCompared($"kind={kind}", Absent, Absent);
            }

            return events.FindAll(e => kinds.Contains(Kind(e)));
        }

        // path is shown to the user; name is the same without array indexes and is what fields are chosen by.
        private FrameLogDifference? CompareValues(JsonElement reference, JsonElement actual, string path, string name)
        {
            if (reference.ValueKind != actual.ValueKind)
            {
                return Difference(path, Show(reference), Show(actual));
            }

            switch (reference.ValueKind)
            {
                case JsonValueKind.Object:
                    return CompareObjects(reference, actual, path + ".", name + ".");
                case JsonValueKind.Array:
                    if (reference.GetArrayLength() != actual.GetArrayLength())
                    {
                        return Difference(path, Show(reference), Show(actual));
                    }

                    for (var i = 0; i < reference.GetArrayLength(); i++)
                    {
                        if (CompareValues(reference[i], actual[i], $"{path}[{i}]", name) is { } difference)
                        {
                            return difference;
                        }
                    }

                    return null;
                default:
                    var same = reference.ValueKind != JsonValueKind.Number ? Show(reference) == Show(actual)
                        : name == "id" || name.EndsWith(".id", StringComparison.Ordinal) ? SameObject(reference.GetRawText(), actual.GetRawText())
                        : SameNumber(reference.GetRawText(), actual.GetRawText());
                    return same ? null : Difference(path, Show(reference), Show(actual));
            }
        }

        private FrameLogDifference? CompareObjects(JsonElement reference, JsonElement actual, string pathPrefix, string namePrefix)
        {
            foreach (var property in reference.EnumerateObject())
            {
                var name = namePrefix + property.Name;
                if (!IsChosen(name))
                {
                    continue;
                }

                if (!actual.TryGetProperty(property.Name, out var value))
                {
                    AddNotCompared(name, Show(property.Value), Absent, pathPrefix + property.Name);
                }
                else if (CompareValues(property.Value, value, pathPrefix + property.Name, name) is { } difference)
                {
                    return difference;
                }
            }

            foreach (var property in actual.EnumerateObject())
            {
                var name = namePrefix + property.Name;
                if (IsChosen(name) && !reference.TryGetProperty(property.Name, out _))
                {
                    AddNotCompared(name, Absent, Show(property.Value), pathPrefix + property.Name);
                }
            }

            return null;
        }

        private bool IsChosen(string name)
        {
            if (name is "event" or "draw" or "kind" or "events" || (name == "dumps" && _skipDumps))
            {
                return false;    // positions, and what Run compares itself
            }

            if (fields is null)
            {
                return true;
            }

            var chosen = false;
            foreach (var field in fields)
            {
                if (IsSameOrBelow(name, field))
                {
                    _unusedFields.Remove(field);
                    chosen = true;
                }
                else if (IsSameOrBelow(field, name))
                {
                    chosen = true;    // the chosen field is further inside
                }
            }

            return chosen;
        }

        private static bool IsSameOrBelow(string name, string parent) =>
            name.StartsWith(parent, StringComparison.Ordinal) && (name.Length == parent.Length || name[parent.Length] == '.');

        private bool SameObject(string reference, string actual)
        {
            var isNew = _actualIds.TryAdd(reference, actual);
            return isNew
                ? _referenceIds.TryAdd(actual, reference)
                : _actualIds[reference] == actual;
        }

        private FrameLogDifference Difference(string path, string reference, string actual) =>
            new(_draw, path, reference, actual, _notCompared);

        private void AddNotCompared(string name, string reference, string actual, string? path = null)
        {
            if (!_notCompared.Contains(name))
            {
                _notCompared.Add(name);
            }

            _firstAbsent ??= Difference(path ?? name, reference, actual);
        }
    }

    private static JsonDocument Parse(string json, string which)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException error)
        {
            throw new FormatException($"{which}の記録を読めません（{error.Message}）。", error);
        }
    }

    private static List<JsonElement> Events(JsonDocument log, string which)
    {
        if (log.RootElement.ValueKind == JsonValueKind.Object
            && log.RootElement.TryGetProperty("events", out var events)
            && events.ValueKind == JsonValueKind.Array)
        {
            var list = events.EnumerateArray().ToList();
            if (list.TrueForAll(e => e.ValueKind == JsonValueKind.Object
                && e.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String))
            {
                return list;
            }
        }

        throw new FormatException($"{which}の記録は frame.json の形ではありません。");
    }

    private static bool HasDumps(JsonDocument log) =>
        log.RootElement.TryGetProperty("dumps", out var dumps) && dumps.ValueKind == JsonValueKind.Array && dumps.GetArrayLength() > 0;

    private static string Kind(JsonElement e) => e.GetProperty("kind").GetString()!;

    private static string KindAt(List<JsonElement> events, int index) => index < events.Count ? Kind(events[index]) : Absent;

    private static string Show(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();

    // The recorder writes floats with a point or exponent; a writer that shortens 1.0 to 1 is still compared as a float.
    private static bool SameNumber(string reference, string actual)
    {
        if (IsWhole(reference) && IsWhole(actual))
        {
            return reference == actual;
        }

        var a = double.Parse(reference, CultureInfo.InvariantCulture);
        var b = double.Parse(actual, CultureInfo.InvariantCulture);
        return Math.Abs(a - b) <= Tolerance * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));
    }

    private static bool IsWhole(string number) => number.AsSpan().IndexOfAny(".eE") < 0;
}
