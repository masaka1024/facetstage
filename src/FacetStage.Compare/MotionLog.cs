using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using FacetStage.Scene;

namespace FacetStage.Compare;

/// <summary>A model that a motion log contains, with the names of its bones and morphs. File is the path at the time of recording.</summary>
public sealed record MotionModel(string File, string[] Bones, string[] Morphs);

/// <param name="Bones">World matrices, for row vectors and without the camera.</param>
public sealed record MotionModelState(MotionModel Model, int Id, int Order, bool Displayed, Matrix4x4[] Bones, float[] Morphs);

/// <param name="Values">The panel's X, Y, Z, Rx, Ry, Rz, Si and Tr as MMD exports them.</param>
public sealed record MotionAccessoryState(string File, int Id, int Order, bool Displayed, Matrix4x4 World, float[] Values);

/// <summary>What stands in Direct3D 9 when a model is drawn. MMD puts turning and moving the camera into the world matrix.</summary>
/// <param name="IsOnBackBuffer">False when an effect drew the models into a texture; then the camera is the best guess.</param>
public sealed record MotionCamera(Matrix4x4 World, Matrix4x4 View, Matrix4x4 Projection, bool IsOnBackBuffer = true);

public sealed record MotionLight(Vector4 Diffuse, Vector4 Ambient, Vector4 Specular, Vector3 Direction);

/// <param name="Time">Seconds; MMD has 30 frames per second.</param>
/// <param name="PresentTime">MMD's time when the frame was presented, which is after it calculated the next one.</param>
/// <param name="Camera">Null when no model was drawn.</param>
public sealed record MotionFrame(
    float Time, float PresentTime, MotionCamera? Camera, MotionLight? Light, MotionModelState[] Models, MotionAccessoryState[] Accessories)
{
    /// <summary>The nearest whole frame number.</summary>
    public int Number => (int)Math.Round((double)Time * FrameTime.PerSecond);
}

/// <summary>
/// The motion of a scene, frame by frame, as tools/recorder writes it from MMD (motion.bin; motion.h describes the layout) and as
/// <see cref="MotionLogWriter"/> writes it.
/// </summary>
public sealed class MotionLog
{
    internal const int ModelKind = 1, AccessoryKind = 2, FrameKind = 3;
    internal const uint FromModel = 1, OnBackBuffer = 2, LightKnown = 4;

    /// <summary>In the order of recording. MMD also draws while it stands still, so a time can come more than once.</summary>
    public required IReadOnlyList<MotionFrame> Frames { get; init; }

    /// <summary>True when the file ends inside a record, for example because MMD was closed.</summary>
    public bool IsCut { get; init; }

    /// <summary>Entries whose time could not be read. They belong to no run.</summary>
    public int FramesWithoutTime => Frames.Count(f => !float.IsFinite(f.Time));

    internal static ReadOnlySpan<byte> Magic => "MMDMOT01"u8;

