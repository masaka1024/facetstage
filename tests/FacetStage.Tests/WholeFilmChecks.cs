using System.Runtime.InteropServices;
using System.Security.Cryptography;
using FacetStage.Compare;
using FacetStage.Formats;
using FacetStage.Physics;
using FacetStage.Render;
using FacetStage.Scene;

namespace FacetStage.Tests;

/// <summary>What is looked at in a long film of the work that ends stage 2. The tests do it with a short part, tools\film with all of it.</summary>
internal static class WholeFilmChecks
{
    /// <summary>
    /// The pictures of these frames, drawn as "render" does it, but all frames from <paramref name="first"/> on one after the other, as effects and physics keep something of those before. Nothing of
    /// what writes films is used, so that has to come to the same pictures by itself.
    /// </summary>
    /// <param name="asFilm">Physics goes in the steps of a film; else as in the window, where hair and skirts swing a little otherwise.</param>
    /// <param name="stood">Before all, one picture with the pose of this frame and the camera of <paramref name="first"/>: so MMD begins a film, where its window stood at that frame. Null for none.</param>
    public static IEnumerable<(int Frame, Image Picture)> Draw(Gpu gpu, Project project, int first, IReadOnlyCollection<int> frames, bool asFilm = true, int? stood = null)
    {
        var player = new ProjectPlayer(project) { PerSecond = asFilm ? FrameTime.PerSecond : null };
        using var renderer = new FrameRenderer(gpu) { KeepsLog = false };
        if (stood is { } pose)
        {
            var camera = player.Evaluate(first, playing: true).Camera;
            var state = player.Evaluate(pose, playing: true);
            renderer.Render(state.With(camera, state.Width, state.Height, state.Time, state.Elapsed));
            player.Jump();
        }

        for (var frame = first; frame <= frames.Max(); frame++)
        {
            var picture = renderer.Render(player.Evaluate(frame, playing: true));
            if (frames.Contains(frame))
            {
                yield return (frame, gpu.ReadImage(picture));
            }
        }
    }

    /// <summary>In a folder that <see cref="MakeEmpty"/> may clear.</summary>
    public const string OwnMark = "tools_film.txt";

    /// <summary>
    /// Makes room for new pictures, as those of before would be taken for them. Only in a folder that is new, empty or was made so here before: the recordings of MMD have the same names.
    /// </summary>
    /// <exception cref="IOException">Something else is in it. Nothing was deleted.</exception>
    public static void MakeEmpty(string folder, params string[] patterns)
    {
        var mark = Path.Combine(folder, OwnMark);
        if (Directory.Exists(folder) && !File.Exists(mark) && Directory.EnumerateFileSystemEntries(folder).Any())
        {
            throw new IOException($"このフォルダーには、この道具が作っていない物が入っています。何も消していません。新しいか、空のフォルダーを指定してください: {folder}");
        }

        Directory.CreateDirectory(folder);
        File.WriteAllText(mark, "FacetStageの tools\\film が絵を置くフォルダーです。次に使うとき、絵を消します。");
        foreach (var file in patterns.SelectMany(pattern => Directory.GetFiles(folder, pattern)))
        {
            File.Delete(file);
        }
    }

    /// <summary>
    /// So many pixels, and no further apart in either direction, may be the difference that is known. Only 2 pixels beside each other were ever seen of it on the card that writes the films here; graphics cards
    /// draw in squares of 2 x 2, and 8 pixels are two of them. The other card here changed up to 61 pixels, each time at another place: whether that is the same is not known, so it counts as new.
    /// The 8 was chosen from this one place, frame 3255; it is no limit that was measured.
    /// </summary>
    private const int FewPixels = 8;

