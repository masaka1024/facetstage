using System.Reflection;
using System.Text.RegularExpressions;
using FacetStage.Edit;
using FacetStage.MenuCheck;
using FacetStage.Viewer;

namespace FacetStage.Tests;

/// <summary>使い方.md: what it says of the screen is what the screen says.</summary>
[Collection(GpuCollection.Name)]
public sealed partial class HowToUseTests(GpuFixture gpu) : IDisposable
{
    /// <summary>In 「」 or bold, but not words of FacetStage's screen: what MMD says, an edition of Windows, emphasis, what Windows says, and in the English part the item that only the Japanese screen has.</summary>
    private static readonly string[] Others = ["", "どこにあるか", "N", "モデル構造がpmm保存時のものと異なります", "bold", "English Mode",
        "すべて展開", "WindowsによってPCが保護されました", "詳細情報", "実行", "アプリケーション", "VPVP", "Windowsの警告が出たとき"];

    private readonly TempFolder _folder = new();

    private static string Guide => File.ReadAllText(Path.Combine(TestPaths.Scenes, "..", "使い方.md")).ReplaceLineEndings("\n");

    private static (string Japanese, string English) Parts => Guide.Split("\n# How to use FacetStage\n") is [var japanese, var english] ? (japanese, english) : throw new InvalidOperationException("Not in two languages.");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void HowToUse_NamesWhatIsOnTheScreen()
    {
        var entries = Entries();
        Check(Language.Japanese, JapaneseName().Matches(Parts.Japanese), entry => entry.Name);

        // Whole sentences in bold are emphasis, and end with a stop inside; so does what the window for the folder says.
        Check(Language.English, EnglishName().Matches(Parts.English), entry => entry.English);

        void Check(Language language, IEnumerable<Match> names, Func<MenuEntry, string> nameOf)
        {
            var known = Speech.In(language, () => Screen().Concat(entries.Select(nameOf)).Concat(entries.SelectMany(entry => entry.Path.Split(" ＞ "))).Select(Plain).ToHashSet());
            var used = names.Select(match => match.Groups[1].Value).Where(name => !(Others.Contains(name) && !(language == Language.Japanese && name == "English Mode")) && !(language == Language.English && name.Contains(' ') && name.EndsWith('.') && !known.Contains(name))).Distinct().ToArray();
            Assert.True(used.Length > 25, $"{used.Length}");
            Assert.Equal("", string.Join(", ", used.Where(name => !known.Contains(name))));
        }
    }

    /// <summary>"「設定」の「MMDのフォルダー」" and "**settings**, **MMD folder**": the item is in that menu.</summary>
    [Fact]
    public void HowToUse_ItemsAreInTheirMenus()
    {
        var entries = Entries();
        var menus = entries.Select(entry => entry.Path.Split(" ＞ ")[0]).Distinct().ToArray();
        var japanese = Regex.Matches(Parts.Japanese, "「([^」]+)」の「(?=([^」]+)」)").Where(match => menus.Contains(match.Groups[1].Value)).ToArray();
        Assert.True(japanese.Length > 12, $"{japanese.Length}");
        Assert.All(japanese, match => Assert.True(entries.Any(entry => entry.Path.StartsWith(match.Groups[1].Value, StringComparison.Ordinal) && (Plain(entry.Name) == match.Groups[2].Value || entry.Path == $"{match.Groups[1].Value} ＞ {match.Groups[2].Value}")), match.Value + match.Groups[2].Value));

        var english = Regex.Matches(Parts.English, @"\*\*([^*]+)\*\*, \*\*([^*]+)\*\*").Where(match => entries.Any(entry => Plain(entry.English) == match.Groups[2].Value)).ToArray();
        Assert.True(english.Length >= 12, $"{english.Length}");
        // Every text in both languages, which gives the menus their English names. That of MME has one name only.
        var (inJapanese, inEnglish) = (Speech.In(Language.Japanese, () => Screen().Select(Plain).ToArray()), Speech.In(Language.English, () => Screen().Select(Plain).ToArray()));
        var titles = inJapanese.Zip(inEnglish).Append(("MMEffect", "MMEffect")).ToLookup(pair => pair.Item1, pair => pair.Item2);
        Assert.All(english, match => Assert.True(entries.Any(entry => Plain(entry.English) == match.Groups[2].Value && titles[entry.Path.Split(" ＞ ")[0]].Contains(match.Groups[1].Value)), match.Value));
    }

