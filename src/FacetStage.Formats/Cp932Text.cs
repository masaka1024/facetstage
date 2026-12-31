using System.Collections.Immutable;
using System.Text;

namespace FacetStage.Formats;

/// <summary>
/// A text of a project in Shift_JIS, together with its bytes where this program would write others: Shift_JIS has some characters
/// twice, and a name can be damaged or cut within a character. MMD finds bones by these bytes. They belong to this one place: a new
/// text put there has the usual bytes. Two are equal when their bytes are.
/// </summary>
public readonly struct Cp932Text : IEquatable<Cp932Text>
{
    /// <summary>So much of the name of a bone or an expression MMD keeps, in bytes; and what this program thought for a while, when it also left half a letter away.</summary>
    internal const int MostOfMmd = 19, MostBefore = 20;

    private readonly string? _text;

    /// <summary>Each byte as one character; null for the usual ones.</summary>
    private readonly string? _odd;

    private Cp932Text(string text, string? odd, bool fillsField = false) => (_text, _odd, FillsField) = (text, odd, fillsField);

    /// <summary>It came from a field of fixed size without a zero at its end, and can be written into one of that size again.</summary>
    internal bool FillsField { get; }

    public string Text => _text ?? "";

    /// <summary>Whether the bytes are other than those that Shift_JIS as Windows writes it has for <see cref="Text"/>.</summary>
    public bool HasOddBytes => _odd is not null;

    public static implicit operator Cp932Text(string text) => new(text, null);

    public static implicit operator string(Cp932Text text) => text.Text;

    public static bool operator ==(Cp932Text a, Cp932Text b) => a.Equals(b);

    public static bool operator !=(Cp932Text a, Cp932Text b) => !a.Equals(b);

    /// <summary>All of the bytes.</summary>
    public static Cp932Text Of(ReadOnlySpan<byte> bytes)
    {
        var text = Cp932.Encoding.GetString(bytes);
        return new Cp932Text(text, bytes.SequenceEqual(Cp932.Encoding.GetBytes(text)) ? null : Encoding.Latin1.GetString(bytes));
    }

    /// <summary>A field of fixed size, which ends at its first zero byte. MMD leaves old memory behind it.</summary>
    public static Cp932Text OfField(ReadOnlySpan<byte> bytes)
    {
        var end = bytes.IndexOf((byte)0);
        var text = Of(end < 0 ? bytes : bytes[..end]);
        return end < 0 ? new Cp932Text(text.Text, text._odd, fillsField: true) : text;
    }

    /// <summary>
    /// What there is room for: a character that Shift_JIS lacks becomes "?", and what is too long is cut before the character that does not fit. So no name stops the saving of a project. Until
    /// stage 5 FacetStage wrote the names of models, bones and morphs so; now they are <see cref="AsInMmd"/>.
    /// </summary>
    /// <param name="most">How many bytes there is room for.</param>
    public Cp932Text ForProject(int most = byte.MaxValue)
    {
        var bytes = _odd is null ? Cp932.Replacing.GetBytes(Text) : Encoding.Latin1.GetBytes(_odd);
        return Of(bytes.Length <= most ? bytes : bytes.AsSpan(0, Cp932.WholeLength(bytes.AsSpan(0, most))));
    }

    /// <summary>
    /// The name of a bone or morph as MMD writes it into a project (recordings model_add and control_names): nothing when Shift_JIS lacks one of its letters and Windows knows no similar one, é as e;
    /// and of a long one the first 19 bytes, of bones as of expressions, also when only the first byte of a letter is among them. Confirmed by recordings: MMD takes a name with 20 bytes (nm_bone20,
    /// nm_morph20) or without that half (n4_bone20, n4_morph20) for another one, and that with it for its own (n4_bone20_half, n4_morph20_half).
    /// </summary>
    /// <param name="most">How many bytes there is room for.</param>
    /// <param name="isWhole">Whether a letter that does not fit goes as a whole.</param>
    public Cp932Text AsInMmd(int most = MostOfMmd, bool isWhole = false)
    {
        var like = ForMotion();
        if (_odd is null && like.Text.Count(letter => letter == '?') > Text.Count(letter => letter == '?'))
        {
            return "";
        }

        if (isWhole)
        {
            return like.ForProject(most);
        }

        var bytes = _odd is null ? Cp932.Encoding.GetBytes(like.Text) : Encoding.Latin1.GetBytes(_odd);
        return bytes.Length > most ? Of(bytes.AsSpan(0, most)) : like;
    }

    /// <summary>
    /// The name of a bone or morph as MMD writes it into a motion: other than <see cref="ForProject(int)"/> with a similar letter for one that Shift_JIS lacks, é as e, where Windows knows one, and
    /// "?" for the others (recording vmd_names; but the first byte of such a name MMD writes as 0, so that nobody finds it again, which is not copied).
    /// </summary>
    public Cp932Text ForMotion() => _odd is null ? Of(Cp932.Encoding.GetBytes(Text)) : this;

    /// <summary>Without the half of a letter with which a name can end, see <see cref="AsInMmd"/>.</summary>
    public Cp932Text WithoutHalf() => _odd is null ? this : Of(Encoding.Latin1.GetBytes(_odd) is var bytes ? bytes.AsSpan(0, Cp932.WholeLength(bytes)) : default);

    /// <summary>The same, for the user.</summary>
    public string ToShow() => WithoutHalf().Text;

    /// <summary>It with something of ASCII before and behind it; its own bytes stay.</summary>
    public Cp932Text Within(string before, string after = "") =>
        _odd is null ? before + Text + after : Of([.. Encoding.ASCII.GetBytes(before), .. Encoding.Latin1.GetBytes(_odd), .. Encoding.ASCII.GetBytes(after)]);

    /// <param name="what">What the text is, for the user.</param>
    /// <exception cref="WriteException">A character does not exist in Shift_JIS.</exception>
    internal byte[] BytesToWrite(string what) => _odd is null ? Cp932.BytesToWrite(Text, what) : Encoding.Latin1.GetBytes(_odd);

    /// <inheritdoc cref="BytesToWrite(string)"/>
    internal byte[] BytesToWrite(Both what) => _odd is null ? Cp932.BytesToWrite(Text, (what.Japanese, what.English)) : Encoding.Latin1.GetBytes(_odd);

    public bool Equals(Cp932Text other) => Text == other.Text && _odd == other._odd;

    public override bool Equals(object? obj) => obj is Cp932Text other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Text, _odd);

    public override string ToString() => Text;
}
