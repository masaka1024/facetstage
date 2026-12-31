#:project ../../src/FacetStage.Formats/FacetStage.Formats.csproj

// Draws what stands for MMD's shared toon textures: dotnet run tools/toons/MakeToons.cs <folder>
//
// MMD's own files are not copied and were not looked at. A toon goes from the lit side at the top to the shadow at the bottom.
// The shadow colours of 1 to 6 are what MMD hands to its shaders in the recordings of ミク and 巡音ルカ (times 256).
// The bands of 5 and 6 are solved from the recorded picture of 巡音ルカ without self shadow: each pixel divided by the
// colour it would have without a toon, put at the place of the toon that it reads. No pixel there shows 4, so that where it
// changes is CHOSEN like in 1 to 3. No recording has 7 to 10, commonly described as white.
using FacetStage.Formats;

const int size = 32;
var white = new Color(255, 255, 255);
(int Row, Color Color)[][] toons =
[
    Step(new Color(205, 205, 205)),
    Step(new Color(245, 225, 225)),
    Step(new Color(154, 154, 154)),
    Step(new Color(248, 239, 235)),
    [
        (0, white), (20, new(255, 254, 252)), (21, new(255, 249, 246)), (22, new(254, 243, 238)), (23, new(254, 237, 230)),
        (24, new(254, 233, 224)), (25, new(254, 232, 223)),
    ],
    [
        (0, new(255, 237, 97)), (8, new(255, 239, 112)), (9, new(255, 249, 205)), (11, new(255, 239, 112)), (12, new(255, 237, 97)),
        (22, new(253, 235, 94)), (23, new(235, 214, 64)), (24, new(210, 188, 27)), (25, new(196, 174, 6)), (26, new(195, 172, 3)),
    ],
    [(0, white)],
    [(0, white)],
    [(0, white)],
    [(0, white)],
];

for (var i = 0; i < toons.Length; i++)
{
    PngWriter.Save(Path.Combine(args[0], $"toon{i + 1:00}.png"), Draw(toons[i]));
}

/// <summary>White above the middle, where the surface turns away from the light, one colour below.</summary>
(int, Color)[] Step(Color shadow) => [(0, white), (size / 2, shadow)];

/// <summary>Rows from top to bottom, each colour reaching down to the next one.</summary>
static Image Draw((int Row, Color Color)[] bands)
{
    var rgba = new byte[size * size * 4];
    for (var y = 0; y < size; y++)
    {
        var color = bands.Last(band => band.Row <= y).Color;
        for (var x = 0; x < size; x++)
        {
            Span<byte> pixel = [color.R, color.G, color.B, 255];
            pixel.CopyTo(rgba.AsSpan(((y * size) + x) * 4));
        }
    }

    return new Image(size, size, rgba);
}

internal readonly record struct Color(byte R, byte G, byte B);