    [Fact]
    public void HowToUse_SaysWhatWasPromised()
    {
        var (japanese, english) = Parts;
        Assert.All(["公式のMMDではありません", ".vsq", "facetstage-", ".tmp", "上書きできません", "剛体", "THIRD-PARTY-NOTICES.md", ".pmm.bak", "ZIP", "すべて展開", "署名", "詳細情報", "UserFile", "英語で始まります"], text => Assert.Contains(text, japanese));
        Assert.All(["not an official product", ".vsq", "facetstage-", ".tmp", "cannot write over", "bodies", "THIRD-PARTY-NOTICES.md", ".pmm.bak", "ZIP", "Extract All", "signed", "More info", "UserFile"], text => Assert.Contains(text, english));

        Assert.DoesNotContain("新MMD", Guide);

        // The same in both: as many headings and lines of tables.
        Assert.Equal(Count(japanese, "\n#"), Count(english, "\n#"));
        Assert.Equal(Count(japanese, "\n|"), Count(english, "\n|"));

        static int Count(string text, string start) => Regex.Count(text, Regex.Escape(start));
    }

    /// <summary>In the section about baking, in both languages: what it is for, who uses which project, which kind of file, what MMD must be set to, and what does not arrive.</summary>
    [Fact]
    public void HowToUse_ExplainsBaking()
    {
        var (japanese, english) = (Section(Parts.Japanese, "揺れをキーにして渡す"), Section(Parts.English, "Handing over the swing as keys"));
        Assert.All([
            "同じ揺れ", "動きを直すのは元の作品", "確認と撮影に使うのはベイクした作品", "PMM", "VMD", "MMDでVMDを使うときは、物理演算を「常に演算」にしないでください", "名前の長いボーン", "15バイト",
            "外部親", "全部のモデル", "終わりのフレームより後は、ベイクしたモデルは揺れません", "0フレームで読み込んでください", "「体の動きと表情も全部」", "重くて1秒を超えて止まった", "空白があるときは", "モデルとボーンの名前", "1フレーム早く", "FacetStage.Viewer.exe bake"], text => Assert.Contains(text, japanese));
        Assert.All([
            "the same swing", "change the motion in the original project", "check and film with the baked one", "PMM", "VMD", "When you use the VMD in MMD, never set physics to **anytime**", "long names", "15 bytes",
            "outside parents", "all models", "After the last frame the baked models do not swing", "Load the VMD at frame 0", "**also all of the body and the face**", "a slow PC makes playing stand still for more than a second", "has a space", "names of the model and the bone", "one frame earlier", "FacetStage.Viewer.exe bake"], text => Assert.Contains(text, english));

        // The command and what can follow it, as the program itself names them.
        var usage = (string)typeof(Program).GetField("Usage", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var options = Options(usage[usage.IndexOf("FacetStage.Viewer bake", StringComparison.Ordinal)..usage.IndexOf("FacetStage.Viewer play", StringComparison.Ordinal)]);
        Assert.Equal(7, options.Length);
        Assert.Equal(options, Options(japanese));
        Assert.Equal(options, Options(english));

        static string[] Options(string text) => [.. Regex.Matches(text, "--[a-z]+").Select(match => match.Value).Distinct().Order(StringComparer.Ordinal)];

        static string Section(string part, string title) => Regex.Match(part, $@"\n### {title}\n(.*?)(?=\n##|$)", RegexOptions.Singleline) is { Success: true } found ? found.Groups[1].Value : throw new InvalidOperationException(title);
    }

    private MenuEntry[] Entries()
    {
        using var window = new PlayerWindow(gpu.Gpu, Path.Combine(_folder.Path, "settings.json"));
        return window.Get(MenuTable.Of);
    }

    /// <summary>All texts of the screen that need nothing said to them, and the names of the kinds of films.</summary>
    private static IEnumerable<string> Screen() =>
        typeof(Texts).GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Select(property => property.GetValue(null)?.ToString()).OfType<string>()
            .Concat(Enum.GetValues<Film.Mp4Quality>().Select(Texts.Mp4Name)).Concat(Enum.GetValues<Command>().Select(Texts.NameOf));

    /// <summary>Without the letter for the keyboard, the key and the dots.</summary>
    private static string Plain(string name) => Regex.Replace(name.Split('\t')[0], @"\s*\(&.\)|&", "").TrimEnd('.', '…', ' ');

    [GeneratedRegex("「([^」]*)」")]
    private static partial Regex JapaneseName();

    [GeneratedRegex(@"\*\*([^*]+)\*\*")]
    private static partial Regex EnglishName();
}
