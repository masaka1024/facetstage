using System.Text;

namespace FacetStage.Motions;

/// <summary>
/// The file in which MME keeps the assignments of effects of a project. Objects are numbered through accessories and models.
/// MME writes paths below MMD's folder relative to it.
/// </summary>
internal sealed class Emm
{
    private readonly string _root;
    private readonly List<(string Id, string Path)> _objects = [];
    private readonly Dictionary<string, string?> _main = [];
    private readonly StringBuilder _offscreen = new();

    public Emm(string mmdFolder, Project project)
    {
        _root = Path.TrimEndingDirectorySeparator(mmdFolder) + Path.DirectorySeparatorChar;
        _objects.AddRange(project.Accessories.Select((a, i) => ($"Acs{i + 1}", a.Path)));
        _objects.AddRange(project.Models.Select((m, i) => ($"Pmd{project.Accessories.Count + i + 1}", m.Path)));
    }

    /// <param name="effect">Null for an object that is not drawn on the screen.</param>
    public void Main(string path, string? effect) => _main[Id(path)] = effect;

    /// <summary>All objects that are not named are hidden in this target, and the others are shown, also when the target hides them by itself.</summary>
    public void Offscreen(string target, string owner, params (string Path, string Effect)[] effects) => Offscreen(target, owner, effects, []);

    /// <param name="parts">Effects of single materials, counted from 0; the others have the one of their object.</param>
    public void Offscreen(string target, string owner, (string Path, string Effect)[] effects, (string Path, int Material, string Effect)[] parts)
    {
        _offscreen.Append($"\r\n[Effect@{target}]\r\nOwner = {Id(owner)}\r\n");
        foreach (var (id, path) in _objects)
        {
            var effect = effects.FirstOrDefault(e => e.Path == path).Effect;
            _offscreen.Append(effect is not null ? $"{id} = {Short(effect)}\r\n{id}.show = true\r\n"
                : path == owner ? $"{id}.show = false\r\n"
                : $"{id} = none\r\n{id}.show = false\r\n");
            foreach (var part in parts.Where(p => p.Path == path).OrderBy(p => p.Material))
            {
                _offscreen.Append($"{id}[{part.Material}] = {Short(part.Effect)}\r\n");
            }
        }
    }

    public override string ToString()
    {
        var text = new StringBuilder("[Info]\r\nVersion = 3\r\n\r\n[Object]\r\n");
        foreach (var (id, path) in _objects)
        {
            text.Append($"{id} = {Short(path)}\r\n");
        }

        text.Append("\r\n[Effect]\r\nDefault = none\r\n");
        foreach (var (id, _) in _objects.Where(o => _main.ContainsKey(o.Id)))
        {
            text.Append(_main[id] is { } effect ? $"{id} = {Short(effect)}\r\n" : $"{id} = none\r\n{id}.show = false\r\n");
        }

        return text.Append(_offscreen).Append("\r\n").ToString();
    }

    private string Id(string path) => _objects.First(o => o.Path == path).Id;

    private string Short(string path) => path.StartsWith(_root, StringComparison.OrdinalIgnoreCase) ? path[_root.Length..] : path;
}
