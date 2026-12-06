// COPYRIGHT 2026 by the Open Rails project.
// 
// This file is part of Open Rails.
// 
// Open Rails is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

////////////////////////////////////////////////////////////////////////////////
//                        W A T E R   S H A D E R                             //
////////////////////////////////////////////////////////////////////////////////

// Global matrices
float4x4 World;
float4x4 View;
float4x4 Projection;

// Lighting & environment
float3 LightVector;     // Sun direction vector (normalized)
float3 SunColor;        // Direct sun light color
float4 Fog;             // x,y,z = fog color, w = fog reciprocal distance (1 / visibility)
float3 ViewerPos;       // Camera position in world space

// Water parameters
float Time;             // Elapsed time for wave animation
float4 DeepWaterColor;  // Deep murky water tint (r, g, b, a)
float4 ShallowWaterColor;// Shallow water tint (r, g, b, a)
float WaveScale;        // Scale of wave normal coordinates
float WaveSpeed;        // Speed of wave ripple movement
float DistortionScale;  // Ripple distortion strength on reflection
float FresnelPower;     // Fresnel exponent
float FresnelBias;      // Minimum reflectance at normal incidence
float SpecularPower;    // Sun specular sharpness
float4x4 ReflectionProjection;
float HasReflection;    // 1.0 if planar reflection is active, 0.0 for fallback sky
float RainIntensity;    // Rain ripple intensity (0.0 = no rain, 1.0 = heavy rain)

// Textures and samplers
texture BaseTexture;
sampler BaseSampler = sampler_state
{
    Texture = (BaseTexture);
    MagFilter = Linear;
    MinFilter = Linear;
    MipFilter = Linear;
    AddressU = Wrap;
    AddressV = Wrap;
};

texture NormalMapTexture;
sampler NormalSampler = sampler_state
{
    Texture = (NormalMapTexture);
    MagFilter = Linear;
    MinFilter = Linear;
    MipFilter = Linear;
    AddressU = Wrap;
    AddressV = Wrap;
};

texture ReflectionTexture;
sampler ReflectionSampler = sampler_state
{
    Texture = (ReflectionTexture);
    MagFilter = Linear;
    MinFilter = Linear;
    MipFilter = Linear;
    AddressU = Clamp;
    AddressV = Clamp;
};

struct VERTEX_INPUT
{
    float4 Position   : POSITION0;
    float2 TexCoords  : TEXCOORD0;
    float3 Normal     : NORMAL;

};

struct VERTEX_OUTPUT
{
    float4 Position     : SV_POSITION;
    float4 WorldPos     : TEXCOORD0; // xyz = world pos, w = fog factor
    float2 TexCoords    : TEXCOORD1;
    float4 ProjTexCoord : TEXCOORD2; // Screen-space projective coords for reflection
};

VERTEX_OUTPUT VSWater(in VERTEX_INPUT In)
{
    VERTEX_OUTPUT Out = (VERTEX_OUTPUT)0;

    float4 worldPos = mul(In.Position, World);
    float4 viewPos  = mul(worldPos, View);
    float4 projPos  = mul(viewPos, Projection);

    Out.Position = projPos;
    Out.WorldPos.xyz = worldPos.xyz;

    // Fog fade (same formula as Open Rails SceneryShader)
    float dist = length(worldPos.xyz - ViewerPos);
    Out.WorldPos.w = saturate((2.0 / (1.0 + exp(dist * Fog.w * -2.0))) - 1.0);

    Out.TexCoords = In.TexCoords;

    // Screen-space projective texture coordinates for planar reflection
    // In clip space: X in [-W, W], Y in [-W, W]
    // We map X to [0, W] and invert Y to map from NDC [-1, 1] to UV [0, 1]
    float4 reflectionPos = mul(worldPos, ReflectionProjection);
    Out.ProjTexCoord = float4(0.5f * (reflectionPos.x + reflectionPos.w),
        0.5f * (reflectionPos.w - reflectionPos.y), reflectionPos.zw);

    return Out;
}

// =========================================================================
// PROCEDURAL RAINDROP WATER RIPPLES & CONCENTRIC IMPACT RINGS
// =========================================================================

#include "WaterRainRipples.fxh"

