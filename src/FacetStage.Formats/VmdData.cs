using System.Collections.Immutable;
using System.Numerics;

namespace FacetStage.Formats;

/// <summary>A VMD motion: of a model, or of camera, light and shadow. All keys are in the order of the frames, one for each frame.</summary>
public sealed record VmdData
{
    /// <summary>Of the model it was made with. MMD writes "カメラ・照明" for a camera.</summary>
    public required string ModelName { get; init; }

    public required ImmutableArray<VmdTrack<VmdBoneKey>> Bones { get; init; }
    public required ImmutableArray<VmdTrack<VmdMorphKey>> Morphs { get; init; }
    public required ImmutableArray<VmdCameraKey> Camera { get; init; }
    public required ImmutableArray<VmdLightKey> Light { get; init; }
    public required ImmutableArray<VmdSelfShadowKey> SelfShadow { get; init; }
    public required ImmutableArray<VmdDisplayKey> Display { get; init; }
    public required ImmutableArray<string> Warnings { get; init; }
}

/// <summary>A bone or morph by its name.</summary>
public sealed record VmdTrack<T>(VmdName Name, ImmutableArray<T> Keys) where T : VmdKey;

/// <summary>
/// A name from a field of 15 or 20 bytes, where longer names are cut, also in the middle of a character. To find the bone or
/// morph of a model use <see cref="VmdNameIndex"/>, because several can have the same name after the cut.
/// </summary>
/// <param name="Text">For showing it, without half a character at the end.</param>
/// <param name="Key">The bytes of the field up to the first zero, each as one character.</param>
public sealed record VmdName(string Text, string Key, int FieldSize)
{
    /// <summary>The size of the field for bones and morphs.</summary>
    public const int TrackSize = 15;

    /// <summary>The size of the field for IK bones.</summary>
    public const int IkSize = 20;

    /// <summary>Whether the name of a model gives this one, cut either way: at the byte or before the character that does not fit.</summary>
    public bool Matches(string name) => KeyOf(name, FieldSize) is var key && (key == Key || WholeKey(key, FieldSize) == Key);

    /// <summary>
    /// For writing: a name that is too long ends with its last whole character that fits, so that every program can read it. <see cref="VmdNameIndex"/> finds it, but nobody can say
    /// whether such a name was cut: motions of a model are written with <see cref="ToWriteFull"/>.
    /// </summary>
    /// <param name="name">Bytes of its own stay, see <see cref="Cp932Text"/>.</param>
    /// <param name="fieldSize"><see cref="TrackSize"/>, or <see cref="IkSize"/> for the bones of <see cref="VmdIk"/>.</param>
    /// <exception cref="WriteException">A character does not exist in Shift_JIS.</exception>
    public static VmdName ToWrite(Cp932Text name, int fieldSize) => Cut(name.BytesToWrite("名前"), fieldSize);

    /// <summary>The same, but a name that is too long fills its field, also with half a character: so MMD writes it (recording vmd_names).</summary>
    /// <inheritdoc cref="ToWrite"/>
    public static VmdName ToWriteFull(Cp932Text name, int fieldSize) => Of(name.BytesToWrite("名前"), fieldSize);

    /// <summary>What the field contains when a name of a model is written into it.</summary>
    public static string KeyOf(string name, int fieldSize) => Of(Cp932.Encoding.GetBytes(name), fieldSize).Key;

    internal static VmdName Cut(ReadOnlySpan<byte> bytes, int fieldSize) =>
        Of(bytes.Length <= fieldSize ? bytes : bytes[..Cp932.WholeLength(bytes[..fieldSize])], fieldSize);

    /// <summary>A key that fills its field, without half a character at its end.</summary>
    internal static string WholeKey(string key, int fieldSize) =>
        key.Length < fieldSize ? key : key[..Cp932.WholeLength(System.Text.Encoding.Latin1.GetBytes(key))];

    internal static VmdName Of(ReadOnlySpan<byte> bytes, int fieldSize)
    {
        bytes = bytes[..Math.Min(bytes.Length, fieldSize)];
        var end = bytes.IndexOf((byte)0);
        bytes = end < 0 ? bytes : bytes[..end];
        return new VmdName(Cp932.CutString(bytes), System.Text.Encoding.Latin1.GetString(bytes), fieldSize);
    }
}

