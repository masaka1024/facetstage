using System.Numerics;

namespace FacetStage.Formats;

/// <summary>Reads the values of one .x data object in order.</summary>
internal sealed class XValues(XTokens tokens, XObject source)
{
    private readonly List<XItem> _items = source.Items ?? [];
    private int _position;

    public FormatException Error(string reason) => new(
        $"X: {source.Type} {XTokens.Short(source.Name)}の{_position}番目の値を読めません（{reason}）。");

    /// <summary>Null when it is longer than the limit.</summary>
    /// <param name="start">Its beginning, for a message.</param>
    public string? Text(int limit, out string start)
    {
        var item = Item();
        start = tokens.Short(item);
        return item.Length <= limit ? tokens.Text(item) : null;
    }

    /// <summary>0 for numbers that are none, which some exporters write.</summary>
    public float Float()
    {
        var item = Item();
        var value = tokens.Float(item) ?? throw Error($"「{tokens.Short(item)}」は数値ではありません");
        return float.IsFinite(value) ? value : 0;
    }

    public int Int()
    {
        var item = Item();
        return tokens.Int(item) ?? throw Error($"「{tokens.Short(item)}」は整数ではありません");
    }

    /// <summary>Reads a count whose items take at least <paramref name="valuesPerItem"/> of the remaining values.</summary>
    public int Count(int valuesPerItem)
    {
        var count = Int();
        return count >= 0 && (long)count * valuesPerItem <= _items.Count - _position
            ? count
            : throw Error($"件数 {count} が残りの値に収まりません");
    }

    public int Index(int count)
    {
        var index = Int();
        return (uint)index < (uint)count ? index : throw Error($"番号 {index} が範囲外です");
    }

    public T[] Array<T>(int count, Func<T> read)
    {
        var items = new T[count];
        for (var i = 0; i < count; i++)
        {
            items[i] = read();
        }

        return items;
    }

    private XItem Item() => _position < _items.Count ? _items[_position++] : throw Error("値が足りません");

    public Vector2 Vec2() => new(Float(), Float());
    public Vector3 Vec3() => new(Float(), Float(), Float());
    public Vector4 Vec4() => new(Float(), Float(), Float(), Float());

    /// <summary>Faces: a count, then for each face its corner count and indices below <paramref name="limit"/>.</summary>
    public int[][] Faces(int limit) => Array(Count(4), () =>
    {
        var corners = Count(1);
        return corners >= 3 ? Array(corners, () => Index(limit)) : throw Error($"面の頂点が {corners} 個しかありません");
    });
}
