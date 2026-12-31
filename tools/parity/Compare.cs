/// Differences between two images of the same D3D9 format. The limits were fixed before the first run.
sealed class Result
{
    public const int UnormSteps = 1; public const double Relative = 1e-3, Absolute = 1e-4;
    public int Pixels, Covered = -1, Differing, Over; public bool Float;
    public double[] Max, Mean, MaxRel, Low, High; public int WorstX, WorstY; public string Worst9 = "", Worst12 = "";
    public int NaNs; public bool[] OverMask;
    public bool Same => Over == 0;

    public static float[] Decode(byte[] d, int format)
    {
        int n = d.Length / Tex.Bytes(format), c = Channels(format); var o = new float[n * c];
        for (var i = 0; i < n; i++) for (var k = 0; k < c; k++) o[i * c + k] = format switch
        {
            21 or 22 => d[i * 4 + (k == 3 ? 3 : 2 - k)], 28 or 50 => d[i],
            113 => (float)BitConverter.ToHalf(d, i * 8 + k * 2), 112 => (float)BitConverter.ToHalf(d, i * 4 + k * 2),
            114 => BitConverter.ToSingle(d, i * 4), 116 => BitConverter.ToSingle(d, i * 16 + k * 4), 115 => BitConverter.ToSingle(d, i * 8 + k * 4), _ => throw new Exception(),
        };
        return o;
    }
    public static int Channels(int f) => f switch { 21 or 113 or 116 => 4, 22 => 3, 112 or 115 => 2, _ => 1 };

    public static Result Of(byte[] a, byte[] b, int width, int format)
    {
        var c = Channels(format); float[] x = Decode(a, format), y = Decode(b, format);
        var r = new Result { Pixels = x.Length / c, Float = format >= 111, Max = new double[c], Mean = new double[c], MaxRel = new double[c], Low = [.. Enumerable.Repeat(double.MaxValue, c)], High = [.. Enumerable.Repeat(double.MinValue, c)], OverMask = new bool[x.Length / c] };
        double worst = 0;
        for (var i = 0; i < r.Pixels; i++)
        {
            bool any = false, over = false; double score = 0;
            for (var k = 0; k < c; k++)
            {
                double p = x[i * c + k], q = y[i * c + k];
                if (double.IsFinite(p)) { r.Low[k] = Math.Min(r.Low[k], p); r.High[k] = Math.Max(r.High[k], p); }
                if (p == q || double.IsNaN(p) && double.IsNaN(q)) continue;
                any = true; var diff = Math.Abs(p - q);
                if (!double.IsFinite(diff)) { r.NaNs++; over = true; score = double.MaxValue; continue; }
                r.Max[k] = Math.Max(r.Max[k], diff); r.Mean[k] += diff;
                if (r.Float)
                {
                    var rel = diff / Math.Max(Math.Abs(p), Math.Abs(q));
                    if (diff > Absolute) r.MaxRel[k] = Math.Max(r.MaxRel[k], rel);
                    var bad = diff > Absolute && rel > Relative; over |= bad; score = Math.Max(score, bad ? 1 + rel * 1000 + diff : Math.Min(1, rel));
                }
                else { over |= diff > UnormSteps; score = Math.Max(score, diff); }
            }
            if (any) r.Differing++;
            if (over) { r.Over++; r.OverMask[i] = true; }
            if (score > worst) { worst = score; (r.WorstX, r.WorstY) = (i % width, i / width); r.Worst9 = Show(x, i, c); r.Worst12 = Show(y, i, c); }
        }
        for (var k = 0; k < c; k++) r.Mean[k] /= r.Pixels;
        return r;
    }
    static string Show(float[] v, int i, int c) => string.Join(" ", Enumerable.Range(0, c).Select(k => v[i * c + k].ToString("G6")));
    static string G(double[] v) => string.Join("/", v.Select(x => x == double.MaxValue || x == double.MinValue ? "-" : x.ToString("G3")));
    public string Line() => $"{(Same ? "SAME " : "DIFF ")} px={Pixels} covered={Covered} differ={Differing} over={Over} ({100.0 * Over / Math.Max(1, Covered > 0 ? Covered : Pixels):F4}% of covered) max={G(Max)}{(Float ? " rel=" + G(MaxRel) : "")} mean={G(Mean)} range={G(Low)}..{G(High)} nonfinite={NaNs} worst@({WorstX},{WorstY}) [{Worst9}] vs [{Worst12}]";
}
