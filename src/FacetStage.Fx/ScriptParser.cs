namespace FacetStage.Fx;

public enum ScriptOp
{
    /// <summary>Not a command of MME, or one it ignores as well; the argument is the whole text.</summary>
    Unknown,
    RenderColorTarget, RenderDepthStencilTarget, ClearSetColor, ClearSetDepth,

    /// <summary>Not in MME's reference, but ray-mmd uses it.</summary>
    ClearSetStencil,
    Clear, ScriptExternal, Pass, LoopByCount, LoopEnd, LoopGetIndex, Draw,
}

/// <param name="Argument">What is behind the equals sign; may be empty.</param>
/// <param name="Index">For RenderColorTarget: 0 to 3.</param>
public sealed record ScriptCommand(ScriptOp Op, string Argument, int Index = 0);

/// <summary>Reads the annotation Script of a technique or pass.</summary>
public static class ScriptParser
{
    private static readonly Dictionary<string, (ScriptOp Op, int Index)> Commands = Create();

    /// <summary>"Command=argument;" one after the other. Letter case and blanks around the parts do not matter.</summary>
    public static ScriptCommand[] Parse(string script)
    {
        var result = new List<ScriptCommand>();
        foreach (var text in script.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = text.Split('=', 2, StringSplitOptions.TrimEntries);
            result.Add(Commands.TryGetValue(parts[0], out var command)
                ? new ScriptCommand(command.Op, parts.Length > 1 ? parts[1] : "", command.Index)
                : new ScriptCommand(ScriptOp.Unknown, text));
        }

        return [.. result];
    }

    private static Dictionary<string, (ScriptOp Op, int Index)> Create()
    {
        var commands = new Dictionary<string, (ScriptOp Op, int Index)>(StringComparer.OrdinalIgnoreCase);
        foreach (var op in Enum.GetValues<ScriptOp>().Where(op => op != ScriptOp.Unknown))
        {
            commands.Add(op.ToString(), (op, 0));
        }

        for (var i = 0; i < 4; i++)
        {
            commands.Add($"{ScriptOp.RenderColorTarget}{i}", (ScriptOp.RenderColorTarget, i));
        }

        return commands;
    }
}