    /// <summary>
    /// Says in which pictures two films without compression are not the same, and how many pixels it are. A difference is a failure, always; but one is known that comes from drawing and not from
    /// writing: rarely the depth of a pixel or two is not there, and the sky behind goes over them. Whether their colour was written is not known. This says what to do to find out whether it is that one.
    /// </summary>
    /// <param name="start">The frame of the first picture.</param>
    /// <param name="hasGarbage">One of them was drawn with <see cref="Gpu.Garbage"/>. That looks for something else, which can show in few pixels too, so nothing is said of the known one.</param>
    public static string Differences(string first, string second, int start, bool hasGarbage = false)
    {
        using var a = AviReader.Open(File.OpenRead(first));
        using var b = AviReader.Open(File.OpenRead(second));
        List<string> lines = [];
        var last = default(Changed);
        for (var i = 0; i < Math.Min(a.Count, b.Count); i++)
        {
            if (Changed.Of(a.Read(i), b.Read(i), a.Video.Width, isUpsideDown: true) is { Count: > 0 } changed)
            {
                last = changed;
                lines.Add($"フレーム {start + i}: {changed}");
            }
        }

        var advice = lines.Count == 0 ? $"絵は同じ（{a.Count}枚と{b.Count}枚）。違うのは、絵のほかの所。"
            : hasGarbage ? "でたらめな値を使う確かめなので、新しい不具合として調べる。同じ種でもう一度書いて、同じ違いが出れば、作ったばかりのメモリーの中身に頼っている。repeat はでたらめな値を使わないので、見分けられない。"
            : Advice(lines.Count, last);
        return string.Join(Environment.NewLine, [.. lines.Take(20), advice]);
    }

    /// <summary>What to do about pictures that are not the same.</summary>
    /// <param name="pictures">So many differ.</param>
    /// <param name="changed">Of the only one, if it is one.</param>
    public static string Advice(int pictures, Changed changed) =>
        pictures != 1 || changed.Count > FewPixels || changed.Right - changed.Left >= FewPixels || changed.Bottom - changed.Top >= FewPixels
            ? "新しい不具合として調べる。"
            : """
              確かめるまでは、新しい不具合として扱う。数画素だけなので、分かっている違い（まれに、数画素の奥行きが書かれず、後ろの空が重なる）に似てはいる。
              確かめ方: tools\film の repeat で、このフレームを1万回ほど（R9700で約100秒）くり返し描き、repeat_*.png を見る。
                既知と言えるのは、次の全部のとき: ほとんどの回は同じで、まれに（見たのは約500回に1回）違う。違うのは、ここで違った画素だけ。そこはモデルの縁で、後ろの空が重なっている。
                新しい不具合なのは、そのほかの全部: 全部の回が同じ、たびたび違う、ほかの画素も違う、空ではない色が出る。
              """;

    /// <summary>
    /// What to do about the one picture in which two films differ, when the first film is gone and only the hash of its picture is left. The frame was drawn anew, and that drawing can be the one that is
    /// rarely another. So its pixels are only counted when it is the picture of the first film.
    /// </summary>
    /// <param name="drawn">The frame, drawn anew.</param>
    /// <param name="second">The picture of the second film.</param>
    /// <param name="first">Of the picture of the first film, see <see cref="HashInAvi"/>.</param>
    public static string AdviceWithoutFirst(Image drawn, Image second, string first)
    {
        var changed = Changed.Of(drawn.Rgba, second.Rgba, drawn.Width, isUpsideDown: false);
        return HashInAvi(second) == first ? "2本の動画のこの絵は同じ。比べる物を間違えている。"
            : HashInAvi(drawn) == first ? $"描き直した絵は、1本目と同じ。2本目との違い: {changed}{Environment.NewLine}{Advice(1, changed)}"
            : changed.Count == 0 ? "描き直した絵は、2本目と同じ。1本目は残っていないので、1本目の違う画素の数は分からない。新しい不具合として調べる。"
            : $"描き直した絵は、1本目とも2本目とも違う（2本目との違い: {changed}）。描き直した絵のほうが、まれに違うこともある。1本目と2本目の違う画素の数は分からない。新しい不具合として調べる。";
    }

