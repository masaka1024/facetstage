using System.Globalization;
using System.Text.Json.Nodes;
using FacetStage.Fx;
using FacetStage.Render;

namespace FacetStage.Tests;

/// <summary>
/// Compares the log of a frame with one recorded from MMD in everything that decides about the picture: states, targets,
/// textures, geometry and the constants the shaders use. Stricter than FrameLogCompare, which knows neither the shaders nor
/// what small numbers mean: floats must agree to 1e-4 of their size, and NaN only with NaN.
/// </summary>
internal sealed class RecordedFrame
{
    private const double Tolerance = 1e-4;

    /// <summary>States of the D3D9 fixed functions. No shader sees them, so the log does not have them.</summary>
    private static readonly string[] FixedFunctionStates = ["AMBIENT", "FOGENABLE", "LIGHTING", "SPECULARENABLE", "TEXTUREFACTOR"];

    /// <summary>
    /// What is different and right. Every entry gives the exact values of both sides, so that any other difference in the same
    /// field is still found.
    /// </summary>
    private static readonly Accepted[] AcceptedDifferences =
    [
        // The pictures were saved from a window; the part with the scene starts at (401, 25). Post effects draw here to a screen
        // with one sample, as they cover whole pixels. FXAA reads a texture, not the screen.
        new("the screen is the window of MMD", (frame, found) => frame.DrawsToScreen(found.Event) && (found.Field, found.Reference, found.Actual) is
            ("viewport.x", "401", "0") or ("viewport.y", "25", "0")
            or ("renderTargets[0].width", "2048", "1280") or ("renderTargets[0].height", "1152", "720") or ("renderTargets[0].multisample", "8", "0")
            or ("depthStencil.multisample", "8", "0")),

        // The depth buffer of the window is also what MMD draws antialiased objects with, whatever their target is.
        new("the depth buffer of the screen has its size", (frame, found) => frame.HasScreenDepth(found.Event)
            && (found.Field, found.Reference, found.Actual) is ("depthStencil.width", "2048", "1280") or ("depthStencil.height", "1152", "720")),

        // MMD loads them as A8R8G8B8, X8R8G8B8 or L8, the loader here gives A8B8G8R8. A shader reads the same from all.
        new("format of pictures from files", (frame, found) => frame.IsFile(found, "format") && (found.Reference, found.Actual) is ("21" or "22" or "50", "32")),

        // D3D9 counts one level for a texture whose smaller ones it makes itself (D3DUSAGE_AUTOGENMIPMAP).
        new("levels that D3D9 does not count", (frame, found) => IsTexture(found, "levels") && found.Reference == "1"
            && found.Actual == $"{frame.AllLevels(found)}"),

        // Means nothing for a flat texture.
        new("ADDRESSW of model textures", (_, found) => found.Field.StartsWith("textures[0]", StringComparison.Ordinal)
            && IsTexture(found, "sampler.ADDRESSW") && (found.Reference, found.Actual) == ("3", "1")),

        // DX12 does not allow what this pass of ray-mmd does.
        new("SSSSBlurY reads a copy of its own target", (frame, found) =>
            found is { Place: "ray.fx/SSSSBlurY", Field: "textures[3].id" } && frame.ReadsCopyOfTarget(found.Event, 3)),

        // White is white: for a material without a toon, or without shadows from others.
        new("size of the white texture", (frame, found) => found.Place == "standard.fx/Draw" && (found.Field, found.Reference, found.Actual) is
            ("textures[0].width" or "textures[3].width", "32", "1") or ("textures[0].height" or "textures[3].height", "32", "1")),

        // The recorder does not know the number of an accessory, and MMD draws it in parts, each with its own vertices.
        new("an accessory is drawn in parts", (frame, found) => frame.IsAccessory(found.Event) && (found.Field == "object" ? found.Reference == "-1"
            : found.Field == "vertexCount" && int.TryParse(found.Reference, out var part) && int.TryParse(found.Actual, out var all) && part <= all)),

        // The clouds move with the time since the program was started, also in a scene that stands still.
        new("the time of the clouds", (_, found) => found.Place == "Time of day.fx/DrawScattering" && (found.Field, found.Reference, found.Actual) is
            ("psConstants[23].x", "807.64246", "0" or "0.0") or ("psConstants[23].y", "-1841.55", "-0" or "-0.0" or "0")
            or ("psConstants[24].x", "403.82123", "0" or "0.0") or ("psConstants[24].y", "-920.775", "-0" or "-0.0" or "0")),
    ];

