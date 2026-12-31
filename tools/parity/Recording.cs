using System.Text.Json;

/// testdata/reference/scene2/run1: what MMD drew (on DXVK).
sealed class Recording(string folder)
{
    public readonly string Folder = folder;
    readonly JsonDocument _json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "frame.json")));
    public JsonElement[] Events => _events ??= [.. _json.RootElement.GetProperty("events").EnumerateArray()];
    JsonElement[] _events;
    List<(string File, int Before, int Id)> _dumps;
    List<(string File, int Before, int Id)> Dumps => _dumps ??= [.. _json.RootElement.GetProperty("dumps").EnumerateArray().Select(d => (d.GetProperty("file").GetString(), d.GetProperty("beforeEvent").GetInt32(), d.GetProperty("target").GetProperty("id").GetInt32()))];
    readonly Dictionary<string, Tex> _files = [];

    public Tex Load(string file)
    {
        if (_files.TryGetValue(file, out var t)) return t;
        var b = File.ReadAllBytes(Path.Combine(Folder, file));
        int I(int at) => BitConverter.ToInt32(b, at);
        if (System.Text.Encoding.ASCII.GetString(b, 0, 4) != "MRT1" || I(16) != I(8) * Tex.Bytes(I(4)) || b.Length != 20 + I(16) * I(12)) throw new Exception("bad dump " + file);
        return _files[file] = new Tex(I(8), I(12), I(4), 1, b[20..]);
    }
    /// What a texture held when event e ran: the last dump made before it, if nothing wrote to it in between.
    public (Tex Tex, string File) Before(int id, int e)
    {
        var d = Dumps.Where(d => d.Id == id && d.Before <= e).OrderBy(d => d.Before).LastOrDefault();
        if (d.File is null) return default;
        for (var i = d.Before; i < e; i++) if (Writes(Events[i], id)) return default;
        return (Load(d.File), d.File);
    }
    /// What it held after event e (the first later dump, if nothing else wrote to it in between).
    public (Tex Tex, string File) After(int id, int e, bool others = false)
    {
        var d = Dumps.Where(d => d.Id == id && d.Before > e).OrderBy(d => d.Before).FirstOrDefault();
        if (d.File is null) return default;
        if (!others) for (var i = e + 1; i < d.Before; i++) if (Writes(Events[i], id)) return default;
        return (Load(d.File), d.File);
    }
    static bool Writes(JsonElement e, int id) => e.TryGetProperty("renderTargets", out var t) && e.GetProperty("kind").GetString() is "Draw" or "Clear" && Ids(e).Contains(id);
    public static int[] Ids(JsonElement e) => [.. e.GetProperty("renderTargets").EnumerateArray().Where(t => t.ValueKind == JsonValueKind.Object).Select(t => t.GetProperty("id").GetInt32())];
    public static float[] Floats(JsonElement e) => [.. e.EnumerateArray().SelectMany(x => x.ValueKind == JsonValueKind.Array ? x.EnumerateArray() : Enumerable.Repeat(x, 1)).Select(x => x.ValueKind == JsonValueKind.String ? float.Parse(x.GetString(), System.Globalization.CultureInfo.InvariantCulture) : x.GetSingle())];
}
