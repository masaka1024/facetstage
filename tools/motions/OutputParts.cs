using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using FacetStage.Film;
using FacetStage.Formats;

namespace FacetStage.Motions;

/// <summary>A film of <see cref="GridPicture"/>s: the first has the number 0.</summary>
/// <param name="Rate">Pictures in a second.</param>
/// <param name="Bits">24 or 32 without compression; 0 for Microsoft Video 1.</param>
/// <param name="Sound">Whether it has a sound, too: a short tone at each whole second.</param>
internal sealed record GridFilm(string File, int Width, int Height, int Rate, int Count, int Bits, bool Sound = false)
{
    public double Seconds => (double)Count / Rate;
}

/// <summary>What the recordings of films, pictures and effects use, and what we made ourselves: films, pictures, models, accessories, effects and a sound.</summary>
internal static class OutputParts
{
    /// <summary>The folder of the parts, beside those of the recordings.</summary>
    public const string Folder = "部品";

    /// <summary>Lists the SHA-256 of each part.</summary>
    public const string Hashes = "ハッシュ.txt", HashesFromRecording = $@"..\{Folder}\{Hashes}";

    private const string EffectFolder = "output_effects";

    public static readonly GridFilm Film30 = new("grid30.avi", 320, 180, 30, 70, 24), Film24 = new("grid24_sound.avi", 320, 180, 24, 60, 24, true),
        Film60 = new("grid60.avi", 160, 90, 60, 140, 24), FilmShort = new("grid30_short_4x3.avi", 240, 180, 30, 30, 24),
        Film32 = new("grid30_32bit.avi", 320, 180, 30, 10, 32), FilmVideo1 = new("grid30_video1.avi", 320, 180, 30, 70, 0);

    public static readonly GridFilm[] Films = [Film30, Film24, Film60, FilmShort, Film32, FilmVideo1];

    /// <summary>The numbers in these pictures, so that one knows them from each other and from the films.</summary>
    public const int BmpNumber = 201, JpegNumber = 202, PngNumber = 203;

    public const string Bmp = "grid.bmp", JpegPicture = "grid_4x3.jpg", Png = "grid_opacity.png";
    public const int BmpWidth = 320, BmpHeight = 180, JpegWidth = 240, JpegHeight = 180, PngWidth = 640, PngHeight = 360;

    public const string Sound = "tick_1_5s.wav", Pointer = "pointer.pmx", Pendulum = "pendulum.pmd", Box = "box.pmd", BoxAgain = "box_2.pmd", Screen = "screen.x", RedBoard = "board_red.x", BlueBoard = "board_blue.x";

    /// <summary>Accessories that only carry the effect of the same name; each writes a number into the picture.</summary>
    public static readonly string[] TimeCodes = ["time_free", "elapsed_free", "time_sync", "elapsed_sync"];

    /// <summary>Accessories that only carry the effect of the same name, which has offscreen targets.</summary>
    public static readonly string[] Tabs = ["tabs_first", "tabs_second"];

    public const string Needle = "針";

    /// <summary>Where the needle stands is <see cref="PointerFrom"/> + frame × <see cref="PointerStep"/>.</summary>
    public const float PointerFrom = -12, PointerStep = 0.4f, PointerHeight = -2.5f;

    /// <summary>Shorter than the film, and with the tone of the second 1 behind the frame at which "film_sound_mid" begins.</summary>
    public const double SoundSeconds = 1.5;

    /// <summary>The support is pushed once before the frame at which the films "from the middle" begin, and once within them. Frame and place.</summary>
    public static readonly (int Frame, float X)[] Pushes = [(0, 0), (6, 0), (11, 4), (26, 4), (31, 0), (60, 0)];