    private static readonly string[] SurfaceFields = ["format", "width", "height", "multisample"];

    private readonly JsonArray _reference;
    private readonly int _screenDepth;
    private readonly HashSet<int> _targets;
    private readonly Dictionary<int, int> _ids = [];
    private readonly Dictionary<int, int> _referenceIds = [];

    public RecordedFrame(string recording, FrameLog log)
    {
        var events = JsonNode.Parse(recording)!["events"]!.AsArray();

        // MMD draws its own handles after everything, in the only way that no model or effect uses.
        var own = events.Where(entry => Text(entry!, "kind") is "Draw" or "Clear").ToList();
        while (Text(own[^1]!, "kind") == "Draw" && Text(own[^1]!, "call") == "DrawPrimitive")
        {
            own.RemoveAt(own.Count - 1);
        }

        _reference = new JsonArray([.. own.Select(entry => entry!.DeepClone())]);
        Actual = JsonNode.Parse(log.ToJson())!["events"]!.AsArray();
        Draws = [.. log.Events.Select(entry => entry as LogDraw)];
        _targets = [.. Actual.SelectMany(entry => entry!["renderTargets"]!.AsArray()).Where(target => target is not null).Select(target => Id(target!))];

        // Effects may also use a depth buffer of their own with the screen; it has one sample.
        _screenDepth = _reference.Where(entry => IsScreen(entry!["renderTargets"]![0]) && Number(entry["depthStencil"]?["multisample"] ?? 0) > 1)
            .Select(entry => Id(entry!["depthStencil"]!)).Distinct().Single();
        for (var i = 0; i < Math.Min(_reference.Count, Actual.Count); i++)
        {
            foreach (var (_, first, second) in Objects(i))
            {
                if (first is not null && second is not null)
                {
                    _ids.TryAdd(Key(i, first), Id(second));
                    _referenceIds.TryAdd(Id(second), Key(i, first));
                }
            }
        }
    }

    /// <param name="Event">Index in the log.</param>
    /// <param name="Place">Effect and pass, or "Clear".</param>
    /// <param name="Field">As in frame.json; for constants the register and the component, such as "psConstants[3].x".</param>
    public sealed record Difference(int Event, string Place, string Field, string Reference, string Actual);

    private sealed record Accepted(string Name, Func<RecordedFrame, Difference, bool> Fits);

    /// <summary>The names of all differences that are accepted.</summary>
    public static IEnumerable<string> AcceptedNames => AcceptedDifferences.Select(entry => entry.Name);

    /// <summary>The name under which a difference is accepted, or null.</summary>
    public string? NameOf(Difference found) => Array.Find(AcceptedDifferences, entry => entry.Fits(this, found))?.Name;

    /// <summary>The events of the log, to be damaged by the test of the comparison.</summary>
    public JsonArray Actual { get; }

    /// <summary>For each event the draw it is, if it is one.</summary>
    public LogDraw?[] Draws { get; }

    public List<Difference> Compare()
    {
        var result = new List<Difference>();
        if (_reference.Count != Actual.Count)
        {
            result.Add(new Difference(Math.Min(_reference.Count, Actual.Count), "", "count", $"{_reference.Count}", $"{Actual.Count}"));
        }

        for (var i = 0; i < Math.Min(_reference.Count, Actual.Count); i++)
        {
            result.AddRange(Compare(i));
        }

        return result;
    }

