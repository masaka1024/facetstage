using System.Buffers.Binary;

namespace FacetStage.Formats;

/// <summary>The binary form: a number of two bytes says what follows. Lists of numbers are given out one by one.</summary>
internal sealed class XBinaryTokens(byte[] data, int start, bool isDouble) : XTokens
{
    private const int NameToken = 1;
    private const int StringToken = 2;
    private const int IntToken = 3;
    private const int GuidToken = 5;
    private const int IntsToken = 6;
    private const int FloatsToken = 7;
    private const int OpenToken = 10;
    private const int CloseToken = 11;
    private const int CommaToken = 19;
    private const int SemicolonToken = 20;
    private const int TemplateToken = 31;

    private readonly int _floatSize = isDouble ? 8 : 4;
    private int _position = start;
    private int _listLeft;
    private bool _isFloatList;

    public override XToken Next()
    {
        while (true)
        {
            if (_listLeft > 0)
            {
                _listLeft--;
                Item = _isFloatList ? ReadFloat() : XItem.From(BinaryPrimitives.ReadInt32LittleEndian(Bytes(4)));
                return XToken.Number;
            }

            if (_position == data.Length)
            {
                return XToken.End;
            }

            var token = Short16();
            switch (token)
            {
                case NameToken:
                    Item = ReadCharacters();
                    return XToken.Name;
                case StringToken:
                    Item = ReadCharacters();
                    SkipTerminator();
                    return XToken.Text;
                case IntToken:
                    Item = XItem.From(BinaryPrimitives.ReadInt32LittleEndian(Bytes(4)));
                    return XToken.Number;
                case GuidToken:
                    Bytes(16);
                    break;
                case IntsToken or FloatsToken:
                    _isFloatList = token == FloatsToken;
                    _listLeft = Count(_isFloatList ? _floatSize : 4);
                    break;
                case OpenToken:
                    return XToken.Open;
                case CloseToken:
                    return XToken.Close;
                case TemplateToken:
                    Item = XItem.Template;
                    return XToken.Name;

                // Brackets, separators and the names of simple types, which only matter in templates.
                case (>= 12 and <= SemicolonToken) or (>= 40 and <= 52):
                    break;
                default:
                    throw Error($"{_position - 2}バイト目の番号 {token} は、バイナリ形式の.xにはありません");
            }
        }
    }

    protected override string Characters(XItem item) => Cp932.Encoding.GetString(data, item.Start, item.Length);

    /// <summary>Here a name is one token with all its spaces.</summary>
    public override string? Name(XItem first, XItem last) => first == last && first.Length >= 0 ? Characters(first) : null;

    public override void SkipTemplate()
    {
        for (var token = Next(); token != XToken.Close; token = Next())
        {
            if (token == XToken.End)
            {
                throw Error("templateが閉じていません");
            }
        }
    }

    private ReadOnlySpan<byte> Bytes(int count)
    {
        if (count > data.Length - _position)
        {
            throw Error("ファイルが途中で終わっています");
        }

        _position += count;
        return data.AsSpan(_position - count, count);
    }

    private int Short16() => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(2));

    private int Count(int size)
    {
        var count = BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        return count * (long)size <= data.Length - _position ? (int)count : throw Error($"件数 {count} がファイルの残りに収まりません");
    }

    private XItem ReadCharacters()
    {
        var length = Count(1);
        Bytes(length);
        return new XItem(_position - length, length);
    }

    /// <summary>A separator follows every string. The documents give it four bytes, real files have two.</summary>
    private void SkipTerminator()
    {
        if (Peek() is CommaToken or SemicolonToken)
        {
            _position += 2;
            if (Peek() == 0)
            {
                _position += 2;
            }
        }
    }

    private int Peek() => data.Length - _position >= 2 ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(_position)) : -1;

    private XItem ReadFloat() => XItem.From(isDouble
        ? (float)BinaryPrimitives.ReadDoubleLittleEndian(Bytes(8))
        : BinaryPrimitives.ReadSingleLittleEndian(Bytes(4)));
}
