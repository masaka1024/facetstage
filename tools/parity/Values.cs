using System.Numerics;
using FacetStage.Fx;

/// The values MME gives to parameters, by semantic. The same numbers go to both sides.
sealed class World
{
    public Matrix4x4 Model = Matrix4x4.Identity, View, Projection;
    public Vector3 CameraPosition, CameraDirection, LightDirection, LightColor;
    public float Width, Height, Time, Elapsed;
    public Vector4 Diffuse = Vector4.One, Ambient, Emissive, Specular, Toon = Vector4.One; public float Power = 5;
    public Dictionary<string, float[]> ByName = [];
    public Func<FxParam, float[]> Controller = p => p.Rows == 4 ? M(Matrix4x4.Identity) : new float[Math.Max(1, p.Rows * p.Columns)];

    public static float[] M(Matrix4x4 m) => [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];
    static float[] V(Vector4 v) => [v.X, v.Y, v.Z, v.W];
    static float[] V(Vector3 v) => [v.X, v.Y, v.Z, 0];

    public Dictionary<string, float[]> For(FxEffect e)
    {
        var o = new Dictionary<string, float[]>();
        foreach (var p in e.Params)
        {
            if (p.Rows == 0) continue;
            if (ByName.TryGetValue(p.Name, out var v) || (v = Value(p)) is not null) o[p.Name] = v;
        }
        return o;
    }
    float[] Value(FxParam p)
    {
        var s = p.Semantic.ToUpperInvariant(); var target = p.Annotations.Find("object") as string ?? "";
        if (p.Rows == 4 && p.Columns == 4 && s.Length > 0 && s != "CONTROLOBJECT")
        {
            var name = s; bool inverse = name.EndsWith("INVERSE"), transpose = false;
            if (name.EndsWith("TRANSPOSE")) { transpose = true; name = name[..^9]; inverse = name.EndsWith("INVERSE"); }
            if (inverse) name = name[..^7];
            Matrix4x4? m = name switch { "WORLD" => Model, "VIEW" => View, "PROJECTION" => Projection, "WORLDVIEW" => Model * View, "VIEWPROJECTION" => View * Projection, "WORLDVIEWPROJECTION" => Model * View * Projection, _ => null };
            if (m is not { } matrix) return null;
            if (inverse) Matrix4x4.Invert(matrix, out matrix);
            return M(transpose ? Matrix4x4.Transpose(matrix) : matrix);
        }
        var light = target.Equals("Light", StringComparison.OrdinalIgnoreCase); var camera = target.Equals("Camera", StringComparison.OrdinalIgnoreCase);
        return s switch
        {
            "POSITION" => V(light ? -LightDirection * 100 : CameraPosition), "DIRECTION" => V(light ? LightDirection : CameraDirection),
            "DIFFUSE" => light ? [0, 0, 0, 0] : V(Diffuse), "AMBIENT" => light ? V(LightColor) : V(Ambient), "EMISSIVE" => light ? [0, 0, 0, 0] : V(Emissive),
            "SPECULAR" => light ? V(LightColor) : V(Specular), "SPECULARPOWER" => [Power], "TOONCOLOR" => V(Toon), "EDGECOLOR" => [0, 0, 0, 1],
            "VIEWPORTPIXELSIZE" => [Width, Height], "TIME" => [Time], "ELAPSEDTIME" => [Elapsed], "CONTROLOBJECT" => Controller(p), _ => null,
        };
    }
}