float4 PSWater(in VERTEX_OUTPUT In) : COLOR0
{
    float dist = In.ProjTexCoord.w;
    
    // Natural distance attenuation: strong, crisp micro-ripples nearby, rolling swells visible out to 2500m+
    float closeAtten = 1.0f / (1.0f + dist * 0.003f);
    float midAtten   = 1.0f / (1.0f + dist * 0.0008f);

    // 1. Multi-octave organic wave animation with trigonometric phase interference
    float2 worldXZ = In.WorldPos.xz;

    // Phase modulation breaks linear texture sliding, giving organic undulating wave swell motion
    float2 phaseA = float2(
        sin(worldXZ.y * (WaveScale * 0.45f) + Time * (WaveSpeed * 1.8f)),
        cos(worldXZ.x * (WaveScale * 0.55f) - Time * (WaveSpeed * 1.4f))
    ) * 0.12f;

    float2 phaseB = float2(
        cos(worldXZ.y * (WaveScale * 1.1f) - Time * (WaveSpeed * 2.2f)),
        sin(worldXZ.x * (WaveScale * 0.95f) + Time * (WaveSpeed * 1.9f))
    ) * 0.08f;

    // Layer 1: Primary wind-driven rolling swells (dominant wave direction)
    float2 uv1 = worldXZ * (WaveScale * 0.75f) + float2(Time * WaveSpeed, Time * (WaveSpeed * 0.40f)) + phaseA;

    // Layer 2: Medium cross-chop waves angled at ~60 degrees (interfering crests)
    float2 uv2 = worldXZ * (WaveScale * 1.85f) + float2(-Time * (WaveSpeed * 0.85f), Time * (WaveSpeed * 0.90f)) + phaseB;

    // Layer 3: High-frequency surface ripples (lively capillary motion)
    float2 uv3 = worldXZ * (WaveScale * 4.4f) + float2(Time * (WaveSpeed * 1.35f), -Time * (WaveSpeed * 1.15f));

    // Layer 4: Shimmering micro-facets (creates fine animated water glitter)
    float2 uv4 = worldXZ * (WaveScale * 9.2f) - float2(Time * (WaveSpeed * 1.9f), Time * (WaveSpeed * 1.75f));

    float3 n1 = tex2D(NormalSampler, uv1).rgb * 2.0f - 1.0f;
    float3 n2 = tex2D(NormalSampler, uv2).rgb * 2.0f - 1.0f;
    float3 n3 = tex2D(NormalSampler, uv3).rgb * 2.0f - 1.0f;
    float3 n4 = tex2D(NormalSampler, uv4).rgb * 2.0f - 1.0f;

    // Zero-mean sampled slopes: cancel residual DC offset so waves oscillate symmetrically around zero
    float2 s1 = n1.xy - float2(0.00392f, 0.00392f);
    float2 s2 = n2.xy - float2(0.00392f, 0.00392f);
    float2 s3 = n3.xy - float2(0.00392f, 0.00392f);
    float2 s4 = n4.xy - float2(0.00392f, 0.00392f);

    // Calculate procedural rain ripple effects when raining
    float rainDistAtten = smoothstep(180.0f, 6.0f, dist);
    float splashLuma = 0.0f;
    float2 rainRipples = float2(0.0f, 0.0f);
    if (RainIntensity > 0.005f)
    {
        rainRipples = CalculateWaterRainSplashes(worldXZ, Time, RainIntensity, splashLuma) * rainDistAtten;
    }

    // Combine wave octaves into a rich 3D slope with zero net bias
    float2 swellSlope  = (s1 * 0.75f + s2 * 0.60f) * midAtten;
    float2 rippleSlope = (s3 * 0.45f + s4 * 0.30f) * closeAtten;
    float2 totalSlope  = swellSlope + rippleSlope + rainRipples * 0.72f;

    // World-space water normal (horizontal plane is XZ, normal points +Y)
    float3 worldNormal = normalize(float3(totalSlope.x * 1.4f, 1.0f, totalSlope.y * 1.4f));

    // 2. View direction
    float3 viewDir = normalize(ViewerPos - In.WorldPos.xyz);

    // 3. Fresnel factor (Schlick approximation with wave modulation)
    float NdotV = saturate(dot(worldNormal, viewDir));
    float fresnel = FresnelBias + (1.0f - FresnelBias) * pow(1.0f - NdotV, FresnelPower);

    // 4. Sample planar reflection with prominent dynamic wave ripple distortion
    float2 screenUV = In.ProjTexCoord.xy / max(0.0001f, In.ProjTexCoord.w);
    
    // Project normal perturbation into screen-space view plane
    float3 rippleDev = float3(worldNormal.x, 0.0f, worldNormal.z);
    float2 viewRipple = mul(float4(rippleDev, 0.0f), View).xy;
    
    float reflDistFade = 1.0f / (1.0f + dist * 0.0025f);
    float rainDistortBoost = 1.0f + RainIntensity * 0.65f;
    float2 perturbedUV = screenUV + float2(viewRipple.x, -viewRipple.y) * (DistortionScale * rainDistortBoost * reflDistFade);
    // Reproject the last capture and fade uncovered edges into the sky.
    float skyGrad = saturate(viewDir.y + worldNormal.y * 0.1f);
    float3 baseSky = lerp(Fog.rgb * 1.05f, float3(0.50f, 0.68f, 0.85f), skyGrad);
    float3 rainSky = lerp(baseSky, float3(0.40f, 0.46f, 0.52f), saturate(RainIntensity * 0.6f));
    float3 reflectionColor = rainSky;
    [branch] if (HasReflection > 0.5f && In.ProjTexCoord.w > 0.001f)
    {
        float2 uv = perturbedUV + rainRipples * (0.005f * RainIntensity);
        float edge = min(min(uv.x, uv.y), min(1 - uv.x, 1 - uv.y));
        reflectionColor = lerp(rainSky, tex2D(ReflectionSampler, saturate(uv)).rgb, smoothstep(0, 0.025f, edge));
    }

    // 5. Deep water body color modulated with route base texture
    float4 baseTex = tex2D(BaseSampler, In.TexCoords);
    float3 rainyTone = float3(0.02f, 0.05f, 0.07f);
    float3 murkyWater = lerp(DeepWaterColor.rgb, baseTex.rgb * 0.35f, 0.25f);
    murkyWater = lerp(murkyWater, rainyTone, saturate(RainIntensity * 0.45f));

    // 6. Blend water body and distorted reflection by Fresnel
    float3 finalColor = lerp(murkyWater, reflectionColor, saturate(fresnel));

    // 7. Dynamic sun specular glint path & lively surface glitter
    float3 lightDir = normalize(LightVector);
    float3 halfVec = normalize(lightDir + viewDir);
    float NdotH = saturate(dot(worldNormal, halfVec));

    // Multi-lobe specular: broad wave crest gloss + intense dancing sun sparkles
    float specBroad = pow(NdotH, 20.0f) * 0.35f;
    float specGlint = pow(NdotH, max(60.0f, SpecularPower)) * 1.5f;
    float specSparkle = pow(NdotH, 320.0f) * 4.5f;
    
    // In rain, specular sparkles from raindrop ripples
    float specRain = pow(NdotH, 60.0f) * (RainIntensity * 0.65f) * rainDistAtten;

    float totalSpecular = (specBroad + specGlint + specSparkle + specRain) * (fresnel + 0.15f);
    finalColor += SunColor * totalSpecular * saturate(lightDir.y * 2.5f);

    // 8. Droplet splash crowns & concentric ring crest sparkles
    float rainSparkle = splashLuma * saturate(RainIntensity) * rainDistAtten;
    finalColor += float3(0.85f, 0.92f, 1.0f) * rainSparkle * 0.19f;

    // 9. Wave crest illumination: peaks catch ambient sky radiance while troughs stay deep
    float waveIntensity = length(worldNormal.xz);
    float crestHighlight = saturate((waveIntensity - 0.15f) * 1.6f);
    float3 ambientSky = lerp(ShallowWaterColor.rgb, float3(0.65f, 0.80f, 0.95f), 0.4f);
    finalColor += ambientSky * crestHighlight * 0.22f * (1.0f - fresnel);

    // 10. Distance atmospheric fog
    finalColor = lerp(finalColor, Fog.rgb, In.WorldPos.w);

    return float4(finalColor, 0.98f);
}

technique WaterLevel9_3
{
    pass Pass_0
    {
        VertexShader = compile vs_4_0 VSWater();
        PixelShader  = compile ps_4_0 PSWater();
    }
}

technique WaterLevel9_1
{
    pass Pass_0
    {
        VertexShader = compile vs_4_0 VSWater();
        PixelShader  = compile ps_4_0 PSWater();
    }
}