/// <summary>
/// Finds the bones or morphs of a model by the names of a motion. Several can have the same name in the motion: long names that
/// begin alike, or two bones with one name. Then the first of the model is meant (our decision; not compared with MMD).
/// </summary>
public sealed class VmdNameIndex
{
    private readonly Dictionary<string, int> _places = [], _wholePlaces = [];
    private readonly int _fieldSize;

    /// <param name="names">In the order of the model.</param>
    /// <param name="fieldSize"><see cref="VmdName.TrackSize"/> for bones and morphs, <see cref="VmdName.IkSize"/> for the bones of <see cref="VmdIk"/>.</param>
    public VmdNameIndex(IEnumerable<string> names, int fieldSize) : this(fieldSize, names.Select(name => VmdName.KeyOf(name, fieldSize)))
    {
    }

    private VmdNameIndex(int fieldSize, IEnumerable<string> keys)
    {
        _fieldSize = fieldSize;
        var place = 0;
        foreach (var key in keys)
        {
            _places.TryAdd(key, place);
            _wholePlaces.TryAdd(VmdName.WholeKey(key, fieldSize), place++);
        }
    }

    /// <summary>The same for names with bytes of their own.</summary>
    /// <inheritdoc cref="VmdNameIndex(IEnumerable{string}, int)"/>
    /// <exception cref="WriteException">A character does not exist in Shift_JIS.</exception>
    public static VmdNameIndex Of(IEnumerable<Cp932Text> names, int fieldSize) => new(fieldSize, names.Select(name => VmdName.ToWriteFull(name, fieldSize).Key));

    /// <summary>
    /// Whether <see cref="Find"/> takes the name for one that was cut before a character that did not fit, though it can be a whole one: "左スカート前の" stands in the file for a bone with
    /// just that name, and for "左スカート前の飾り" if the program that wrote it cuts so.
    /// </summary>
    public bool IsGuess(VmdName name) => !_places.ContainsKey(name.Key) && _wholePlaces.ContainsKey(name.Key);

    /// <summary>Position in the names of the model, or -1. What was cut at the byte goes before what ends with a whole character.</summary>
    public int Find(VmdName name) => name.FieldSize == _fieldSize
        ? _places.TryGetValue(name.Key, out var place) ? place : _wholePlaces.GetValueOrDefault(name.Key, -1)
        : throw new ArgumentException($"The name is from a field of {name.FieldSize} bytes, the index is for {_fieldSize}.", nameof(name));
}

public abstract record VmdKey(int Frame);

/// <param name="Interpolation">64 bytes as stored, see <see cref="KeyCurves"/>.</param>
public sealed record VmdBoneKey(int Frame, Vector3 Move, Quaternion Turn, ImmutableArray<byte> Interpolation) : VmdKey(Frame)
{
    /// <summary>MMD 9 marks a key with "physics off" in the third and fourth byte.</summary>
    public bool IsPhysicsOff => (Interpolation[2], Interpolation[3]) == PhysicsOff;

    internal static readonly (byte, byte) PhysicsOff = (0x63, 0x0F);
}

public sealed record VmdMorphKey(int Frame, float Weight) : VmdKey(Frame);

/// <param name="Distance">Negative in front of the model.</param>
/// <param name="Angle">Radians.</param>
/// <param name="Interpolation">24 bytes as stored, see <see cref="KeyCurves"/>.</param>
/// <param name="ViewAngle">Degrees.</param>
public sealed record VmdCameraKey(
    int Frame, float Distance, Vector3 Position, Vector3 Angle, ImmutableArray<byte> Interpolation, int ViewAngle, bool IsPerspectiveOff) : VmdKey(Frame);

public sealed record VmdLightKey(int Frame, Vector3 Color, Vector3 Direction) : VmdKey(Frame);

/// <param name="Mode">0 off, 1 mode 1, 2 mode 2.</param>
/// <param name="Distance">As stored, see <see cref="PmmSelfShadowKey.Distance"/>.</param>
public sealed record VmdSelfShadowKey(int Frame, int Mode, float Distance) : VmdKey(Frame);

/// <param name="Ik">The IK bones that the key names, on or off.</param>
public sealed record VmdDisplayKey(int Frame, bool IsVisible, ImmutableArray<VmdIk> Ik) : VmdKey(Frame);

public readonly record struct VmdIk(VmdName Bone, bool IsOn);
