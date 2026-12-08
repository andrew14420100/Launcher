// The prototype's light over the world: a 120deg gradient c3 -> c1 (55%) -> c2 laid with mix-blend-mode soft-light,
// and a fine white grain laid with overlay. Amounts 0 switch either off.
// Compiled with fxc /T ps_3_0 /E main during the Windows build.
sampler2D Input : register(s0);
float4 Size : register(c0);   // x,y = size in px, z = tint opacity, w = grain opacity
float4 C3 : register(c1);
float4 C1 : register(c2);
float4 C2 : register(c3);

float3 softLight(float3 b, float3 s)
{
    float3 d = b <= 0.25 ? ((16 * b - 12) * b + 4) * b : sqrt(b);
    return s <= 0.5 ? b - (1 - 2 * s) * b * (1 - b) : b + (2 * s - 1) * (d - b);
}

float hash(float2 p)
{
    p = frac(p * float2(0.1031, 0.1030));
    p += dot(p, p.yx + 33.33);
    return frac((p.x + p.y) * p.x);
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 c = tex2D(Input, uv);
    if (c.a <= 0) return c;
    float3 b = c.rgb / c.a;
    float2 p = uv * Size.xy;
    if (Size.z > 0)
    {
        float2 dir = float2(0.8660254, 0.5);
        float len = abs(Size.x * dir.x) + abs(Size.y * dir.y);
        float t = saturate(dot(p - Size.xy * 0.5, dir) / len + 0.5);
        float3 g = t < 0.55 ? lerp(C3.rgb, C1.rgb, t / 0.55) : lerp(C1.rgb, C2.rgb, (t - 0.55) / 0.45);
        b = lerp(b, softLight(b, g), Size.z);
    }
    if (Size.w > 0)
    {
        // feTurbulence fractalNoise at a 0.9 base frequency, white with 0.9 of the noise as alpha: two octaves of value noise
        float2 q = floor(p);
        float n = 0.65 * hash(q) + 0.35 * hash(floor(p * 0.5) + 17.0);
        float a = 0.9 * n * Size.w;
        float3 o = b <= 0.5 ? 2 * b : 1;
        b = lerp(b, o, a);
    }
    return float4(saturate(b) * c.a, c.a);
}
