float4x4 Projection;
float3 LightPosition;
float3 LightDirection;
float4 LightShape; // reciprocal beam length, lens scattering radius, beam radius growth, beam view attenuation
float3 LightColor;
float3 Medium; // density, local extinction, foreground optical depth
float AxialBlend;

struct FogVertex
{
    float4 Position : SV_POSITION;
    float3 ViewPosition : TEXCOORD0;
    float SliceThickness : TEXCOORD1;
};

FogVertex VS(float3 position : POSITION0, float2 sampling : TEXCOORD0)
{
    FogVertex output;
    output.Position = mul(float4(position, 1), Projection);
    output.ViewPosition = position;
    output.SliceThickness = sampling.x;
    return output;
}

float4 ShadeFog(float3 viewPosition, float sliceThickness, float3 position, float3 direction, float4 shape, float3 color, bool headlight)
{
    float3 delta = viewPosition - position;
    float distanceSquared = dot(delta, delta);
    float along = dot(delta, direction);
    float beamProgress = saturate(along * shape.x);
    float radius = shape.y + shape.z * beamProgress;
    float inverseRadius = rcp(radius);
    float radialSquared = (distanceSquared - along * along) * inverseRadius * inverseRadius;
    float edge = saturate(1 - radialSquared);
    float remaining = 1 - beamProgress;
    // Use a rounded tail before the geometric cutoff. A visible core fades into the fog along both axes.
    float feather = smoothstep(0, headlight ? 0.54f : 0.57f, remaining - 0.14f * radialSquared);
    float radial = edge * edge;
    float beam = radial * remaining * feather / (1 + 2 * radius);
    float lensEdge = saturate(1 - distanceSquared / (shape.y * shape.y));
    float beamStart = smoothstep(0, shape.y * (headlight ? 0.8f : 1.15f), along);
    float lens = lensEdge * lensEdge;
    float profile = lerp(lens, beam * shape.w, beamStart);

    float lightDistance = sqrt(distanceSquared);
    float viewDistance = length(viewPosition);
    // Slight forward scattering keeps lights facing the camera stronger than their side view.
    float phaseCos = dot(delta, -viewPosition) / max(lightDistance * viewDistance, 0.0001f);
    float phase = 0.87f + 0.21f * phaseCos;
    // The local volumes are short. Use the foreground profile with the two path
    // lengths combined to keep the additive pass within the Reach shader budget.
    float pathLength = lightDistance + viewDistance;
    if (headlight)
    {
        // The aerosol phase function is forward-biased with a soft backscatter floor.
        phase = 0.985f + 0.385f * phaseCos;
    }
    float transmission = exp2(-Medium.y * pathLength - Medium.z * saturate(pathLength / 29.0f));
    // The spacing is along the view axis; correct it for off-axis rays in wide camera views.
    float sampleLength = sliceThickness * viewDistance / max(-viewPosition.z, 0.01f);
    float scattering = Medium.x * sampleLength * transmission * profile * phase;
    return float4(color * scattering, 0);
}

float4 PS(FogVertex input) : COLOR0
{
    return ShadeFog(input.ViewPosition, input.SliceThickness, LightPosition, LightDirection, LightShape, LightColor, false);
}

float4 HeadlightPS(FogVertex input) : COLOR0
{
    return ShadeFog(input.ViewPosition, input.SliceThickness, LightPosition, LightDirection, LightShape, LightColor, true);
}

struct BatchFogVertex
{
    float4 Position : SV_POSITION;
    float3 ViewPosition : TEXCOORD0;
    float SliceThickness : TEXCOORD1;
    float3 LightPosition : TEXCOORD2;
    float3 LightDirection : TEXCOORD3;
    float4 LightShape : TEXCOORD4;
    float3 LightColor : TEXCOORD5;
};

BatchFogVertex BatchVS(float3 position : POSITION0, float thickness : TEXCOORD0,
    float3 lightPosition : TEXCOORD1, float3 lightDirection : TEXCOORD2,
    float4 lightShape : TEXCOORD3, float3 lightColor : TEXCOORD4)
{
    BatchFogVertex output;
    output.Position = mul(float4(position, 1), Projection);
    output.ViewPosition = position;
    output.SliceThickness = thickness;
    output.LightPosition = lightPosition;
    output.LightDirection = lightDirection;
    output.LightShape = lightShape;
    output.LightColor = lightColor;
    return output;
}

