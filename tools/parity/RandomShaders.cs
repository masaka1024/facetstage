using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using FacetStage.Fx;
using FacetStage.Render;
using FacetStage.Tests.Sm3;
using Vortice.Direct3D;

/// Small shaders made at random, drawn once per input into one pixel on both sides. Finds what nobody thought of
/// when writing the rules of tests\FacetStage.Tests\Sm3.
static class RandomShaders
{
    const int Rgba32F = 116; const double Limit = 1e-5;
    static readonly uint[] States = [7, 0, 8, 3, 14, 0, 15, 0, 22, 1, 23, 4, 27, 0, 52, 0, 168, 15, 174, 0, 194, 0, 195, 0, 175, 0];
    const string AssemblerHead = "float4 P; float4 Q; float4 PlaceV; float4 PlaceW; texture In; sampler S = sampler_state { texture = <In>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; };\n";
    const string Head = """
        float4 P; float4 Q; float Index; float4 Table[4]; int Whole; int Three = 3; texture In;
        sampler S = sampler_state { texture = <In>; MinFilter = POINT; MagFilter = POINT; MipFilter = NONE; AddressU = CLAMP; AddressV = CLAMP; };
        float4 Input(float k) { return tex2Dlod(S, float4((Index + 0.5) / COUNT, k, 0, 0)); }
        void VS(float4 p : POSITION, out float4 o : POSITION, out float4 t : TEXCOORD0, out float4 n : NORMAL) { o = p; t = Q; n = Q.wzyx; }

        """;

    const string IndexHead = Head + """
        int Counts[5]; int3 Pair; float Small[3]; row_major float4x4 Rows;
        static const int Order[4] = { 2, 0, 3, 1 }; static const int Again[5] = { 1, 3, 2, 0, 4 }; static const int Far[6] = { -1, 4, 9, -7, 100, 8 };
        static const float Parts[4] = { 0.5, 1.75, 2.5, -0.5 }; static const float4 Lines[3] = { { 1, 2, 3, 4 }, { 5, 6, 7, 8 }, { 9, 10, 11, 12 } }; static const float4 More[5] = { (float4)1, { 1, 2, 3, 4 }, (float4)3, { 7, 6, 5, 4 }, (float4)5 };

        """;

