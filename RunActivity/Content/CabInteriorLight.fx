// Surface lighting on the owning cab geometry. The scene lighting buffers never see these lamps.
float4x4 World, View, Projection, MeshToCab;
float4 PositionRange[4], DirectionCone[4], LampColor[4];
float AlphaCutoff, ZBias;
float3 CabMin, CabMax;
texture Surface;
sampler Albedo = sampler_state { Texture = (Surface); };

struct VSIn { float4 p : POSITION; float2 uv : TEXCOORD0; float3 n : NORMAL; };
struct VSOut { float4 p : POSITION; float2 uv : TEXCOORD0; float3 cab : TEXCOORD1; float3 n : TEXCOORD2; };
VSOut VS(VSIn v)
{
    VSOut o;
    o.p = mul(mul(mul(v.p, World), View), Projection);
    o.p.z -= ZBias * saturate(v.uv.x) / 1000;
    o.cab = mul(v.p, MeshToCab).xyz;
    o.n = mul(v.n, (float3x3)MeshToCab);
    o.uv = v.uv;
    return o;
}

float3 Lamp(VSOut v, float3 normal, uniform int i)
{
    float3 delta = v.cab - PositionRange[i].xyz;
    float d2 = max(dot(delta, delta), 0.000001);
    float3 ray = delta * rsqrt(d2);
    float cosine = DirectionCone[i].w;
    float spot = saturate((dot(ray, DirectionCone[i].xyz) - cosine) / max(0.001, (1 - cosine) * 0.24));
    float edge = saturate(1 - d2 * PositionRange[i].w * PositionRange[i].w);
    return LampColor[i].rgb * (edge * edge * spot * saturate(dot(-ray, normal)));
}
float4 PS(VSOut v, uniform bool batch) : COLOR0
{
    clip(min(v.cab - CabMin, CabMax - v.cab));
    float4 albedo = tex2D(Albedo, v.uv);
    clip(albedo.a - AlphaCutoff);
    float3 normal = normalize(v.n);
    float3 light = Lamp(v, normal, 0);
    if (batch) light += Lamp(v, normal, 1) + Lamp(v, normal, 2) + Lamp(v, normal, 3);
    return float4(albedo.rgb * light, 1);
}
float4 One(VSOut v) : COLOR0 { return PS(v, false); }
float4 Four(VSOut v) : COLOR0 { return PS(v, true); }
technique SingleLamp
{
    pass P0 { VertexShader = compile vs_4_0_level_9_1 VS(); PixelShader = compile ps_4_0_level_9_1 One(); }
}
technique FourLamps
{
    pass P0 { VertexShader = compile vs_4_0_level_9_3 VS(); PixelShader = compile ps_4_0_level_9_3 Four(); }
}