float4 BatchPS(BatchFogVertex input) : COLOR0
{
    return ShadeFog(input.ViewPosition, input.SliceThickness, input.LightPosition,
        input.LightDirection, input.LightShape, input.LightColor, false);
}

technique FogLight
{
    pass P0
    {
        VertexShader = compile vs_4_0_level_9_1 VS();
        PixelShader = compile ps_4_0_level_9_1 PS();
    }
}

technique HeadlightFog
{
    pass P0
    {
        VertexShader = compile vs_4_0_level_9_1 VS();
        PixelShader = compile ps_4_0_level_9_1 HeadlightPS();
    }
}

technique RouteFogBatch
{
    pass P0
    {
        VertexShader = compile vs_4_0_level_9_1 BatchVS();
        PixelShader = compile ps_4_0_level_9_1 BatchPS();
    }
}

float3 CabHeadlightScattering(FogVertex input, bool detailed)
{
    float3 delta = input.ViewPosition - LightPosition;
    float distanceSquared = dot(delta, delta);
    float along = dot(delta, LightDirection);
    float progress = saturate(along * LightShape.x);
    float radius = LightShape.y + LightShape.z * progress;
    float inverseRadius = rcp(radius);
    float radialSquared = (distanceSquared - along * along) * inverseRadius * inverseRadius;
    float edge = saturate(1 - radialSquared);
    float remaining = 1 - progress;
    float tail = detailed ? smoothstep(0, lerp(0.54f, 0.70f, AxialBlend),
        remaining - 0.14f * radialSquared * (1 - AxialBlend)) : smoothstep(0, 0.70f, remaining);
    float start = smoothstep(0, LightShape.y * 0.8f, along);
    float lensEdge = saturate(1 - distanceSquared / (LightShape.y * LightShape.y));
    float beam = edge * edge * remaining * tail * LightShape.w / (1 + 2 * radius);
    float profile = detailed ? lerp(lensEdge * lensEdge * (1 - AxialBlend), beam, start) : beam * start;

    float lightDistance = sqrt(distanceSquared);
    float viewDistance = length(input.ViewPosition);
    float phaseCos = dot(delta, -input.ViewPosition) / max(lightDistance * viewDistance, 0.0001f);
    float phase = 0.985f + 0.385f * phaseCos;
    float pathLength = lightDistance + viewDistance;
    float transmission = exp2(-Medium.y * pathLength - Medium.z * saturate(pathLength / 29.0f));
    float sampleLength = input.SliceThickness * viewDistance / max(-input.ViewPosition.z, 0.01f);
    return LightColor * (Medium.x * sampleLength * transmission * profile * phase);
}

float4 CabHeadlightReachPS(FogVertex input) : COLOR0
{
    return float4(CabHeadlightScattering(input, false), 0);
}

float4 CabHeadlightPS(FogVertex input) : COLOR0
{
    float3 scattering = CabHeadlightScattering(input, true);

    // Each slice is blended into an 8-bit buffer. Dither the sub-byte energy
    // before blending so the blue channel cannot form a hard quantization band.
    float noise = frac(52.9829189f * frac(dot(input.Position.xy, float2(0.06711056f, 0.00583715f))
        + input.ViewPosition.z * 0.3183099f));
    float3 dithered = floor(scattering * 255.0f + noise) / 255.0f;
    return float4(lerp(scattering, dithered, AxialBlend), 0);
}

technique CabHeadlightFog
{
    pass P0
    {
        VertexShader = compile vs_4_0_level_9_1 VS();
        PixelShader = compile ps_4_0 CabHeadlightPS();
    }
}

technique CabHeadlightFogReach
{
    pass P0
    {
        VertexShader = compile vs_4_0_level_9_1 VS();
        PixelShader = compile ps_4_0_level_9_1 CabHeadlightReachPS();
    }
}