    /// <param name="mode">random: a bit of everything, guards: only zeros times something infinite, flow: branches and loops with ordinary numbers.</param>
    sealed class Maker(Random random, string mode)
    {
        static readonly string[] Numbers = ["0", "1", "-1", "2", "0.5", "-2", "3", "1e-5", "-0.25", "12.9898", "78.233", "1e10", "-1e10", "0.3010299957"];
        readonly List<string> _pool = [];
        string Pick(params string[] all) => all[random.Next(all.Length)];
        string Swizzle(int n) => random.Next(3) == 0 ? new string("xyzw"[random.Next(4)], n) : random.Next(3) == 0 ? string.Concat(Enumerable.Range(0, n).Select(_ => "xyzw"[random.Next(4)])) : "xyzw"[..n];
        /// A source of n numbers: a variable in any order, literals, or one number for all.
        string A(int n) => random.Next(8) switch
        {
            0 => n == 1 ? $"({Pick(Numbers)})" : $"float{n}({string.Join(", ", Enumerable.Range(0, n).Select(_ => Pick(Numbers)))})",
            1 => $"(-{Pick([.. _pool])}.{Swizzle(n)})",
            2 => $"abs({Pick([.. _pool])}.{Swizzle(n)})",
            _ => $"{Pick([.. _pool])}.{Swizzle(n)}",
        };
        string Scalar() => random.Next(9) switch
        {
            0 => $"dot({A(2)}, {A(2)})", 1 => $"(dot({A(2)}, {A(2)}) + {A(1)})", 2 => $"dot({A(3)}, {A(3)})", 3 => $"dot({A(4)}, {A(4)})", 4 => $"length({A(3)})",
            5 => $"({A(1)} / {A(1)})", 6 => $"(1 / max({A(1)}, {Pick("1e-5", "0.1", "1e-20", "0")}))", 7 => $"(log2({A(1)}) * {A(1)})", _ => A(1),
        };
        string Vector() => random.Next(27) switch
        {
            0 => $"{A(4)} + {A(4)}", 1 => $"{A(4)} - {A(4)}", 2 or 3 => $"{A(4)} * {A(4)}", 4 or 5 => $"{A(4)} * {A(4)} + {A(4)}", 6 => $"{A(4)} / {A(4)}", 7 => $"lerp({A(4)}, {A(4)}, {A(4)})",
            8 => $"min({A(4)}, {A(4)})", 9 => $"max({A(4)}, {A(4)})", 10 => $"saturate({A(4)})", 11 => $"frac({A(4)})", 12 => $"sqrt({A(4)})", 13 => $"rsqrt({A(4)})", 14 => $"log2({A(4)})", 15 => $"exp2({A(4)})",
            16 => $"sin({A(4)})", 17 => $"float4(normalize({A(3)}), {Scalar()})", 18 => $"float4(cross({A(3)}, {A(3)}), {Scalar()})", 19 or 20 or 21 => $"float4({Scalar()}, {Scalar()}, {Scalar()}, {Scalar()})",
            22 => $"({A(4)} >= {A(4)} ? {A(4)} : {A(4)})", 23 => $"pow({A(4)}, {A(4)})", 24 => $"clamp({A(4)}, {A(4)}, {A(4)})", 25 => $"{A(4)} * {Scalar()}", _ => $"smoothstep({A(4)}, {A(4)}, {A(4)})",
        };
        string Body(int statements, string prefix)
        {
            var text = new StringBuilder();
            for (var i = 0; i < statements; i++)
            {
                var name = $"{prefix}{i}";
                switch (random.Next(12))
                {
                    case 0: text.Append($"float4 {name} = {A(4)}; [branch] if ({A(1)} > {A(1)}) {name} = {Vector()} + tex2Dlod(S, 0); else {name}.{Pick("x", "yz", "w")} = {A(1)};\n"); break;
                    case 1: text.Append($"float4 {name} = {A(4)}; [loop] for (int i{name} = 0; i{name} < Whole; i{name}++) {{ {name} = {name} * {A(4)} + {A(4)}; }}\n"); break;
                    default: text.Append($"float4 {name} = {Vector()};\n"); break;
                }
                _pool.Add(name);
            }
            return text.ToString();
        }
        // A zero on its way: "a" is it, "b" what it meets. Nothing here takes a number from itself, which a driver simplifies.
        string Condition() => Pick("V.x > W.y", "P.x > -100", "V.w > 0", "Q.y > P.z", "W.x == 0", "Index > 30");
        string Small(int n) => Pick("V", "W", "V", "W", "P", "Q", "t", "n") + "." + Swizzle(n);
        string Zero(int n) => random.Next(9) switch { 0 => $"(-{Small(n)})", 1 => $"abs({Small(n)})", 2 or 3 => $"(-abs({Small(n)}))", 4 => $"saturate(-abs({Small(n)}))", 5 => $"({Small(n)} * {Small(n)})", 6 => $"min({Small(n)}, 0)", _ => Small(n) };
        string Endless(int n) => random.Next(11) switch
        {
            0 or 1 or 2 => $"(1 / {Small(n)})", 3 => $"rsqrt({Small(n)})", 4 => $"(log2(abs({Small(n)})) * 1e10)", 5 => $"({Small(n)} / {Small(n)})", 6 => $"abs(1 / {Small(n)})", 7 => $"(-1 / {Small(n)})",
            8 => $"(1 / Table[(int)Index % 4].{Swizzle(n)})", 9 => $"exp2({Small(n)} * 1e5)", _ => Pick("V", "W", "t", "n") + "." + Swizzle(n),
        };
        string Way(string v, string other, Func<int, string> make) => random.Next(16) switch
        {
            0 => $"{v} = -{v};", 1 => $"{v} = abs({v});", 2 => $"{v} = -abs({v});", 3 => $"{v} = {v}.{Swizzle(4)};", 4 => $"{v} = -{v}.{Swizzle(4)};", 5 or 6 => $"{v}.{Pick("x", "yz", "w", "xw")} = {make(1)};",
            7 or 8 => $"{v} = float4({make(1)}, {make(1)}, {make(1)}, {v}.{Swizzle(1)});", 9 => $"[branch] if ({Condition()}) {v} += tex2Dlod(S, 0).x * 0;", 10 => $"[branch] if ({Condition()}) {v} = {make(4)} + tex2Dlod(S, 0).x * 0; else {v}.{Pick("x", "yz", "w")} = {make(1)};",
            11 => $"{v} = {Condition()} ? {v} : {make(4)};", 12 => $"[loop] for (int i{v} = 0; i{v} < Whole; i{v}++) {{ {v} = -{v}.yzwx; }}", 13 => $"{v} = {Pick("min", "max")}({v}, {make(4)});", 14 => $"{v} = {v} * {Pick("2", "-1", "0.5", "P.x")};", _ => $"{v} = {make(4)};",
        };
        string Meet(string a, string b)
        {
            string A3(string v) => $"{Pick("", "", "-", "abs", "-abs")}({v}.{Swizzle(3)})"; string A4(string v) => $"{Pick("", "", "-", "abs", "-abs")}({v}.{Swizzle(4)})"; string A1(string v) => $"{Pick("", "", "-", "abs", "-abs")}({v}.{Swizzle(1)})";
            var (x, y) = random.Next(2) == 0 ? (a, b) : (b, a);
            return random.Next(20) switch
            {
                0 or 1 or 2 => $"{A4(x)} * {A4(y)}", 3 or 4 => $"{A4(x)} * {A4(y)} + {A4("P")}", 5 => $"{A4(a)} / {Pick("V", "W")}", 6 => $"dot({A1(x)}.xx, {A3(y)}.xy) + {A1("P")}", 7 => $"float4(dot({A3(x)}, {A3(y)}), dot({A3(x)}.xy, {A3(y)}.zx), 1, 2)",
                8 => $"dot({A4(x)}, {A4(y)})", 9 => $"dot({A1(x)}.xxx, {A3(y)})", 10 => $"lerp({A4("P")}, {A4(b)}, {A4(a)})", 11 => $"lerp({A4(b)}, {A4("Q")}, {A4(a)})", 12 => $"lerp({A4(a)}, {A4(b)}, {A4(a)})", 13 => $"float4(cross({Pick("", "-", "abs", "-abs")}({x}.{Pick("xyz", "yzw", "wxy", "zxy")}), {Pick("", "-", "abs", "-abs")}({y}.{Pick("xyz", "yzw", "wxy", "zxy")})), 1)",
                14 => $"pow(abs({b}.{Swizzle(4)}), {A4(a)})", 15 => $"pow(abs({a}.{Swizzle(4)}), {A4(b)})", 16 => $"float4(normalize({A3(x)}), 1) * {A4(y)}", 17 => $"mul({A4(x)}, float4x4({A4(y)}, P, Q, {A4(y)}))", 18 => $"float4(mul({A3(x)}, float3x3({A3(y)}, P.xyz, {A3(y)})), 0)", _ => $"mul(float4x4({A4(x)}, {A4(x)}, P, Q), {A4(y)})",
            };
        }
        string Guards(string to)
        {
            var text = new StringBuilder($"float4 a = {Zero(4)}; float4 b = {Endless(4)};\n");
            for (var i = random.Next(4); i > 0; i--) text.Append(Way("a", "b", Zero)).Append('\n');
            for (var i = random.Next(3); i > 0; i--) text.Append(Way("b", "a", Endless)).Append('\n');
            return text.Append($"{to} = {Pick("", "", "-", "2 * ")}({Meet("a", "b")});\n").ToString();
        }
        // Branches and loops. A few conditions for the whole shader, so that each comes back in and after a loop.
        readonly List<string> _conditions = []; int _names, _inside;
        string Signed(string v) => random.Next(5) switch { 0 => $"-{v}", 1 => $"abs({v})", 2 => $"-abs({v})", _ => v };
        string One() => Pick("x", "x", "y", "y", "b", "W") + "." + Pick("x", "y", "z", "w");
        string Compare() => $"{Signed(One())} {Pick("<", "<=", ">", ">=", "==", "!=")} {(random.Next(3) == 0 ? Signed(random.Next(3) == 0 ? "P." + Pick("x", "y") : One()) : Pick("0", "0", "0", "1", "-1", "0.5", "2"))}";
        string If() => random.Next(6) == 0 ? Compare() : random.Next(8) == 0 ? $"!({_conditions[random.Next(_conditions.Count)]})" : _conditions[random.Next(_conditions.Count)];
        string Step() => random.Next(12) switch
        {
            0 or 1 or 2 => $"b = b + {Pick("1", "2", "0.5", "x", "-y", "abs(x)")};", 3 => $"b.{Pick("x", "yz", "w")} += {Signed(One())};", 4 => $"b = b * 0.5 + {Pick("x", "y", "W")};", 5 => $"x.{Pick("x", "y", "z", "w")} -= 1;", 6 => $"x = {Pick("-x", "x.yzwx", "abs(x)", "-abs(x)", "x + 0.5")};",
            7 => $"y.{Pick("x", "y", "z", "w")} = {Signed(One())};", 8 => $"y.{Pick("x", "y")} = {If()};", 9 => $"b.{Pick("x", "y", "z")} = min(b.w, {Signed(One())});", _ => $"b = {If()} ? {Pick("b", "b + 1", "x", "-b")} : {Pick("b", "b * 0.5", "y", "100")};",
        };
        string Block(int depth, bool loop, bool pixel)
        {
            var text = new StringBuilder();
            for (var i = 1 + random.Next(depth + 1); i > 0; i--)
            {
                switch (random.Next(depth > 0 ? 9 : 4))
                {
                    case 0 when loop: text.Append($"if ({If()}) {(random.Next(4) == 0 ? "continue;" : random.Next(3) == 0 ? $"{{ {Step()} break; }}" : "break;")}\n"); break;
                    case 4 or 5: text.Append($"{Pick("[branch] ", "[branch] ", "[flatten] ", "")}if ({If()}) {{ {Block(depth - 1, false, pixel)} }}{(random.Next(2) == 0 ? $" else {{ {Block(depth - 1, false, pixel)} }}" : "")}\n"); break;
                    case 6 or 7 or 8 when _inside > 0 && (_inside > 1 || random.Next(12) > 0): text.Append(Step()).Append('\n'); break;
                    case 6 or 7 or 8:
                        if (_inside++ > 0) depth = Math.Min(depth, 1);
                        var n = $"i{_names++}"; text.Append($"[loop] for (int {n} = 0; {n} < {Pick("Whole", "Whole", "Whole", "Whole + 1", "Three")}; {n}++) {{ {Block(depth - 1, true, pixel)}{(random.Next(3) > 0 ? $" if ({If()}) break;" : "")}{(random.Next(3) == 0 ? " " + Step() : "")} }}\n"); _inside--; break;
                    default: text.Append(Step()).Append('\n'); break;
                }
            }
            return text.ToString().TrimEnd('\n');
        }
        string Program_(string to, bool pixel)
        {
            _conditions.Clear(); _names = 0; for (var i = 0; i < 3; i++) _conditions.Add(Compare() is var c && random.Next(5) == 0 ? $"{c} {Pick("&&", "||")} {Compare()}" : c);
            var text = $"float4 x = {Pick("V", "V", "-V", "abs(V)", "float4(-V.x, V.yzw)", "float4(abs(V.xy), -V.zw)", "saturate(V)", "V * P.x")}; float4 y = {Pick("W", "-W", "V.wzyx", "float4(W.xy, -abs(V.zw))", "Q", "t")}; float4 b = {Pick("1", "V", "0", "P")};\n{(random.Next(5) == 0 ? $"bool c = {_conditions[0]};\n" : "")}";
            text += Block(2, false, pixel) + "\n"; if (!text.Contains("[loop]")) text += $"[loop] for (int k = 0; k < Whole; k++) {{ {Step()} if ({_conditions[0]}) break; }}\n";
            if (pixel && random.Next(8) == 0) text += $"clip({If()} ? -1 : 1);\n";
            return text + $"{to} = {_conditions[0]} ? {Pick("b", "b + 1", "x")} : {Pick("b", "100", "y", "-b")};\n";
        }
        public string Flow(int number)
        {
            var name = $"Q{number}"; var vertex = random.Next(3) == 0; const string Ways = "float4 V = Input(0.25); float4 W = Input(0.75);";
            return $"void {name}_vs(float4 p : POSITION, out float4 o : POSITION, out float4 t : TEXCOORD0, out float4 n : NORMAL) {{ o = p; {Ways} t = Q; n = P;\n{(vertex ? Program_("t", false) : "")}}}\n"
                + $"float4 {name}_ps(float4 t : TEXCOORD0, float4 n : NORMAL) : COLOR {{ {Ways} float4 r;\n{(vertex ? "r = t;\n" : Program_("r", true))}return r; }}\n"
                + $"technique {name} {{ pass P {{ AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = compile vs_3_0 {name}_vs(); PixelShader = compile ps_3_0 {name}_ps(); }} }}\n";
        }
        // The same in assembler: predicates and most forms of the comparing instructions, which the compiler does not write.
        string Source1(bool pixel) => $"{Pick("", "-")}{Pick("r0", "r0", "r1", "r2", "r3", "c10", pixel ? "v0" : "r0")}{Pick("", "", "_abs")}.{Pick("x", "y", "z", "w")}";
        string Source4(bool pixel) => $"{Pick("", "", "-")}{Pick("r0", "r1", "r2", "r3", "c1", pixel ? "v0" : "r1")}{Pick("", "", "_abs")}{Pick("", ".yzwx", ".wzyx", ".x")}";
        string Pair() => random.Next(3) == 0 ? $"{Source1(false).Replace("c10", "r1")}, {Source1(false).Replace("c10", "r0")}" : $"{Source1(false).Replace("c10", "r2")}, {Pick("c1.x", "c1.x", "c1.y", "c1.z", "-c1.y", "c10.x")}";
        string Comparing() => $"{Pick("gt", "eq", "ge", "lt", "ne", "le")} {(_conditions.Count > 2 && random.Next(6) > 0 ? _conditions[random.Next(3)] : Pair())}";
        string Fact() => $"{Pick("", "!")}p0.{Pick("x", "y", "z", "w")}";
        string Plain(bool pixel) => random.Next(9) switch
        {
            0 or 1 or 2 => $"{Pick("", "", "", "(p0) ", $"({Fact()}) ")}add r2, r2, {Pick("c1.y", "c2.x", "c1.w", "r0", "-r1", "r0_abs")}", 3 => $"{Pick("", "(p0) ", $"({Fact()}) ")}mov r3{Pick("", ".x", ".yz")}, {Source4(pixel)}", 4 => $"add r0.{Pick("x", "y", "z", "w")}, r0, -c1.y", 5 => $"mov r{Pick("0", "1")}, {Source4(pixel)}",
            6 => $"cmp r{Pick("2", "3")}, {Source4(pixel)}, r2, {Pick("c2.y", "r1", "-r2")}", 7 when !pixel => $"{Pick("slt", "sge")} r3, {Source4(pixel)}, {Pick("c1.x", "c1.y", "-c1.y", "r1")}", _ => $"setp_{Pick("gt", "eq", "ge", "lt", "ne", "le")} p0{Pick("", ".x", ".yz")}, {Source4(pixel)}, {Pick("c1.x", "c1.x", "c1.y", "r1", "-r0", "r0_abs")}",
        };
        void Lines(StringBuilder text, int depth, bool loop, bool pixel)
        {
            for (var i = 1 + random.Next(3); i > 0; i--)
            {
                var kind = random.Next(8);
                if (loop && kind < 2) text.Append(Pick($" break_{Comparing()}\n", $" breakp {Fact()}\n", $" if_{Comparing()}\n {Plain(pixel)}\n break\n endif\n"));
                else if (depth > 0 && kind is 2 or 3) { text.Append(random.Next(3) == 0 ? $" if {Fact()}\n" : $" if_{Comparing()}\n"); Lines(text, depth - 1, loop, pixel); if (random.Next(2) == 0) { text.Append(" else\n"); Lines(text, depth - 1, loop, pixel); } text.Append(" endif\n"); }
                else if (depth > 0 && kind is 4 or 5) Loop(text, depth, pixel);
                else text.Append(' ').Append(Plain(pixel)).Append('\n');
            }
        }
        void Loop(StringBuilder text, int depth, bool pixel)
        {
            var (open, close) = random.Next(4) == 0 ? ("loop aL, ", "endloop") : ("rep ", "endrep"); text.Append($" {open}i{random.Next(3)}\n"); Lines(text, depth - 1, true, pixel);
            if (random.Next(3) > 0) text.Append(random.Next(4) == 0 ? $" breakp {Fact()}\n" : $" break_{Comparing()}\n"); if (random.Next(3) == 0) text.Append($" {Plain(pixel)}\n"); text.Append($" {close}\n");
        }
        public string Assembler(int number)
        {
            var pixel = random.Next(3) > 0; _conditions.Clear(); for (var i = 0; i < 3; i++) _conditions.Add(Pair());
            var text = new StringBuilder($" def c1, 0, 1, -1, 0.5\n def c2, 2, 100, -0.5, 0.25\n defi i0, {random.Next(4)}, 0, 1, 0\n defi i1, {random.Next(4)}, 1, 1, 0\n defi i2, 3, 0, 2, 0\n dcl_2d s0\n");
            text.Append(pixel ? " dcl_texcoord v0\n" : " dcl_position v0\n dcl_position o0\n dcl_texcoord o1\n mov o0, v0\n").Append(" texldl r0, c12, s0\n texldl r1, c13, s0\n mov r2, c1.y\n mov r3, c11\n").Append($" setp_{Comparing()[..2]} p0, {Source4(false)}, c1.x\n");
            Lines(text, 2, false, pixel); if (!text.ToString().Contains(" end")) Loop(text, 1, pixel);
            text.Append($" if_{Comparing()}\n add r3, r3, r2\n endif\n{Pick("", " (p0) mov r3, r2\n", $" ({Fact()}) add r2, r2, c1.y\n")} add r3, r3, r2\n mov {(pixel ? "oC0" : "o1")}, r3");
            const string Constants = "[10] = <P>; {0}[11] = <Q>; {0}[12] = <PlaceV>; {0}[13] = <PlaceW>; "; string All(string s) => s + Constants.Replace("{0}", s);
            return $"technique Q{number} {{ pass P {{ AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; {All("VertexShaderConstant")}{All("PixelShaderConstant")}{(pixel ? "Sampler[0]" : "Sampler[257]")} = <S>;\n"
                + $"VertexShader = asm {{ vs_3_0\n{(pixel ? " dcl_position v0\n dcl_position o0\n dcl_texcoord o1\n mov o0, v0\n mov o1, c11" : text)} }};\nPixelShader = asm {{ ps_3_0\n{(pixel ? text : " dcl_texcoord v0\n mov oC0, v0")} }}; }} }}\n";
        }
        public string Guard(int number)
        {
            var name = $"Q{number}"; var kind = random.Next(4); var ways = "V = Input(0.25); float4 W = Input(0.75);";
            // t and n: the constants, or something infinite and a zero from the vertex shader, or the product itself.
            var vertex = $"{{ o = p; float4 {ways} t = Q; n = P; " + (kind == 0 ? $"t = {Endless(4)}; n = {Zero(4)}; " : kind == 1 ? "\n" + Guards("t") : "") + "}";
            var pixel = $"{{ float4 {ways} float4 r;\n" + (kind == 1 ? $"r = t{Pick("", " + P", " * Q")};\n" : Guards("r")) + "return r; }";
            return $"void {name}_vs(float4 p : POSITION, out float4 o : POSITION, out float4 t : TEXCOORD0, out float4 n : NORMAL) {vertex}\nfloat4 {name}_ps(float4 t : TEXCOORD0, float4 n : NORMAL) : COLOR {pixel}\n"
                + $"technique {name} {{ pass P {{ AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = compile vs_3_0 {name}_vs(); PixelShader = compile ps_3_0 {name}_ps(); }} }}\n";
        }
        // Arrays read by parameters, by tables and by what is computed from them, all of it on the CPU: only parameters, in the vertex shader.
        string Whole(int depth) => random.Next(depth > 0 ? 14 : 5) switch
        {
            0 or 1 or 2 => "Whole", 3 => $"Pair.{Pick("x", "y", "z")}", 4 => Pick("Three", "(int)Index", "(int)P.x", "(int)Q.y"),
            5 or 6 or 7 => $"Order[{Whole(depth - 1)}]", 8 => $"Again[{Whole(depth - 1)}]", 9 => $"Far[{Whole(depth - 1)}]", 10 or 11 => $"Counts[{Whole(depth - 1)}]",
            12 => $"({Whole(depth - 1)} {Pick("+ 1", "- 1", "+ 2", "% 3", "% 4", "* 2", "* -1")})", _ => $"(int)({Part(depth - 1)} * {Pick("2", "1.3", "1e5", "1e8", "3e9")})",
        };
        string Part(int depth) => random.Next(depth > 0 ? 9 : 4) switch
        {
            0 => "Index", 1 => $"P.{Pick("x", "y", "z")}", 2 => $"Q.{Pick("x", "w")}", 3 => $"Index * {Pick("0.37", "0.1", "1.0001", "1e8")}",
            4 => $"Small[{Whole(depth - 1)}]", 5 or 6 => $"Table[{Whole(depth - 1)}].{Pick("x", "y", "z", "w")}", 7 => $"Parts[{Whole(depth - 1)}]", _ => $"({Part(depth - 1)} {Pick("+ 1", "* 3", "- 0.5")})",
        };
        string Place() => random.Next(4) == 0 ? Part(2) : Whole(3);
        string Read() => random.Next(14) switch
        {
            0 or 1 or 2 or 3 => $"Table[{Place()}]", 4 or 5 => $"Lines[{Place()}]", 6 => $"More[{Place()}]", 7 => $"Rows[{Place()}]", 8 => $"a[{Place()}]", 9 => $"(Small[{Place()}] * P)", 10 => $"float4(Counts[{Place()}], P[{Place()}], Order[{Place()}], Parts[{Place()}])",
            11 => $"Table[{Place()}].{Swizzle(4)}", 12 => $"(Table[{Place()}][{Place()}] + Q)", _ => Pick("P", "Q"),
        };
        public string Indexed(int number)
        {
            var name = $"Q{number}"; var text = new StringBuilder("float4 a[3] = { P, Q, P + Q };\n");
            for (var i = 0; i < 2; i++) text.Append(random.Next(9) switch
            {
                0 or 1 or 2 => $"float4 r{i} = {Read()};\n", 3 => $"float4 r{i} = {Read()} + {Read()};\n", 4 => $"float4 r{i} = {Read()} * {Read()};\n", 5 => $"float4 r{i} = dot({Read()}, {Read()});\n",
                6 => $"float4 r{i} = {Pick("min", "max")}({Read()}, {Read()});\n", 7 => $"float4 r{i} = {Read()} >= {Read()} ? {Read()} : 1;\n", _ => $"float4 r{i} = lerp({Read()}, {Read()}, 0.25);\n",
            });
            return $"void {name}_vs(float4 p : POSITION, out float4 o : POSITION, out float4 t : TEXCOORD0, out float4 n : NORMAL) {{ o = p; {text}t = r0; n = r1; }}\n"
                + $"float4 {name}_ps(float4 t : TEXCOORD0, float4 n : NORMAL) : COLOR {{ return {Pick("t", "t", "n", "t + n * 100")}; }}\n"
                + $"technique {name} {{ pass P {{ AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = compile vs_3_0 {name}_vs(); PixelShader = compile ps_3_0 {name}_ps(); }} }}\n";
        }
        public string Technique(int number)
        {
            if (mode == "index") return Indexed(number); if (mode == "guards") return Guard(number); if (mode == "flow") return Flow(number); if (mode == "asm") return Assembler(number);
            _pool.Clear(); var kind = random.Next(5); var vertex = "VS()"; var text = new StringBuilder(); var name = $"Q{number}";
            if (kind == 0)
            {
                _pool.AddRange(["V", "W", "P", "Q", "Table[1]"]);
                text.Append($"void {name}_vs(float4 p : POSITION, out float4 o : POSITION, out float4 t : TEXCOORD0, out float4 n : NORMAL) {{ o = p; float4 V = Input(0.25); float4 W = Input(0.75);\n{Body(random.Next(1, 4), "s")}t = {Pick([.. _pool])}; n = {Vector()}; }}\n");
                vertex = $"{name}_vs()"; _pool.Clear();
            }
            _pool.AddRange(kind == 1 ? ["P", "Q", "Table[1]", "Table[2]", "P", "Q", "V"] : ["V", "W", "V", "W", "P", "t", "n"]);
            text.Append($"float4 {name}_ps(float4 t : TEXCOORD0, float4 n : NORMAL) : COLOR {{ float4 V = Input(0.25); float4 W = Input(0.75);\n{Body(random.Next(2, 6), "r")}return {Pick([.. _pool.TakeLast(2)])} {Pick("+", "*")} {A(4)}; }}\n");
            return text.Append($"technique {name} {{ pass P {{ AlphaBlendEnable = false; AlphaTestEnable = false; ZEnable = false; CullMode = NONE; VertexShader = compile vs_3_0 {vertex}; PixelShader = compile ps_3_0 {name}_ps(); }} }}\n").ToString();
        }
    }