    public List<Difference> Compare(int index)
    {
        var (reference, actual) = (_reference[index]!, Actual[index]!);
        var result = new List<Difference>();
        var place = actual["pass"] is null ? "Clear" : $"{Text(actual, "effect")}/{Text(actual, "pass")}";
        if (Text(reference, "kind") != Text(actual, "kind"))
        {
            Report("kind", Text(reference, "kind"), Text(actual, "kind"));
            return result;
        }

        foreach (var name in (string[])["x", "y", "width", "height", "minZ", "maxZ"])
        {
            Value($"viewport.{name}", reference["viewport"]![name], actual["viewport"]![name]);
        }

        foreach (var (field, first, second) in Objects(index))
        {
            Surface(field, first, second);
        }

        if (Text(reference, "kind") == "Clear")
        {
            foreach (var name in (string[])["flags", "color", "z", "stencil"])
            {
                Value(name, reference[name], actual[name]);
            }

            return result;
        }

        foreach (var name in (string[])["call", "object", "material", "technic", "primitiveType", "primitiveCount", "vertexCount", "startIndex"])
        {
            Value(name, reference[name], actual[name]);
        }

        var (knownStates, givenStates) = (reference["states"]!.AsObject(), actual["states"]!.AsObject());
        foreach (var name in knownStates.Select(entry => entry.Key).Union(givenStates.Select(entry => entry.Key)).Except(FixedFunctionStates))
        {
            Value($"states.{name}", knownStates[name], givenStates[name]);
        }

        foreach (var field in (string[])["vsConstants", "psConstants"])
        {
            var (first, second) = (reference[field]!.AsArray(), actual[field]!.AsArray());
            foreach (var (known, given) in Constants(index, field).Where(pair => pair.Reference / 4 < first.Count))
            {
                Value($"{field}[{given / 4}].{"xyzw"[given % 4]}", first[known / 4]![known % 4], given / 4 < second.Count ? second[given / 4]![given % 4] : null);
            }
        }

        return result;

        void Report(string field, string first, string second) => result.Add(new Difference(index, place, field, first, second));

        void Value(string field, JsonNode? first, JsonNode? second)
        {
            if (first is null || second is null || !IsSame(first, second))
            {
                Report(field, Show(first), Show(second));
            }
        }

        void Surface(string field, JsonNode? first, JsonNode? second)
        {
            if (first is null || second is null)
            {
                if (first is not null || second is not null)
                {
                    Report(field, Show(first), Show(second));
                }

                return;
            }

            // The numbers differ, but have to mean the same textures all the time, in both directions.
            var key = Key(index, first);
            var expected = _ids.GetValueOrDefault(key, -1);
            if (expected != Id(second) || _referenceIds.GetValueOrDefault(Id(second), 0) != key)
            {
                Report($"{field}.id", $"{Id(first)}, here {expected}", $"{Id(second)}");
            }

            foreach (var name in field.StartsWith('t') ? ["format", "width", "height", "levels"] : SurfaceFields)
            {
                Value($"{field}.{name}", first[name], second[name]);
            }

            if (first["sampler"] is JsonObject sampler)
            {
                foreach (var name in sampler.Select(entry => entry.Key).Union(second["sampler"]!.AsObject().Select(entry => entry.Key)))
                {
                    Value($"{field}.sampler.{name}", sampler[name], second["sampler"]![name]);
                }
            }
        }
    }

