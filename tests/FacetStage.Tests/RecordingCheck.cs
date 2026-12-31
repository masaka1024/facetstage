using System.Buffers.Binary;
using System.Text.RegularExpressions;
using FacetStage.Compare;
using FacetStage.Motions;

namespace FacetStage.Tests;

/// <summary>Whether a recording of tools\record.ps1 is what the list asks for. The script asks for the same (Get-Problem).</summary>
internal static partial class RecordingCheck
{
    /// <returns>Null when all is there.</returns>
    public static string? Problem(WorkRecording wanted, string folder)
    {
        var done = File.ReadAllText(Path.Combine(folder, "done.txt"));
        if (!NoFailures().IsMatch(done) || FrameCount().Match(done) is not { Success: true } match)
        {
            return "done.txt does not say failures=0 and a number of frames";
        }

        var (frames, least) = (int.Parse(match.Groups[1].Value), wanted.Ranges.Sum(r => r[1] - r[0] + 1));
        if (frames < least)
        {
            return $"done.txt has {frames} frames, the list {least}";
        }

        var path = Path.Combine(folder, "motion.bin");
        if (!File.Exists(path))
        {
            return "motion.bin is missing";
        }

        var log = MotionLog.Read(path);
        if (log.IsCut || log.Frames.Count != frames)
        {
            return $"motion.bin has {log.Frames.Count} frames{(log.IsCut ? " and is cut off" : "")}, but done.txt says {frames}";
        }

        var seen = log.Frames.Where(f => float.IsFinite(f.Time)).Select(f => f.Number).ToHashSet();
        if (wanted.Ranges.SelectMany(r => Enumerable.Range(r[0], r[1] - r[0] + 1)).Where(f => !seen.Contains(f)).ToList() is { Count: > 0 } missing)
        {
            return $"{missing.Count} frames are missing in motion.bin, the first is {missing[0]}";
        }

        foreach (var image in wanted.Images)
        {
            var file = new FileInfo(Path.Combine(folder, $"image_{image:D6}.png"));
            if (!file.Exists || file.Length < 45)
            {
                return $"{file.Name} is missing or empty";
            }

            var head = new byte[24];
            using var stream = file.OpenRead();
            stream.ReadExactly(head);
            var size = (BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(20)));
            if (size != (wanted.Width, wanted.Height))
            {
                return $"{file.Name} is {size}, the list has {(wanted.Width, wanted.Height)}";
            }
        }

        var sound = new FileInfo(Path.Combine(folder, "sound.avi"));
        var pictures = (long)least * wanted.Width * wanted.Height * 4;
        return !wanted.KeepsSound ? null
            : !sound.Exists || sound.Length <= pictures ? $"sound.avi is missing or shorter than its pictures alone, {pictures} bytes"
            : !HasSoundStream(sound) ? "sound.avi has no sound: MMD only writes it for a film that begins with frame 0"
            : null;
    }

    /// <summary>The head of an .avi names its streams.</summary>
    private static bool HasSoundStream(FileInfo film)
    {
        var head = new byte[Math.Min(film.Length, 1 << 17)];
        using var stream = film.OpenRead();
        stream.ReadExactly(head);
        return head.AsSpan().IndexOf("strh"u8) >= 0 && head.AsSpan().IndexOf("auds"u8) >= 0;
    }

    [GeneratedRegex(@"^failures=0\s*$", RegexOptions.Multiline)]
    private static partial Regex NoFailures();

    [GeneratedRegex(@"^frames=(\d+)\s*$", RegexOptions.Multiline)]
    private static partial Regex FrameCount();
}