    /// Per draw: V and W from the texture, P and Q as constants; the constants are always finite.
    static (float[][] V, float[][] W, float[][] P, float[][] Q) Inputs(string kind)
    {
        if (kind is "flow" or "asm")
        {
            // Small binary fractions: sums and products of a few of them are exact on both sides.
            var some = new Random(12); float[] few = [0, 1, -1, 0.5f, -0.5f, 2, -2, 3, 0.25f, -1.5f];
            float[][] Rows() => [.. Enumerable.Range(0, 72).Select(_ => Enumerable.Range(0, 4).Select(_ => few[some.Next(few.Length)]).ToArray())];
            return (Rows(), Rows(), Rows(), Rows());
        }
        if (kind == "guards")
        {
            // Half of all numbers are a zero, in the constants a third.
            var some = new Random(11); float[] ordinary = [1, -1, 0.5f, -2, 3, -7.25f, 0.1f, 0.37f, 65504, 1e-30f], ends = [float.PositiveInfinity, float.NegativeInfinity, float.NaN];
            float[][] Rows(int zeros, int endless) => [.. Enumerable.Range(0, 72).Select(_ => Enumerable.Range(0, 4).Select(_ => some.Next(100) is var k && k < zeros ? (k % 2 == 0 ? 0 : -0f) : k >= 100 - endless ? ends[some.Next(3)] : ordinary[some.Next(ordinary.Length)]).ToArray())];
            return (Rows(50, 12), Rows(50, 12), Rows(34, 0), Rows(34, 0));
        }
        var random = new Random(7); float[] numbers = [0, -0f, 1, -1, 0.5f, -2, 3, -7.25f, 0.1f, 1e-6f, 1e6f, 1e10f, -1e10f, 65504, 1e-30f, 0.37f];
        float[] Row(int huge) { var r = new float[4]; for (var i = 0; i < 4; i++) { do r[i] = numbers[random.Next(numbers.Length)]; while (Math.Abs(r[i]) > 1e5 && huge == 0); } if (random.Next(3) == 0) r[1] = -r[0]; if (random.Next(5) == 0) r[3] = r[2] = r[0]; return r; }
        var finite = Enumerable.Range(0, 40).Select(i => Row(i % 2)).ToArray(); var special = RuleInputs.Values;
        return ([.. finite, .. special], [.. Enumerable.Range(0, 40).Select(i => Row(0)), .. special.Select((_, i) => special[(i + 9) % special.Length])], [.. Enumerable.Range(0, 72).Select(i => Row(i % 4 == 0 ? 1 : 0))], [.. Enumerable.Range(0, 72).Select(i => Row(0))]);
    }

