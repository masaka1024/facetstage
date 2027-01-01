namespace FacetStage.Fx;

/// <summary>
/// The function noise of HLSL as D3DX computes it. It is the noise of Ken Perlin as he published it, with the numbers his program takes from
/// the generator of random numbers of the C library before that was given a seed. All results measured are the same to the last bit.
/// </summary>
internal static class PerlinNoise
{
    private const int Size = 256;

    /// <summary>Added to each coordinate, so that cutting off goes down also for negative ones.</summary>
    private const float Shift = 10000;

    /// <summary>The library was built from a table with so many places.</summary>
    private const int Places = 6;

    private const float Scale = 1.5f;

    private static readonly (int[] Order, (float X, float Y, float Z)[] Directions) Tables = Create();

    /// <summary>One coordinate: the corners of the cell on both sides, the distances from them and the weight of the second.</summary>
    private readonly record struct Axis(int Low, int High, float FromLow, float FromHigh, float Weight);

    /// <summary>The noise for two or one coordinates has 0 for the others. For four D3DX leaves out the last.</summary>
    public static float At(float x, float y, float z)
    {
        var (order, _) = Tables;
        var (a, b, c) = (Split(x), Split(y), Split(z));
        var (left, right) = (order[a.Low], order[a.High]);
        return Scale * Mix(c.Weight, Plane(c.Low, c.FromLow), Plane(c.High, c.FromHigh));

        float Plane(int corner, float distance) => Mix(b.Weight, Line(b.Low, b.FromLow, corner, distance), Line(b.High, b.FromHigh, corner, distance));

        float Line(int row, float y, int corner, float z) => Mix(
            a.Weight, Slope(order[(left + row) % Size] + corner, a.FromLow, y, z), Slope(order[(right + row) % Size] + corner, a.FromHigh, y, z));
    }

    private static float Slope(int index, float x, float y, float z)
    {
        var direction = Tables.Directions[index % Size];
        return (x * direction.X) + (y * direction.Y) + (z * direction.Z);
    }

    private static float Mix(float weight, float a, float b) => a + (weight * (b - a));

    private static Axis Split(float value)
    {
        value += Shift;
        var whole = Whole(value);
        var low = whole & (Size - 1);
        var rest = value - whole;
        return new Axis(low, (low + 1) % Size, rest, rest - 1, rest * rest * (3 - (2 * rest)));
    }

    /// <summary>As the processor does it: everything that does not fit, and NaN, becomes the lowest number. A cast of C# would give the nearest.</summary>
    private static int Whole(float value) => value is >= int.MinValue and < -(float)int.MinValue ? (int)value : int.MinValue;

    private static (int[] Order, (float X, float Y, float Z)[] Directions) Create()
    {
        var state = 1u;
        var directions = new (float X, float Y, float Z)[Size];
        for (var i = 0; i < Size;)
        {
            var (x, y, z) = (Component(), Component(), Component());
            var length = (x * x) + (y * y) + (z * z);
            if (length <= 1) // only what is inside of the ball: otherwise more of them would point to the corners of the cube
            {
                length = MathF.Sqrt(length);
                directions[i++] = (Rounded(x / length), Rounded(y / length), Rounded(z / length));
            }
        }

        // His program mixes every second place only, and begins behind the end, where there is a 0.
        var order = new int[Size + 1];
        for (var i = 0; i < Size; i++)
        {
            order[i] = i;
        }

        for (var i = Size; i > 0; i -= 2)
        {
            var other = Random() % Size;
            (order[i], order[other]) = (order[other], order[i]);
        }

        return (order, directions);

        float Component() => ((Random() % (2 * Size)) - Size) / (float)Size;

        int Random()
        {
            state = unchecked((state * 214013) + 2531011);
            return (int)(state >> 16 & 0x7FFF);
        }

        static float Rounded(float value) => (float)Math.Round((double)value, Places);
    }
}