    /// <summary>The beginning of a WAV file as <see cref="Ticks"/> writes it, with the two sizes put right.</summary>
    private static byte[] Cut(byte[] wav, double seconds)
    {
        const int head = 44, bytes = 2 * Ticks.Channels;
        var size = (int)(seconds * Ticks.Rate) * bytes;
        var result = wav[..(head + size)];
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4), size + head - 8);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(head - 4), size);
        return result;
    }

    [SupportedOSPlatform("windows7.0")]
    public static void Write(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, EffectFolder)))
        {
            // The same bytes whichever line ends the repository was checked out with.
            Save(Path.GetFileName(file), Encoding.ASCII.GetBytes(File.ReadAllText(file).ReplaceLineEndings("\r\n")));
        }

        foreach (var name in TimeCodes.Concat(Tabs))
        {
            Save(name + ".x", Encoding.ASCII.GetBytes(EffectScenes.Rectangle.ReplaceLineEndings("\r\n")));
        }

        Save(RedBoard, Board("0.9;0.1;0.1;1.0"));
        Save(BlueBoard, Board("0.1;0.1;0.9;1.0"));
        Save(Screen, Board("1.0;1.0;1.0;1.0", "screen.bmp"));
        Save(Pointer, WritePointer());
        Save(Pendulum, SmallPmd.WritePendulum());
        Save(Box, SmallPmd.WriteMaterials());
        Save(BoxAgain, SmallPmd.WriteMaterials());
        Save(Sound, Cut(Ticks.Write(2), SoundSeconds));
        Save(Bmp, GridPicture.Bmp(GridPicture.Draw(BmpWidth, BmpHeight, BmpNumber)));
        Save(JpegPicture, Jpeg.Write(GridPicture.Draw(JpegWidth, JpegHeight, JpegNumber)));
        PngWriter.Save(Path.Combine(folder, Png), GridPicture.Draw(PngWidth, PngHeight, PngNumber, hasOpacity: true));
        foreach (var film in Films)
        {
            WriteFilm(film, Path.Combine(folder, film.File));
        }

        WriteHashes(folder);

        void Save(string name, byte[] bytes) => File.WriteAllBytes(Path.Combine(folder, name), bytes);
    }

    public static void WriteHashes(string folder)
    {
        var hashes = Directory.GetFiles(folder).Select(f => (Name: Path.GetFileName(f), Hash: Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))))).OrderBy(f => f.Name, StringComparer.Ordinal);
        File.WriteAllText(Path.Combine(folder, Hashes), string.Concat(hashes.Select(f => $"- {f.Name} {f.Hash}\n")));
    }

    [SupportedOSPlatform("windows7.0")]
    private static void WriteFilm(GridFilm film, string path)
    {
        var sound = film.Sound ? WavReader.Read(new MemoryStream(Ticks.Write((int)Math.Ceiling(film.Seconds)))) : null;
        using var codec = film.Bits == 0 ? VideoCodec.Compress(new CodecChoice(AviFormat.Code("msvc"), []), film.Width, film.Height, film.Rate) : null;
        using var writer = new AviWriter(File.Create(path), codec?.Video ?? AviVideo.Uncompressed(film.Width, film.Height, film.Bits, film.Rate, 1), sound, film.Count);
        for (var i = 0; i < film.Count; i++)
        {
            var picture = GridPicture.AsDib(GridPicture.Draw(film.Width, film.Height, i, hasOpacity: film.Bits == 32), film.Bits == 0 ? 32 : film.Bits);
            var isKey = true;
            writer.Add(codec is null ? picture : codec.Encode(picture, out isKey), isKey);
        }

        writer.Finish();
    }

    /// <summary>A board from -1 to 1 that gives its own colour in any light; MMD takes ten units for each of it.</summary>
    internal static byte[] Board(string color, string? texture = null) => Encoding.ASCII.GetBytes($$"""
        xof 0303txt 0032
        Mesh {
          4;
          -1.0;-1.0;0.0;, -1.0;1.0;0.0;, 1.0;1.0;0.0;, 1.0;-1.0;0.0;;
          2;
          3;0,1,2;, 3;0,2,3;;
          MeshNormals {
            1; 0.0;0.0;-1.0;;
            2; 3;0,0,0;, 3;0,0,0;;
          }
          MeshTextureCoords {
            4; 0.0;1.0;, 0.0;0.0;, 1.0;0.0;, 1.0;1.0;;
          }
          MeshMaterialList {
            1; 2; 0, 0;;
            Material { {{color}};; 5.0; 0.0;0.0;0.0;; {{color[..^4]}};;{{(texture is null ? "" : $" TextureFilename {{ \"{texture}\"; }}")}} }
          }
        }
        """.ReplaceLineEndings("\r\n"));

    /// <summary>A needle that moves evenly shows the frame, also between two frames. Beside it stand marks at the places of the frames 0, 30 and 60.</summary>
    internal static byte[] WritePointer()
    {
        const BoneFlags usual = BoneFlags.Rotatable | BoneFlags.Movable | BoneFlags.Visible | BoneFlags.Operable;
        var bones = new[] { ("センター", 0f), (Needle, PointerFrom), ("0の印", PointerFrom), ("30の印", PointerFrom + (30 * PointerStep)), ("60の印", PointerFrom + (60 * PointerStep)) }
            .Select((b, i) => new Bone
            {
                Name = b.Item1, Parent = i == 0 ? -1 : 0, Flags = usual, TailOffset = new Vector3(0, 1, 0),
                Position = new Vector3(b.Item2, i == 0 ? -30 : i == 1 ? PointerHeight : PointerHeight - 1.7f, 0),    // the block of the first bone would hide the marks
            }).ToArray();
        return SmallPmx.Write(new ModelData
        {
            Name = "指針", NameEnglish = "pointer", Comment = "FacetStage tools/motions", Bones = bones,
            Morphs = [new Morph { Name = "上げる", Panel = 1, Type = MorphType.Bone, Bones = [new BoneOffset(1, new Vector3(0, 1, 0), Quaternion.Identity)] }],
            DisplayFrames =
            [
                new DisplayFrame("Root", "Root", true, [new DisplayElement(false, 0)]),
                new DisplayFrame("表情", "Exp", true, [new DisplayElement(true, 0)]),
                new DisplayFrame("針", "", false, [.. Enumerable.Range(1, bones.Length - 1).Select(i => new DisplayElement(false, i))]),
            ],
        });
    }
}
