using FacetStage.Fx;

namespace FacetStage.Render;

/// <summary>
/// Shared textures that are loaded from files: "shared texture N;" in one effect means the one another effect declares with
/// a ResourceName.
/// </summary>
internal static class SharedFiles
{
    public static void Connect(IEnumerable<EffectInstance> instances)
    {
        var declarations = instances.SelectMany(instance => instance.Program.Fx.Params.Where(IsFile).Select(parameter => (Instance: instance, Parameter: parameter)));

        // Of the semantics MME knows for such textures only this one counts.
        foreach (var group in declarations.GroupBy(entry => (entry.Parameter.Name, EffectProgram.Is(entry.Parameter, "ANIMATEDTEXTURE"))))
        {
            var (best, chosen) = group.FirstOrDefault(entry => EffectInstance.FileOf(entry.Instance.Program, entry.Parameter) is not null);
            if (best is null)
            {
                group.First().Instance.Program.Warn($"共有テクスチャ「{group.Key.Name}」の中身を決めているエフェクトがありません。テクスチャなしとして描きます。");
                continue;
            }

            var file = EffectInstance.FileOf(best.Program, chosen);
            foreach (var (instance, parameter) in group)
            {
                instance.Files[parameter.Name] = (best.Program, chosen);
                if (EffectInstance.FileOf(instance.Program, parameter) is { } own && own != file)
                {
                    instance.Program.Warn($"共有テクスチャ「{parameter.Name}」のファイルが「{best.Program.Name}」と違います。先に読んだ方に合わせます。");
                }
            }
        }
    }

    private static bool IsFile(FxParam parameter) =>
        parameter.Shared && parameter.Type.StartsWith("texture", StringComparison.OrdinalIgnoreCase) && !EffectTarget.IsTarget(parameter)
        && !parameter.Semantic.StartsWith("MATERIAL", StringComparison.OrdinalIgnoreCase);
}
