using System.Runtime.InteropServices;
using System.Text;

/// Microsoft's Direct3D 9 + D3DX9_43 through dx9ref.dll.
static unsafe class Dx9
{
    const string D = "dx9ref";
    [DllImport(D)] static extern byte* RefError();
    [DllImport(D)] static extern int RefInit(byte* info, int cap);
    [DllImport(D, CharSet = CharSet.Unicode)] static extern nint RefEffect(string path, uint flags);
    [DllImport(D)] static extern int RefParams(nint e, byte* o, int cap);
    [DllImport(D)] static extern int RefSet(nint e, [MarshalAs(UnmanagedType.LPStr)] string name, void* data, int bytes);
    [DllImport(D)] static extern int RefGet(nint e, [MarshalAs(UnmanagedType.LPStr)] string name, void* data, int bytes);
    [DllImport(D)] static extern int RefSetTexture(nint e, [MarshalAs(UnmanagedType.LPStr)] string name, nint t);
    [DllImport(D)] static extern int RefShader(nint e, [MarshalAs(UnmanagedType.LPStr)] string tech, [MarshalAs(UnmanagedType.LPStr)] string pass, int pixel, void* code, int cap, byte* samplers, int scap);
    [DllImport(D)] static extern int RefDeviceCode(nint e, [MarshalAs(UnmanagedType.LPStr)] string tech, [MarshalAs(UnmanagedType.LPStr)] string pass, int pixel, void* code, int cap);
    [DllImport(D)] static extern int RefDisassemble(void* code, byte* o, int cap);
    [DllImport(D)] static extern nint RefTexture(int w, int h, int format, int levels, byte* data);
    [DllImport(D)] static extern int RefReadTexture(nint t, byte* o);
    [DllImport(D)] static extern nint RefTarget(int w, int h, int format);
    [DllImport(D)] static extern nint RefDepth(int w, int h);
    [DllImport(D)] static extern void RefRelease(nint u);
    [DllImport(D)] static extern int RefFill(nint t, byte* data);
    [DllImport(D)] static extern int RefRead(nint t, byte* data);
    [DllImport(D)] static extern int RefTargets(nint* t, int n, nint depth, int x, int y, int w, int h);
    [DllImport(D)] static extern int RefClear(int flags, uint color, float z, int stencil);
    [DllImport(D)] static extern int RefDraw(nint e, [MarshalAs(UnmanagedType.LPStr)] string tech, [MarshalAs(UnmanagedType.LPStr)] string pass, uint* states, int stateCount,
        void* vertices, int vertexCount, int stride, void* elements, ushort* indices, int start, int primitives, int topology, float* vs, float* ps, uint* samplers, int* wholes);

    [DllImport(D, CharSet = CharSet.Unicode)] static extern int RefLoadFile(string path, int* w, int* h, int* levels, int* format, float* o, int floats);
    public static (int W, int H, int Levels, int Format, float[] Rgba) LoadFile(string path) { var b = new float[4 << 20]; int w, h, l, f; fixed (float* p = b) Check(RefLoadFile(path, &w, &h, &l, &f, p, b.Length)); return (w, h, l, f, b[..Math.Min(b.Length, w * h * 4)]); }
    [DllImport(D)] public static extern void RefRepeat(int n);
    [DllImport(D)] public static extern double RefMs();
    static string Text(byte* p) => Marshal.PtrToStringUTF8((nint)p);
    static void Check(int ok) { if (ok == 0) throw new Exception("DX9: " + Text(RefError())); }
    static nint Check(nint p) => p != 0 ? p : throw new Exception("DX9: " + Text(RefError()));