    /// <exception cref="FormatException">This is not a motion log, or its records contradict each other.</exception>
    public static MotionLog Read(string path)
    {
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);    // it may still be written
        return Read(file);
    }

    /// <param name="stream">Must be able to seek.</param>
    public static MotionLog Read(Stream stream)
    {
        Span<byte> head = stackalloc byte[8];
        if (stream.ReadAtLeast(head, 8, throwOnEndOfStream: false) < 8 || !head.SequenceEqual(Magic))
        {
            throw new FormatException("動きの記録（motion.bin）ではありません。");
        }

        var frames = new List<MotionFrame>();
        var models = new List<MotionModel>();
        var accessories = new List<string>();
        while (true)
        {
            var read = stream.ReadAtLeast(head, 8, throwOnEndOfStream: false);
            var size = read < 8 ? 0 : BinaryPrimitives.ReadUInt32LittleEndian(head[4..]);
            if (read < 8 || size > stream.Length - stream.Position)
            {
                return new MotionLog { Frames = frames, IsCut = read > 0 };
            }

            var data = new byte[size];
            stream.ReadExactly(data);
            var record = new Record(data);
            switch (BinaryPrimitives.ReadInt32LittleEndian(head))
            {
                case ModelKind:
                    record.Expect(models.Count);
                    models.Add(new MotionModel(record.Text(), record.Texts(), record.Texts()));
                    break;
                case AccessoryKind:
                    record.Expect(accessories.Count);
                    accessories.Add(record.Text());
                    break;
                case FrameKind:
                    frames.Add(ReadFrame(ref record, models, accessories));
                    break;
                default:
                    continue;    // from a later version
            }

            record.End();
        }
    }

    /// <summary>
    /// The parts in which time only goes forward, each with one entry per time. While MMD stands at a time before going on, the
    /// last entry is the one that belongs to the motion; at the end of a part it is the first one.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<MotionFrame>> Runs()
    {
        var runs = new List<IReadOnlyList<MotionFrame>>();
        var run = new List<MotionFrame>();
        MotionFrame? firstOfTime = null;
        foreach (var frame in Frames.Where(f => float.IsFinite(f.Time)))
        {
            if (run.Count > 0 && frame.Time == run[^1].Time)
            {
                run[^1] = frame;
                continue;
            }

            if (run.Count > 0 && frame.Time < run[^1].Time)
            {
                Finish();
            }

            firstOfTime = frame;
            run.Add(frame);
        }

        if (run.Count > 0)
        {
            Finish();
        }

        return runs;

        void Finish()
        {
            if (run.Count > 1)
            {
                run[^1] = firstOfTime!;
            }

            runs.Add(run);
            run = [];
        }
    }

    /// <summary>The longest run, the first of equal ones; empty when there is no frame.</summary>
    public IReadOnlyList<MotionFrame> LongestRun() => Runs().MaxBy(r => r.Count) ?? [];

    private static MotionFrame ReadFrame(ref Record record, List<MotionModel> models, List<string> accessories)
    {
        var (time, presentTime) = (record.F32(), record.F32());
        var flags = (uint)record.I32();
        var camera = new MotionCamera(record.Matrix(), record.Matrix(), record.Matrix(), (flags & OnBackBuffer) != 0);
        var light = new MotionLight(record.Vec4(), record.Vec4(), record.Vec4(), new Vector3(record.F32(), record.F32(), record.F32()));
        var modelStates = new MotionModelState[record.Count(16)];
        for (var i = 0; i < modelStates.Length; i++)
        {
            var model = record.Of(models);
            modelStates[i] = new MotionModelState(
                model, record.I32(), record.I32(), record.I32() != 0, record.Many<Matrix4x4>(model.Bones.Length), record.Many<float>(model.Morphs.Length));
        }

        var accessoryStates = new MotionAccessoryState[record.Count(16 + 64 + 32)];
        for (var i = 0; i < accessoryStates.Length; i++)
        {
            accessoryStates[i] = new MotionAccessoryState(
                record.Of(accessories), record.I32(), record.I32(), record.I32() != 0, record.Matrix(), record.Many<float>(8));
        }

        return new MotionFrame(
            time, presentTime, (flags & FromModel) != 0 ? camera : null, (flags & LightKnown) != 0 ? light : null, modelStates, accessoryStates);
    }

    /// <summary>The data of one record. Every count is checked against what is left before anything is allocated.</summary>
    private ref struct Record(ReadOnlySpan<byte> data)
    {
        private ReadOnlySpan<byte> _rest = data;

        public int I32() => BinaryPrimitives.ReadInt32LittleEndian(Bytes(4));
        public float F32() => BinaryPrimitives.ReadSingleLittleEndian(Bytes(4));
        public Vector4 Vec4() => new(F32(), F32(), F32(), F32());
        public Matrix4x4 Matrix() => MemoryMarshal.Read<Matrix4x4>(Bytes(64));
        public string Text() => Encoding.UTF8.GetString(Bytes(I32()));

        public T[] Many<T>(int count) where T : unmanaged => MemoryMarshal.Cast<byte, T>(Bytes((long)count * Marshal.SizeOf<T>())).ToArray();

        public string[] Texts()
        {
            var texts = new string[Count(4)];
            for (var i = 0; i < texts.Length; i++)
            {
                texts[i] = Text();
            }

            return texts;
        }

        public int Count(int smallestItem)
        {
            var count = I32();
            return count >= 0 && (long)count * smallestItem <= _rest.Length ? count : throw Broken($"件数 {count}");
        }

        public T Of<T>(List<T> known)
        {
            var number = I32();
            return number >= 0 && number < known.Count ? known[number] : throw Broken($"番号 {number}");
        }

        public void Expect(int number)
        {
            if (I32() != number)
            {
                throw Broken("番号の順");
            }
        }

        public readonly void End()
        {
            if (!_rest.IsEmpty)
            {
                throw Broken("長さ");
            }
        }

        private ReadOnlySpan<byte> Bytes(long count)
        {
            if (count < 0 || count > _rest.Length)
            {
                throw Broken("長さ");
            }

            var bytes = _rest[..(int)count];
            _rest = _rest[(int)count..];
            return bytes;
        }

        private static FormatException Broken(string what) => new($"動きの記録が壊れています（{what}が正しくありません）。");
    }
}

