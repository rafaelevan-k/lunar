// A rounded pane of glass: what is behind it (already blurred) is bent near the edge, tinted, and gets a light rim.
sampler2D Behind : register(s0);
float4 Shape : register(c0);   // width, height, corner radius, width of the bent edge
float4 Look : register(c1);    // how far the edge bends, strength of the rim, one pixel, unused
float4 Tint : register(c2);    // colour, and how solid it is

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = (uv - 0.5) * Shape.xy;
    float2 q = abs(p) - Shape.xy * 0.5 + Shape.z;
    float2 o = max(q, 0);
    float corner = length(o);
    float inside = Shape.z - corner - min(max(q.x, q.y), 0);          // distance to the edge, positive inside
    float2 n = (corner > 0.001 ? o / max(corner, 0.001) : (q.x > q.y ? float2(1, 0) : float2(0, 1))) * sign(p);
    float t = saturate(1 - inside / Shape.w);
    float bend = Look.x * t * t * t;
    float3 c = tex2D(Behind, uv - n * bend / Shape.xy).rgb;
    c = lerp(c, Tint.rgb, Tint.a);
    float rim = saturate(1 - abs(inside - Look.z) / (Look.z * 1.5));
    float light = 0.35 + 0.65 * abs(dot(n, float2(0.5, 0.866)));       // brightest at the top and the bottom
    c += Look.y * (rim * light + t * t * 0.12);
    float alpha = saturate(inside / Look.z);
    return float4(saturate(c) * alpha, alpha);
}