    /// <summary>The hash of a picture as an .avi without compression holds it: the last row first, blue before red.</summary>
    public static string HashInAvi(Image picture)
    {
        var (bytes, row) = (new byte[picture.Rgba.Length], picture.Width * 4);
        for (var i = 0; i < bytes.Length; i += 4)
        {
            var to = ((picture.Height - 1 - (i / row)) * row) + (i % row);
            (bytes[to], bytes[to + 1], bytes[to + 2], bytes[to + 3]) = (picture.Rgba[i + 2], picture.Rgba[i + 1], picture.Rgba[i], picture.Rgba[i + 3]);
        }

        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    /// <summary>
    /// Whether a film has 30 pictures a second. FacetStage writes 30/1, and nothing else is right for it. Others write into the .avi how long a picture is, as a whole number: MMD 333333 of 10000000, in
    /// steps of 100 ns, and others in microseconds, 33333 or 33334. All of these are less than a microsecond from a thirtieth of a second; 29.97 pictures a second are 33 microseconds from it.
    /// </summary>
    /// <param name="isRounded">The film is not of FacetStage.</param>
    public static bool IsThirty(long rate, long scale, bool isRounded) => rate > 0 && (isRounded ? Math.Abs((30 * scale) - rate) * 1_000_000 < 30 * rate : rate == 30 * scale);

    /// <summary>The pixels that are not the same in two pictures: how many, and the first and last column and row.</summary>
    public readonly record struct Changed(int Count, int Left, int Top, int Right, int Bottom)
    {
        /// <param name="isUpsideDown">The last row comes first, as in an .avi.</param>
        public static Changed Of(byte[] first, byte[] second, int width, bool isUpsideDown)
        {
            Assert.Equal(first.Length, second.Length);
            var (left, right) = (MemoryMarshal.Cast<byte, int>(first).ToArray(), MemoryMarshal.Cast<byte, int>(second).ToArray());
            var places = Enumerable.Range(0, left.Length).Where(p => left[p] != right[p]).ToList();
            if (places.Count == 0)
            {
                return default;
            }

            var (top, bottom, height) = (places[0] / width, places[^1] / width, left.Length / width);
            return new Changed(
                places.Count, places.Min(p => p % width), isUpsideDown ? height - 1 - bottom : top, places.Max(p => p % width), isUpsideDown ? height - 1 - top : bottom);
        }

        public override string ToString() => $"違う画素 {Count} 個、({Left},{Top})～({Right},{Bottom})";
    }

    /// <summary>The sound of the work has a tone at the beginning of each second of the project, and picture i is there at i / 30 seconds.</summary>
    /// <returns>For each tone how much later it comes than the picture of its frame, in seconds.</returns>
    /// <param name="sound">Of the film, from its beginning on.</param>
    public static List<double> SoundBehindPictures(WavData sound, int first, int last)
    {
        var tones = AviSound.TickTimes(sound).ToList();
        var frames = Enumerable.Range(first, last - first + 1).Where(frame => frame % 30 == 0).ToList();
        Assert.Equal(frames.Count, tones.Count);
        return [.. tones.Zip(frames, (tone, frame) => tone - ((frame - first) / 30.0))];
    }

    /// <summary>As the tests with the recordings of MMD: what is not the background counts for the mean, the whole picture for the worst block.</summary>
    public static CompareResult Compare(Image expected, Image actual)
    {
        var background = new Image(expected.Width, expected.Height, [.. Enumerable.Range(0, expected.Rgba.Length).Select(i => expected.Rgba[i % 4])]);
        var mask = ImageCompare.MaskFromPair(expected, background).Zip(ImageCompare.MaskFromPair(actual, background), (first, second) => first || second);
        return ImageCompare.Compare(expected, actual, [.. mask]);
    }
}