/// <summary>Writes a <see cref="MotionLog"/>. Use the same <see cref="MotionModel"/> object for a model in all frames.</summary>
public sealed class MotionLogWriter
{
    private readonly Stream _stream;
    private readonly Dictionary<MotionModel, int> _models = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, int> _accessories = [];

    public MotionLogWriter(Stream stream)
    {
        _stream = stream;
        stream.Write(MotionLog.Magic);
    }

    public void Write(MotionFrame frame)
    {
        foreach (var model in frame.Models.Select(m => m.Model).Where(m => _models.TryAdd(m, _models.Count)))
        {
            WriteRecord(MotionLog.ModelKind, w =>
            {
                w.Write(_models[model]);
                Text(w, model.File);
                Texts(w, model.Bones);
                Texts(w, model.Morphs);
            });
        }

        foreach (var file in frame.Accessories.Select(a => a.File).Where(f => _accessories.TryAdd(f, _accessories.Count)))
        {
            WriteRecord(MotionLog.AccessoryKind, w =>
            {
                w.Write(_accessories[file]);
                Text(w, file);
            });
        }

        WriteRecord(MotionLog.FrameKind, w => WriteFrame(w, frame));
    }

    private void WriteFrame(BinaryWriter w, MotionFrame frame)
    {
        w.Write(frame.Time);
        w.Write(frame.PresentTime);
        w.Write((frame.Camera is null ? 0 : MotionLog.FromModel) | (frame.Camera is { IsOnBackBuffer: true } ? MotionLog.OnBackBuffer : 0)
            | (frame.Light is null ? 0 : MotionLog.LightKnown));
        var camera = frame.Camera ?? new MotionCamera(default, default, default);
        Raw(w, [camera.World, camera.View, camera.Projection]);
        var light = frame.Light ?? new MotionLight(default, default, default, default);
        Raw(w, [light.Diffuse, light.Ambient, light.Specular]);
        Raw(w, [light.Direction]);
        w.Write(frame.Models.Length);
        foreach (var model in frame.Models)
        {
            if (model.Bones.Length != model.Model.Bones.Length || model.Morphs.Length != model.Model.Morphs.Length)
            {
                throw new ArgumentException($"The state of {model.Model.File} does not have as many values as the model has names.", nameof(frame));
            }

            Head(w, _models[model.Model], model.Id, model.Order, model.Displayed);
            Raw(w, model.Bones);
            Raw(w, model.Morphs);
        }

        w.Write(frame.Accessories.Length);
        foreach (var accessory in frame.Accessories)
        {
            if (accessory.Values.Length != 8)
            {
                throw new ArgumentException($"The state of {accessory.File} does not have 8 values.", nameof(frame));
            }

            Head(w, _accessories[accessory.File], accessory.Id, accessory.Order, accessory.Displayed);
            Raw(w, [accessory.World]);
            Raw(w, accessory.Values);
        }
    }

    private void WriteRecord(int kind, Action<BinaryWriter> write)
    {
        var memory = new MemoryStream();
        using var w = new BinaryWriter(memory);
        w.Write(kind);
        w.Write(0);
        write(w);
        w.Flush();
        memory.Position = 4;
        w.Write((int)memory.Length - 8);
        w.Flush();
        _stream.Write(memory.GetBuffer(), 0, (int)memory.Length);
    }

    private static void Head(BinaryWriter w, int number, int id, int order, bool displayed)
    {
        w.Write(number);
        w.Write(id);
        w.Write(order);
        w.Write(displayed ? 1 : 0);
    }

    private static void Raw<T>(BinaryWriter w, T[] values) where T : unmanaged => w.Write(MemoryMarshal.AsBytes(values.AsSpan()));

    private static void Text(BinaryWriter w, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        w.Write(bytes.Length);
        w.Write(bytes);
    }

    private static void Texts(BinaryWriter w, string[] texts)
    {
        w.Write(texts.Length);
        foreach (var text in texts)
        {
            Text(w, text);
        }
    }
}