    /// <summary>
    /// The floats of a shader that are compared, counted in numbers, and where MMD has them. An effect has the same places in
    /// MMD. standard.fx is another program than MMD's own shaders: what both have as it is stands elsewhere there, and the rest
    /// (colours that are multiplied before) shows only in the picture.
    /// </summary>
    public IEnumerable<(int Reference, int Actual)> Constants(int index, string field)
    {
        var draw = Draws[index]!;
        var layout = field[0] == 'v' ? draw.Shaders.VsConstants : draw.Shaders.PsConstants;
        if (draw.Effect != "standard.fx")
        {
            return Used(layout).Select(offset => (offset, offset));
        }

        // The recorded ground shadow has no shader, and without self shadow nothing has.
        return _reference[index]!["vertexShader"] is null ? [] : layout.Entries.SelectMany(entry => entry.Places.Where(place => place.Set == RegisterSet.Float && !place.IsInput)
            .SelectMany(place => place.Offsets).Where(offset => offset >= 0).Select(offset => (Start: OwnShaderPlace(draw, layout, field, entry.Name), Offset: offset, First: entry.Places.Where(place => !place.IsInput).SelectMany(place => place.Offsets).Where(at => at >= 0).Min())))
            .Where(at => at.Start >= 0).Select(at => (at.Start + at.Offset - at.First, at.Offset));
    }

    /// <summary>Where the shaders of MMD itself have a parameter of standard.fx, from the recordings; -1 for nowhere.</summary>
    private static int OwnShaderPlace(LogDraw draw, ConstantLayout layout, string field, string name)
    {
        var isTextured = draw.Textures.Any(texture => texture.Register == 1);
        var hasSphere = draw.Textures.Any(texture => texture.Register == 2);
        var light = (isTextured, hasSphere) switch { (true, true) => 6, (false, false) => 5, _ => 4 };
        return name switch
        {
            "LightWorldViewProjMatrix" => 0,
            "WorldViewProjMatrix" => layout.Find("LightWorldViewProjMatrix") is null ? 0 : 4 * 4,
            "CameraPosition" => (hasSphere ? 10 : 8) * 4,
            "LightDirection" when field == "psConstants" => light * 4,
            "SpecularPower" when field == "psConstants" => ((light + 1) * 4) + 3,
            "ToonColor" when isTextured => (light - 1) * 4,
            _ => -1,
        };
    }

    /// <summary>
    /// The floats a shader reads, counted in numbers: from parameters, and those its preshader calculates. The rest of a
    /// recording is what earlier draws left in the registers.
    /// </summary>
    public static SortedSet<int> Used(ConstantLayout layout)
    {
        const float untouched = 12345.5f;
        var result = new SortedSet<int>(layout.Entries.SelectMany(entry => entry.Places)
            .Where(place => place.Set == RegisterSet.Float && !place.IsInput).SelectMany(place => place.Offsets).Where(offset => offset >= 0));
        if (layout.Preshader is { } preshader)
        {
            var floats = Enumerable.Repeat(untouched, preshader.FloatRegisters * 4).ToArray();
            preshader.Run(new float[preshader.InputRegisters * 4], floats, new bool[Math.Max(preshader.BoolRegisters, 1)]);
            result.UnionWith(Enumerable.Range(0, floats.Length).Where(i => floats[i] != untouched));
        }

        return result;
    }

    /// <summary>Where MMD itself has the texture that is in a register of standard.fx, from the recordings.</summary>
    private int Slot(int index, int register)
    {
        if (Draws[index] is not { Effect: "standard.fx" } draw)
        {
            return register;
        }

        var isTextured = draw.Textures.Any(texture => texture.Register == 1);
        return register switch
        {
            1 when IsAccessory(index) => 0,
            2 when !isTextured => 1,
            3 when !IsAccessory(index) => 0,
            _ => register,
        };
    }

    /// <summary>Everything that has an "id". A texture slot counts only if the shader has it: others keep what was set before.</summary>
    private IEnumerable<(string Field, JsonNode? Reference, JsonNode? Actual)> Objects(int index)
    {
        var (reference, actual) = (_reference[index]!, Actual[index]!);
        for (var i = 0; i < 4; i++)
        {
            yield return ($"renderTargets[{i}]", reference["renderTargets"]![i], actual["renderTargets"]![i]);
        }

        yield return ("depthStencil", reference["depthStencil"], actual["depthStencil"]);
        if (Draws[index] is { } draw && reference["textures"] is { } textures)
        {
            foreach (var (register, _, _) in draw.Textures)
            {
                yield return ($"textures[{register}]", textures[Slot(index, register)], actual["textures"]![register]);
            }
        }
    }

