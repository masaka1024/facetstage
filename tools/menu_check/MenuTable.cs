using System.Text;
using System.Windows.Forms;
using FacetStage.Edit;
using FacetStage.Viewer;

namespace FacetStage.MenuCheck;

/// <summary>One item of a menu, as the window itself has it.</summary>
/// <param name="Path">The menus that it stands in, without the letters for the keyboard.</param>
/// <param name="Name">In Japanese, with the letter, as MMD has it.</param>
/// <param name="Command">Null in the window for effects, which has its own.</param>
/// <param name="Reason">Why it is not made, or cannot be switched; else empty.</param>
internal sealed record MenuEntry(string Path, string Name, string English, Command? Command, bool Works, string Reason)
{
    /// <summary>False for what only this program has.</summary>
    public bool IsOfMmd => Command is not (Viewer.Command.Bake or Viewer.Command.ChooseMmd or Viewer.Command.PlaybackOnly);
}

/// <summary>All items of all menus, and whether each works. Read from the window that the user has, so that none can be forgotten; the tests hold it against the file and against the menus of MMD.</summary>
internal static class MenuTable
{
    public const string File = "メニューの点検表.md";

    /// <summary>What a finished program does not say of an item.</summary>
    public static readonly string[] Unfinished = ["まだ使え", "段階5", "これから作", "cannot be used yet"];

    /// <summary>In the window for effects MME has two more, which this program does not show at all. The only ones that are written by hand; the tests hold them against the recording.</summary>
    private static readonly (string Name, string Reason)[] NotShown =
    [
        ("エフェクトを逆アセンブル(&D)", "項目を出していません。古いDirect3D 9の命令を読む物で、FacetStageは使いません。"),
        ("デバイス検証をスキップ(&S)", "項目を出していません。Direct3D 9の検査を省く物で、FacetStageにはその検査がありません。"),
    ];

    /// <summary>On the thread of the window. It does not have to be shown.</summary>
    public static MenuEntry[] Of(MainForm form) =>
    [
        .. form.Menu.Items.OfType<ToolStripMenuItem>().SelectMany(menu => Under(menu, Plain(TextIn(menu)), form.Commands)),
        .. OfEffects(EffectForm.FileItems, () => Texts.EffectFileMenu), .. OfEffects(EffectForm.EditItems, () => Texts.EffectEditMenu),
        .. NotShown.Select(item => new MenuEntry($"{Texts.EffectsTitle}の窓 ＞ ツール", item.Name, "", null, false, item.Reason)),
    ];

    public static string Write(IReadOnlyList<MenuEntry> entries)
    {
        var text = new StringBuilder($"""
            # メニューの点検表

            FacetStageのメニューの全項目を、1つずつ「動く」と「作らない」に分けた表です。次の命令が、窓のメニューそのものから作ります（窓は出ません）。手で書いているのは、FacetStageの窓に出していない2項目（最後の表）だけです。

                dotnet run --project tools\menu_check -c Release -- tools\menu_check\{File}

            この表が今のプログラムと同じこと、理由のない灰色の項目がないこと、本体のメニューがMMDの記録と、エフェクトの割り当ての窓のメニューがMMEの記録と、名前も並びも同じことは、テスト（`MenuCheckTests`）が見ます。
            「動く」は、項目に働きが付いていることです（いつもオンの「割当ファイル自動保存」は、付いていなくても「動く」とします）。働きの中身は、それぞれのテストが見ます。作品がない時など、その時にできない項目は、「動く」でも灰色になります。

            - MMDとMMEの項目: {Numbers(entries.Where(entry => entry.IsOfMmd))}
            - FacetStageだけの項目: {Numbers(entries.Where(entry => !entry.IsOfMmd))}

            """);
        foreach (var menu in entries.GroupBy(entry => entry.Path))
        {
            text.Append($"\n## {menu.Key}\n\n| 項目 | 英語の画面 | 段階5の終わり |\n|---|---|---|\n");
            foreach (var entry in menu)
            {
                text.Append($"| {entry.Name} | {(entry.English.Length > 0 ? entry.English : "－")} | {(entry.Works ? "動く" : "作らない")}{(entry.IsOfMmd ? "" : "。FacetStageだけの項目です。")}{(entry.Reason.Length > 0 ? $"。{entry.Reason}" : "")} |\n");
            }
        }

        return text.ToString().ReplaceLineEndings("\n");
    }

    private static string Numbers(IEnumerable<MenuEntry> entries) => $"{entries.Count()}（動く {entries.Count(entry => entry.Works)}、作らない {entries.Count(entry => !entry.Works)}）";

    private static IEnumerable<MenuEntry> Under(ToolStripMenuItem menu, string path, CommandTable commands) => menu.DropDownItems.OfType<ToolStripMenuItem>().SelectMany(item =>
    {
        if (item.Tag is not Command command)
        {
            return Under(item, $"{path} ＞ {Plain(TextIn(item))}", commands);
        }

        var name = Speech.In(Language.Japanese, () => Texts.NameOf(command));
        var works = commands.IsAttached(command);

        // It has no work of its own: what it switches is always so.
        var isAlways = command == Command.SaveAssignment;
        return [new MenuEntry(path, name, Speech.In(Language.English, () => Texts.NameOf(command)), command, works || isAlways, works ? "" : Speech.In(Language.Japanese, () => Texts.NotYet(command)))];
    });

    private static IEnumerable<MenuEntry> OfEffects(EffectAction?[] actions, Func<string> menu) => actions.OfType<EffectAction>().Select(action => new MenuEntry(
        Speech.In(Language.Japanese, () => $"{Texts.EffectsTitle}の窓 ＞ {Plain(menu())}"), Speech.In(Language.Japanese, () => EffectForm.TextOf(action)), Speech.In(Language.English, () => EffectForm.TextOf(action)),
        null, EffectForm.HasWork(action), ""));

    /// <summary>As the item shows it, which is in the language of the window.</summary>
    private static string TextIn(ToolStripMenuItem menu) => menu.Text!;

    private static string Plain(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s*\(&.\)", "");
}
