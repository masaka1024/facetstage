// Marks for whoever edits: each one is a rectangle in which every pixel asks how far away the shape is.

struct Corner
{
    float4 Place : POSITION;    // x and y in the picture, then the kind and the width of the line
    float4 Ends : TEXCOORD0;    // A and B
    float4 Third : TEXCOORD1;   // C, the radius, and 1 for a dark edge
    float4 Color : TEXCOORD2;
};

struct Pixel
{
    float4 Position : SV_Position;
    nointerpolation float2 Kind : TEXCOORD3;
    nointerpolation float4 Ends : TEXCOORD0;
    nointerpolation float4 Third : TEXCOORD1;
    nointerpolation float4 Color : TEXCOORD2;
};

Pixel vs(Corner corner)
{
    Pixel pixel;
    pixel.Position = float4(corner.Place.xy, 0, 1);
    pixel.Kind = corner.Place.zw;
    pixel.Ends = corner.Ends;
    pixel.Third = corner.Third;
    pixel.Color = corner.Color;
    return pixel;
}

float ToLine(float2 p, float2 a, float2 b)
{
    float2 way = b - a;
    return length(p - a - way * saturate(dot(p - a, way) / max(dot(way, way), 1e-6)));
}

float Side(float2 p, float2 a, float2 b)
{
    return (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
}

float4 ps(Pixel pixel) : SV_Target
{
    // The middle of the pixel. Negative distances are inside.
    float2 p = pixel.Position.xy;
    float2 a = pixel.Ends.xy, b = pixel.Ends.zw, c = pixel.Third.xy;
    float radius = pixel.Third.z, halfWidth = pixel.Kind.y / 2;
    float edge = 1.25 * pixel.Third.w;
    float away;
    if (pixel.Kind.x < 0.5)
    {
        away = ToLine(p, a, b) - halfWidth;
    }
    else if (pixel.Kind.x < 1.5)
    {
        away = abs(length(p - a) - radius) - halfWidth;
    }
    else if (pixel.Kind.x < 2.5)
    {
        away = length(p - a) - radius;
    }
    else if (pixel.Kind.x < 3.5)
    {
        float3 sides = float3(Side(p, a, b), Side(p, b, c), Side(p, c, a));
        bool isInside = all(sides >= 0) || all(sides <= 0);
        away = min(min(ToLine(p, a, b), ToLine(p, b, c)), ToLine(p, c, a)) * (isInside ? -1 : 1);
    }
    else
    {
        float2 beside = max(a - p, p - b);
        away = max(beside.x, beside.y);
        edge = 0;
    }

    // The dark edge lies only where the shape does not, so that nothing of it shines through.
    float shape = saturate(0.5 - away) * pixel.Color.a;
    float around = (saturate(0.5 - (away - edge)) - saturate(0.5 - away)) * 0.6 * pixel.Color.a;
    return float4(pixel.Color.rgb * shape, shape + around);
}