    private static bool IsSame(JsonNode first, JsonNode second)
    {
        if (first.GetValueKind() == System.Text.Json.JsonValueKind.Number && second.GetValueKind() == System.Text.Json.JsonValueKind.Number)
        {
            var (a, b) = (Number(first), Number(second));
            var isWhole = first.ToJsonString().AsSpan().IndexOfAny(".eE") < 0 && second.ToJsonString().AsSpan().IndexOfAny(".eE") < 0;
            return isWhole ? a == b : Math.Abs(a - b) <= Tolerance * Math.Max(Math.Abs(a), Math.Abs(b));
        }

        // Also the names of what is no number: "NaN", "Infinity".
        return first.ToJsonString() == second.ToJsonString();
    }

    private static double Number(JsonNode node) => double.Parse(node.ToJsonString(), CultureInfo.InvariantCulture);

    private bool DrawsToScreen(int index) => IsScreen(_reference[index]!["renderTargets"]![0]);

    private bool HasScreenDepth(int index) => _reference[index]!["depthStencil"] is { } depth && Id(depth) == _screenDepth;

    private static bool IsTexture(Difference found, string field) => found.Field.StartsWith("textures[", StringComparison.Ordinal) && found.Field.EndsWith($"].{field}", StringComparison.Ordinal);

    /// <summary>A texture that nothing here draws to.</summary>
    private bool IsFile(Difference found, string field) => IsTexture(found, field)
        && Actual[found.Event]!["textures"]![found.Field["textures[".Length] - '0'] is { } texture && !_targets.Contains(Id(texture));

    private bool IsAccessory(int index) => Draws[index] is { Effect: "standard.fx", Technic: 1 } && Number(_reference[index]!["object"]!) == -1;

    /// <summary>The number of levels down to 1x1 of the texture that a difference is about.</summary>
    private int AllLevels(Difference found)
    {
        var texture = _reference[found.Event]!["textures"]![Slot(found.Event, found.Field["textures[".Length] - '0')]!;
        return System.Numerics.BitOperations.Log2(Math.Max(texture["width"]!.GetValue<uint>(), texture["height"]!.GetValue<uint>())) + 1;
    }

    /// <summary>MMD reads its first target; the log has a texture there that exists for this one draw.</summary>
    private bool ReadsCopyOfTarget(int index, int register)
    {
        var (reference, copy) = (_reference[index]!, Id(Actual[index]!["textures"]![register]!));
        return Id(reference["textures"]![register]!) == Id(reference["renderTargets"]![0]!)
            && Enumerable.Range(0, Actual.Count).SelectMany(Objects).Count(entry => entry.Actual is not null && Id(entry.Actual) == copy) == 1;
    }

    /// <summary>
    /// The number of a texture in the recording. The depth buffer of the screen counts as two: here antialiased objects have
    /// one of their own.
    /// </summary>
    private int Key(int index, JsonNode surface) => Id(surface) == _screenDepth && DrawsToScreen(index) ? -Id(surface) - 1 : Id(surface);

    private static bool IsScreen(JsonNode? target) => target?["backBuffer"]?.GetValue<bool>() == true;

    private static int Id(JsonNode node) => node["id"]!.GetValue<int>();

    private static string Text(JsonNode node, string field) => node[field]!.GetValue<string>();

    private static string Show(JsonNode? node) =>
        node is JsonObject && node["id"] is not null ? $"{node["format"]} {node["width"]}x{node["height"]}" : node?.ToJsonString() ?? "null";
}
