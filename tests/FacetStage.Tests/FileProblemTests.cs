using FacetStage.Formats;

namespace FacetStage.Tests;

/// <summary>What is said about files that cannot be read. <see cref="ProjectTests.BadFiles_AreSaidInJapanese"/> has those that a test can bring about, in whole warnings.</summary>
public sealed class FileProblemTests
{
    private const int Windows = unchecked((int)0x80070000);

    public static TheoryData<string, string> Usual => new()
    {
        { "missing", "なくなっています" },
        { "long path", "長すぎます" },
        { "long name", "長すぎます" },
        { "cut off", "途中で切れています" },
        { "denied", "権限がありません" },
        { "in use", "使用中です。そのプログラムを閉じて" },
        { "not ready", "つながりません" },
        { "no server", "つながりません" },
        { "bad disk", "ディスクから読み取れません" },
        { "unknown", "Windowsが読み取りに失敗しました" },
        { "bad contents", "壊れている" },
        { "within ours", @"「C:\a.x」を読めません。読む権限が" },
        { "ours", "PMXではありません。" },
    };

    private static Exception Error(string what) => what switch
    {
        "missing" => new FileNotFoundException(@"Could not find file 'C:\a.x'."),
        "long path" => new PathTooLongException(@"The path 'C:\a.x' is too long, or a component of the specified path is too long."),
        "long name" => new IOException("The filename or extension is too long.", Windows + 206),
        "cut off" => new EndOfStreamException("Unable to read beyond the end of the stream."),
        "denied" => new UnauthorizedAccessException(@"Access to the path 'C:\a.x' is denied."),
        "in use" => new IOException("The process cannot access the file because it is being used by another process.", Windows + 32),
        "not ready" => new IOException("The device is not ready.", Windows + 21),
        "no server" => new IOException("The network path was not found.", Windows + 53),
        "bad disk" => new IOException("The request could not be performed because of an I/O device error.", Windows + 1117),
        "unknown" => new IOException("I/O error occurred."),
        "bad contents" => new FormatException("Input string was not in a correct format."),
        "within ours" => new FormatException(@"「C:\a.x」を読めません。Access to the path is denied.", new UnauthorizedAccessException("Access to the path is denied.")),
        _ => new FormatException("PMXではありません。"),
    };

    [Theory]
    [MemberData(nameof(Usual))]
    public void Reason_IsJapanese(string what, string expected)
    {
        var reason = FileProblem.Reason(Error(what));
        Assert.Contains(expected, reason);
        Assert.EndsWith("。", reason);
        Assert.DoesNotMatch("[A-Za-z]+ [a-z]+ [a-z]+", reason);
    }

    /// <summary>The decoder of pictures speaks English too.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    [InlineData(-1)]
    public void DamagedPicture_IsSaidInJapanese(int length)
    {
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "a.png");
        PngWriter.Save(file, TestImages.Solid(16, 16, 1, 2, 3));
        var bytes = length < 0 ? [1, 2, 3, 4, 5, 6, 7, 8] : File.ReadAllBytes(file)[..length];
        File.WriteAllBytes(file, bytes);
        var error = Assert.Throws<FormatException>(() => ImageLoader.Load(file));
        Assert.StartsWith($"画像「{file}」を読めません（", error.Message);
        Assert.DoesNotMatch("[A-Za-z]+ [a-z]+", error.Message.Replace(file, ""));
        TestContext.Current.TestOutputHelper?.WriteLine(error.Message);
    }
}