    public static int Run(Gpu gpu, int count, int seed, string kind)
    {
        var (v, w, p, q) = Inputs(kind); var n = v.Length; var maker = new Maker(new Random(seed), kind); var head = kind == "asm" ? AssemblerHead : kind == "index" ? IndexHead : Head; var sources = new List<string>(); int invalid = 0, slow = 0;
        // The compiler refuses some, such as a logarithm of the literal -1; others take their place.
        while (sources.Count < count)
        {
            var one = maker.Technique(sources.Count); if (kind == "flow" && !IsQuick(head.Replace("COUNT", $"{n}") + one)) { slow++; continue; }
            if (Runner.Compiler.Compile(Encoding.UTF8.GetBytes(head.Replace("COUNT", $"{n}") + one)).Code is null) invalid++; else sources.Add(one);
        }
        var parts = 0; int drawn = 0, exact = 0, bad = 0, rounding = 0, refused = 0; var worst = new List<string>(); var software = new Lazy<Gpu>(() => Gpu.Create(true, true));
        foreach (var some in sources.Select((s, i) => (s, i)).Chunk(50))
        {
            var file = Path.Combine(Program.Out, $"random{seed}_{parts++}.fx"); File.WriteAllText(file, head.Replace("COUNT", $"{n}") + string.Concat(some.Select(x => x.s)));
            var code = Runner.Compiler.Compile(File.ReadAllBytes(file)); if (code.Code is null) { Program.Log($"!! {file}: {code.Messages[..Math.Min(500, code.Messages.Length)]}"); refused += some.Length; continue; }
            File.WriteAllBytes(file + "o", code.Code); var effect9 = Dx9.Effect(file + "o", 0x1000); var effect12 = kind == "asm" ? null : FxEffect.Load(file); var cache = new ShaderCache(Path.Combine(Program.Out, "cache"));
            foreach (var (source, i) in some)
            {
                var name = $"Q{i}"; float[] ours;
                float[] Ours(Gpu on)
                {
                    if (effect12 is null) return Draw12(on, PassBridge.Translate(Runner.Compiler.Compile(Encoding.UTF8.GetBytes($"technique T {{ pass P {{ {source[source.IndexOf("VertexShader = asm", StringComparison.Ordinal)..]}")).Code!, [], false, false, cache), new RenderStates { ZEnable = false, CullMode = D3D9Cull.None }, v, w, p, q);
                    var pass = effect12.Techniques.Single(t => t.Name == name).Passes[0];
                    return Draw12(on, PassBridge.Compile(effect12, pass, cache, Runner.Compiler), pass.RenderStates.Apply(new RenderStates { ZEnable = false }), v, w, p, q);
                }
                try { ours = Ours(gpu); } catch (Exception e) when (e is FxException or FormatException) { Program.Log($"!! {name}: {e.Message}"); refused++; continue; }
                var theirs = Draw9(effect9, name, v, w, p, q, 0); drawn++;
                var over = Enumerable.Range(0, theirs.Length).Where(k => !Same(theirs[k], ours[k], Limit)).ToArray();
                if (theirs.Zip(ours).All(x => x.First.Equals(x.Second))) exact++;
                if (over.Length == 0) { Program.Log($"{name} {(theirs.Zip(ours).All(x => x.First.Equals(x.Second)) ? "equal" : "close")}"); continue; }
                // Direct3D 9 against itself with every input changed by one step of a float.
                float[][] nudged = [Draw9(effect9, name, v, w, p, q, 1.2e-7f), Draw9(effect9, name, v, w, p, q, -1.2e-7f), Draw9(effect9, name, v, w, p, q, 2.4e-7f), Draw9(effect9, name, v, w, p, q, -3e-7f)];
                var unexplained = over.Where(k => !nudged.Any(m => Reaches(theirs[k], ours[k], m[k]))).ToArray();
                if (unexplained.Length == 0) { rounding++; Program.Log($"{name} rounding"); continue; }
                Program.Log($"{name} differs in {unexplained.Length}");
                bad++; var special = unexplained.Count(k => !float.IsFinite(theirs[k]) || !float.IsFinite(ours[k]));
                Program.Log($"DIFF {name}: {unexplained.Length} numbers in {unexplained.Select(k => k / 4).Distinct().Count()} of {n} draws ({special} with infinity or NaN)");
                if (gpu.AdapterName != software.Value.AdapterName)
                {
                    // Our shader on the software renderer of Windows, which has no driver that could be at fault.
                    var soft = Ours(software.Value);
                    var (asTheirs, asOurs) = (unexplained.Count(k => Same(theirs[k], soft[k], Limit)), unexplained.Count(k => Same(ours[k], soft[k], Limit)));
                    Program.Log($"{name} on WARP: {asTheirs} as Direct3D 9, {asOurs} as our GPU, of {unexplained.Length}");
                }
                foreach (var k in unexplained.OrderByDescending(k => !float.IsFinite(ours[k]) || !float.IsFinite(theirs[k])).Take(3)) Program.Log($"     draw {k / 4}.{"xyzw"[k % 4]}: D3D9 {Show(theirs[k])} ours {Show(ours[k])}   V {Row(v[k / 4])} W {Row(w[k / 4])} P {Row(p[k / 4])} Q {Row(q[k / 4])}");
                Program.Log("     " + source.Replace("\n", "\n     "));
            }
        }
        var errors = gpu.DebugErrors; if (errors.Count > 0) Program.Log("!! debug layer: " + string.Join(" | ", errors.Take(3)));
        Program.Log($"\n==== SUMMARY {kind}, seed {seed}, {Runner.Compiler.Version}\n{drawn} shaders drawn with {n} inputs each ({invalid} more were no valid HLSL, {slow} took the compiler too long, {refused} refused by us): {exact} equal in every number, {drawn - exact - rounding - bad} within {Limit}, {rounding} over it only by rounding that Direct3D 9 shows against itself, {bad} differ");
        if (software.IsValueCreated) software.Value.Dispose();
        return bad + refused + errors.Count > 0 ? 1 : 0;
    }

