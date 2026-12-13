// CSS filter: saturate(s) brightness(b) contrast(c), applied in that order (the prototype's art away from Home).
// Compiled with fxc /T ps_3_0 /E main during the Windows build.
sampler2D Input : register(s0);
float4 Grade : register(c0); // x = saturation, y = brightness, z = contrast

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 c = tex2D(Input, uv);
    if (c.a <= 0) return c;
    float3 rgb = c.rgb / c.a;
    float l = dot(rgb, float3(0.2126, 0.7152, 0.0722));
    rgb = lerp(float3(l, l, l), rgb, Grade.x);
    rgb *= Grade.y;
    rgb = (rgb - 0.5) * Grade.z + 0.5;
    return float4(saturate(rgb) * c.a, c.a);
}