    public static string Init() { var b = new byte[4000]; fixed (byte* p = b) { Check(RefInit(p, b.Length)); return Text(p); } }
    public static nint Effect(string path, uint flags) => Check(RefEffect(path, flags));
    public record Param(string Name, string Semantic, int Class, int Type, int Rows, int Columns, int Elements, int Flags, int Bytes)
    { public bool Numeric => Class <= 3 && Type is 1 or 2 or 3 && Class <= 3; public int Count => Rows * Columns * Math.Max(1, Elements); }
    public static Param[] Params(nint e)
    {
        var b = new byte[1 << 20]; fixed (byte* p = b) { Check(RefParams(e, p, b.Length)); return Text(p).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('|')).Select(f => new Param(f[0], f[1], int.Parse(f[2]), int.Parse(f[3]), int.Parse(f[4]), int.Parse(f[5]), int.Parse(f[6]), int.Parse(f[7]), int.Parse(f[8]))).ToArray(); }
    }
    /// Values as floats; int and bool parameters are converted, as the effect stores them.
    public static void Set(nint e, Param p, float[] values)
    {
        var raw = new int[p.Count];
        for (var i = 0; i < raw.Length && i < values.Length; i++) raw[i] = p.Type == 3 ? BitConverter.SingleToInt32Bits(values[i]) : p.Type == 1 ? (values[i] != 0 ? 1 : 0) : (int)values[i];
        fixed (int* q = raw) Check(RefSet(e, p.Name, q, raw.Length * 4));
    }
    public static void SetRaw(nint e, string name, int[] raw) { fixed (int* q = raw) Check(RefSet(e, name, q, raw.Length * 4)); }
    public static int[] Get(nint e, Param p) { var raw = new int[p.Count]; fixed (int* q = raw) Check(RefGet(e, p.Name, q, raw.Length * 4)); return raw; }
    public static void SetTexture(nint e, string name, nint t) => Check(RefSetTexture(e, name, t));
    public static (byte[] Code, Dictionary<int, string> Samplers) Shader(nint e, string tech, string pass, bool pixel)
    {
        var code = new byte[1 << 18]; var names = new byte[8000];
        fixed (byte* c = code, n = names)
        {
            var size = RefShader(e, tech, pass, pixel ? 1 : 0, c, code.Length, n, names.Length); Check(size);
            return (code[..size], Text(n).Split(';', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split('=')).ToDictionary(s => int.Parse(s[0]), s => s[1]));
        }
    }
    public static byte[] DeviceCode(nint e, string tech, string pass, bool pixel) { var b = new byte[1 << 18]; fixed (byte* c = b) { var n = RefDeviceCode(e, tech, pass, pixel ? 1 : 0, c, b.Length); Check(n); return b[..n]; } }
    public static string Disassemble(byte[] code) { var b = new byte[1 << 20]; fixed (byte* c = code, p = b) { Check(RefDisassemble(c, p, b.Length)); return Text(p); } }
    public static nint Texture(Tex t) { fixed (byte* d = t.Data) return Check(RefTexture(t.Width, t.Height, t.Format, t.Levels, d)); }
    public static byte[] ReadTexture(nint t, int size) { var b = new byte[size]; fixed (byte* p = b) Check(RefReadTexture(t, p)); return b; }
    public static nint Target(int w, int h, int f) => Check(RefTarget(w, h, f));
    public static nint Depth(int w, int h) => Check(RefDepth(w, h));
    public static void Release(nint u) => RefRelease(u);
    public static void Fill(nint t, byte[] d) { fixed (byte* p = d) Check(RefFill(t, p)); }
    public static byte[] Read(nint t, int size) { var b = new byte[size]; fixed (byte* p = b) Check(RefRead(t, p)); return b; }
    public static void Targets(nint[] t, nint depth, int[] v) { fixed (nint* p = t) Check(RefTargets(p, t.Length, depth, v[0], v[1], v[2], v[3])); }
    public static void Clear(int flags, uint color, float z, int stencil) => Check(RefClear(flags, color, z, stencil));

    /// D3DVERTEXELEMENT9: position, normal, texture coordinate (what the recording shows: FVF 274, 32 bytes).
    static readonly byte[] Elements = [0,0, 0,0, 2,0, 0,0,  0,0, 12,0, 2,0, 3,0,  0,0, 24,0, 1,0, 5,0,  255,0, 0,0, 17,0, 0,0];
    public static void Draw(nint e, string tech, string pass, uint[] states, float[] vertices, ushort[] indices, int start, int primitives, int topology, float[] vs, float[] ps, uint[] samplers, int[] wholes = null)
    {
        fixed (uint* s = states, sm = samplers) fixed (float* v = vertices, vc = vs, pc = ps) fixed (byte* el = Elements) fixed (ushort* ix = indices) fixed (int* w = wholes)
            Check(RefDraw(e, tech, pass, s, states.Length / 2, v, vertices.Length / 8, 32, el, ix, start, primitives, topology, vc, pc, sm, w));
    }
}

/// Pixels in a D3D9 format, all levels one after the other, tight rows.
sealed record Tex(int Width, int Height, int Format, int Levels, byte[] Data)
{
    public static int Bytes(int format) => format switch { 28 or 50 => 1, 51 or 111 => 2, 21 or 22 or 32 or 112 or 114 => 4, 113 or 115 => 8, 116 => 16, _ => throw new Exception("format " + format) };
}