    /// Microsoft's compiler can take minutes and all memory for two loops in each other, and cannot be stopped; so it tries them in a process of its own.
    static bool IsQuick(string source)
    {
        var file = Path.Combine(Program.Out, "try.fx"); File.WriteAllText(file, source);
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, ["compile", file]) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        if (process.WaitForExit(3000)) return process.ExitCode == 0;
        process.Kill(); process.WaitForExit(); return false;
    }

    static bool Same(float a, float b, double limit) => a.Equals(b) || (float.IsFinite(a) && Math.Abs((double)a - b) <= Math.Abs((double)a) * limit);
    /// Whether the step moves Direct3D 9's own result about as far as ours is away.
    static bool Reaches(float a, float ours, float moved) => Same(ours, moved, 1e-6) || (float.IsFinite(a) && float.IsFinite(ours) && float.IsFinite(moved) && Math.Abs((double)moved - a) * 4 >= Math.Abs((double)ours - a));
    static string Show(float f) => f.ToString("R", CultureInfo.InvariantCulture);
    static string Row(float[] r) => "(" + string.Join(' ', r.Select(Show)) + ")";
    static float[] Nudge(float[] r, float by) => [.. r.Select(f => f * (1 + by))];
    static byte[] Texels(float[][] v, float[][] w, float by) => MemoryMarshal.AsBytes<float>([.. v.Concat(w).SelectMany(r => Nudge(r, by))]).ToArray();
    static Dictionary<string, float[]> Values(int i, float[][] p, float[][] q, float by) => new() { ["P"] = Nudge(p[i], by), ["Q"] = Nudge(q[i], by), ["Index"] = [i], ["Table"] = [.. Enumerable.Range(0, 16).Select(k => (k * 0.37f) - 2)], ["Whole"] = [i % 4], ["Three"] = [3], ["Counts"] = [3, 0, -2, i % 7, 1], ["Pair"] = [i % 3, i / 3 % 5, 1 - (i % 6)], ["Small"] = [2, -3.75f, i * 0.3f], ["Rows"] = [.. Enumerable.Range(1, 16).Select(k => k * -0.5f)], ["PlaceV"] = [(i + 0.5f) / p.Length, 0.25f, 0, 0], ["PlaceW"] = [(i + 0.5f) / p.Length, 0.75f, 0, 0] };

    static float[] Draw9(nint effect, string technique, float[][] v, float[][] w, float[][] p, float[][] q, float by)
    {
        var n = v.Length; var target = Dx9.Target(n, 1, Rgba32F); var depth = Dx9.Depth(n, 1); var texture = Dx9.Texture(new Tex(n, 2, Rgba32F, 1, Texels(v, w, by)));
        try
        {
            var parameters = Dx9.Params(effect); Dx9.SetTexture(effect, "In", texture); Dx9.Targets([target], depth, [0, 0, n, 1]); Dx9.Clear(7, 0, 1, 0);
            for (var i = 0; i < n; i++)
            {
                foreach (var (name, values) in Values(i, p, q, by)) if (parameters.FirstOrDefault(x => x.Name == name) is { } x) Dx9.Set(effect, x, values);
                Dx9.Targets([target], depth, [i, 0, 1, 1]); Dx9.Draw(effect, technique, "P", [.. States], RuleInputs.Quad, null, 0, 2, 5, null, null, null);
            }
            return MemoryMarshal.Cast<byte, float>(Dx9.Read(target, n * 16)).ToArray();
        }
        finally { Dx9.SetTexture(effect, "In", 0); Dx9.Release(target); Dx9.Release(depth); Dx9.Release(texture); }
    }

    /// The assembler knows no names: the constants have the registers their states give them.
    static void Unnamed(ConstantValues constants, Dictionary<string, float[]> values)
    {
        foreach (var (name, register) in new[] { ("P", 10), ("Q", 11), ("PlaceV", 12), ("PlaceW", 13) })
            if (constants.Registers.Length >= (register + 1) * 4) MemoryMarshal.Cast<float, uint>(values[name].AsSpan(0, 4)).CopyTo(constants.Registers.AsSpan(register * 4));
    }

    static float[] Draw12(Gpu gpu, ShaderPair pair, RenderStates states, float[][] v, float[][] w, float[][] p, float[][] q)
    {
        var n = v.Length; using var input = Dx12.Texture(gpu, new Tex(n, 2, Rgba32F, 1, Texels(v, w, 0))); using var target = gpu.CreateTarget(n, 1, D3D9Format.A32B32G32R32F);
        gpu.Submit(x =>
        {
            x.SetTargets(null, target); x.Clear(ClearParts.Target, default);
            for (var i = 0; i < n; i++)
            {
                x.SetViewport(i, 0, 1, 1); x.SetPipeline(pair, states, Dx12.Layout); var values = Values(i, p, q, 0);
                foreach (var (stage, layout) in new[] { (ShaderStage.Vertex, pair.VsConstants), (ShaderStage.Pixel, pair.PsConstants) }) { var c = layout.CreateValues(); foreach (var e in layout.Entries) e.Write(c, values[e.Name]); if (layout.Entries.Count == 0) Unnamed(c, values); if (layout.Size > 0) x.SetConstants(stage, layout.Register, c.Finish()); }
                foreach (var s in pair.Textures) { x.SetTexture(s.Stage, s.TextureRegister, input); x.SetSampler(s.Stage, s.SamplerRegister, s.States); }
                x.SetVertices<float>(RuleInputs.Quad); x.Draw(PrimitiveTopology.TriangleStrip, 4);
            }
        });
        return MemoryMarshal.Cast<byte, float>(gpu.ReadBack(target)).ToArray();
    }
}
