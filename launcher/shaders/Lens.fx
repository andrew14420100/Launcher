// Liquid glass lens, the same model as the approved prototype (lensMap + lensFilter):
// the backdrop (already blurred) is bent toward the centre near the rim of a rounded rectangle,
// strongest at the edge, then saturated; with Ca > 0 red is bent a few percent more (colour fringe on the rim only).
// Compiled with fxc /T ps_3_0 /E main during the Windows build.
sampler2D Backdrop : register(s0);
float4 Size : register(c0);     // x,y = element size in px
float4 Shape : register(c1);    // x = corner radius, y = bezel width, z = displacement scale (px), w = saturation
float4 Fringe : register(c2);   // x = chromatic aberration (0..0.1), y = brightness (0 = unchanged)

float sdf(float2 p)
{
    float2 h = Size.xy * 0.5;
    float r = min(Shape.x, min(h.x, h.y));
    float2 q = abs(p - h) - (h - r);
    return length(max(q, 0)) + min(max(q.x, q.y), 0) - r;
}

float3 saturate3(float3 c, float s)
{
    float l = dot(c, float3(0.2126, 0.7152, 0.0722));
    return lerp(float3(l, l, l), c, s);
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = uv * Size.xy;
    float dist = -sdf(p);
    float2 v = 0;
    if (dist > 0 && dist < Shape.y)
    {
        float2 n = float2(sdf(p + float2(1, 0)) - sdf(p - float2(1, 0)), sdf(p + float2(0, 1)) - sdf(p - float2(0, 1)));
        float l = max(length(n), 1e-4);
        float k = pow(1 - dist / Shape.y, 2.2);
        v = -n / l * k;
    }
    // feDisplacementMap: offset = scale * (channel - 0.5), the map stores 0.5 + v / 2
    float2 off = v * 0.5 * Shape.z / Size.xy;
    float4 c = tex2D(Backdrop, uv + off);
    if (Fringe.x > 0)
    {
        float4 r = tex2D(Backdrop, uv + off * (1 + Fringe.x));
        c.r = r.r;
    }
    c.rgb = saturate3(c.rgb, Shape.w);
    if (Fringe.y > 0) c.rgb *= Fringe.y;
    return c;
}
