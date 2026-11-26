float4x4 Projection;
float3 LightPosition;
float3 LightDirection;
float4 LightShape; // reciprocal beam length, lens scattering radius, beam radius growth, beam view attenuation
float3 LightColor;
float3 Medium; // density, local extinction, foreground optical depth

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

float4 PS(FogVertex input) : COLOR0
{
    float3 delta = input.ViewPosition - LightPosition;
    float distanceSquared = dot(delta, delta);
    float along = dot(delta, LightDirection);
    float beamProgress = saturate(along * LightShape.x);
    float radius = LightShape.y + LightShape.z * beamProgress;
    float inverseRadius = rcp(radius);
    float radialSquared = (distanceSquared - along * along) * inverseRadius * inverseRadius;
    float edge = saturate(1 - radialSquared);
    float remaining = 1 - beamProgress;
    // The outer part blends away earlier, so the beam ends in a soft rounded falloff.
    float tail = smoothstep(0, 0.43f, remaining - 0.23f * radialSquared);
    float beam = edge * edge * remaining * tail / (1 + 2 * radius);
    float lensEdge = saturate(1 - distanceSquared / (LightShape.y * LightShape.y));
    float beamStart = smoothstep(0, LightShape.y * 0.8f, along);
    float profile = lerp(lensEdge * lensEdge, beam * LightShape.w, beamStart);

    float lightDistance = sqrt(distanceSquared);
    float viewDistance = length(input.ViewPosition);
    // Slight forward scattering keeps lights facing the camera stronger than their side view.
    float phaseCos = dot(delta, -input.ViewPosition) / max(lightDistance * viewDistance, 0.0001f);
    float phase = 0.775f + 0.225f * phaseCos;
    // The local volumes are short. Use the foreground profile with the two path
    // lengths combined to keep the additive pass within the Reach shader budget.
    float pathLength = lightDistance + viewDistance;
    float transmission = exp2(-Medium.y * pathLength - Medium.z * saturate(pathLength / 29.0f));
    // The spacing is along the view axis; correct it for off-axis rays in wide camera views.
    float sampleLength = input.SliceThickness * viewDistance / max(-input.ViewPosition.z, 0.01f);
    float scattering = Medium.x * sampleLength * transmission * profile * phase;
    return float4(LightColor * scattering, 0);
}

technique FogLight
{
    pass P0
    {
        VertexShader = compile vs_4_0_level_9_1 VS();
        PixelShader = compile ps_4_0_level_9_1 PS();
    }
}
