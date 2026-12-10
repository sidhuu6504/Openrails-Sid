Texture2D SpriteTexture;
Texture2D SolarTexture;
Texture2D SunShadowNearTexture;
Texture2D SunShadowFarTexture;
sampler2D SpriteTextureSampler : register(s0) = sampler_state { Texture = <SpriteTexture>; MinFilter = Linear; MagFilter = Linear; AddressU = Clamp; AddressV = Clamp; };
sampler2D SolarSampler : register(s1) = sampler_state { Texture = <SolarTexture>; MinFilter = Linear; MagFilter = Linear; AddressU = Clamp; AddressV = Clamp; };
sampler2D SunShadowNear : register(s2) = sampler_state { Texture = <SunShadowNearTexture>; MinFilter = Linear; MagFilter = Linear; AddressU = Clamp; AddressV = Clamp; };
sampler2D SunShadowFar : register(s3) = sampler_state { Texture = <SunShadowFarTexture>; MinFilter = Linear; MagFilter = Linear; AddressU = Clamp; AddressV = Clamp; };
Texture2D SceneGeometry;
sampler2D SceneGeometrySampler : register(s4) = sampler_state { Texture = <SceneGeometry>; MinFilter = Point; MagFilter = Point; AddressU = Clamp; AddressV = Clamp; };
float4x4 ReflectionProjection;
float4x4 ReflectionInverseProjection;
float ReflectionStrength;
float LimitDistantReflections;
float2 RouteSceneBlur;
float SceneEdgeAA;
float4 ColorGrade; // brightness, contrast, saturation, temperature
float ColorGradeTint; // green to magenta
float2 PixelSize;
float2 SunScreenPos;
float2 SunDiscUV;
float SunViewportWeight;
float SunStrength;
float SunsetStrength;
float Haze;
float4 FogMedium;
#include "SunriseFog.fxh"
float4x4 InverseViewProjection;
float3 SunDirection;
float3 SunCameraPosition;
float3 SunCameraForward;
float3 SunShaftFoot;
float2 SunShadowLimits;
float4x4 SunShadowNearTransform;
float4x4 SunShadowFarTransform;
float FXAA_Subpix = 0.75;
float BloomThreshold = 0.90;
float BloomIntensity = 0.10;
float BloomRadius = 3.0;

struct VertexShaderOutput
{
    float4 Position : SV_POSITION;
    float4 Color : COLOR0;
    float2 TextureCoordinates : TEXCOORD0;
};

float GetLuma(float3 rgb)
{
    return dot(rgb, float3(0.299, 0.587, 0.114));
}

// =======================================================================
// 1. FXAA 3.11 (Anti-Aliasing)
// =======================================================================
float3 ApplyFXAA(float2 uv)
{
    float FXAA_SPAN_MAX = 5.0;
    float FXAA_REDUCE_MUL = 1.0 / 8.0;
    float FXAA_REDUCE_MIN = 1.0 / 128.0;

    float3 rgbNW = tex2D(SpriteTextureSampler, uv + (float2(-1.0, -1.0) * PixelSize)).xyz;
    float3 rgbNE = tex2D(SpriteTextureSampler, uv + (float2(1.0, -1.0) * PixelSize)).xyz;
    float3 rgbSW = tex2D(SpriteTextureSampler, uv + (float2(-1.0, 1.0) * PixelSize)).xyz;
    float3 rgbSE = tex2D(SpriteTextureSampler, uv + (float2(1.0, 1.0) * PixelSize)).xyz;
    float3 rgbM  = tex2D(SpriteTextureSampler, uv).xyz;

    float lumaNW = GetLuma(rgbNW);
    float lumaNE = GetLuma(rgbNE);
    float lumaSW = GetLuma(rgbSW);
    float lumaSE = GetLuma(rgbSE);
    float lumaM  = GetLuma(rgbM);

    float lumaMin = min(lumaM, min(min(lumaNW, lumaNE), min(lumaSW, lumaSE)));
    float lumaMax = max(lumaM, max(max(lumaNW, lumaNE), max(lumaSW, lumaSE)));

    // A contrast gate keeps fine textures sharp and avoids extra taps on flat pixels.
    [branch] if (lumaMax - lumaMin < max(0.038f, 0.16f * lumaMax)) return rgbM;
    float lumaL = (lumaNW + lumaNE + lumaSW + lumaSE) * 0.25;
    float rangeL = abs(lumaL - lumaM);
    float blendL = max(0.0, (rangeL / max(lumaMax - lumaMin, 0.0001)) - 0.25) * (1.0 / 0.75);
    blendL = min(FXAA_Subpix, blendL);

    float2 dir;
    dir.x = -((lumaNW + lumaNE) - (lumaSW + lumaSE));
    dir.y =  ((lumaNW + lumaSW) - (lumaNE + lumaSE));

    float dirReduce = max((lumaNW + lumaNE + lumaSW + lumaSE) * (0.25 * FXAA_REDUCE_MUL), FXAA_REDUCE_MIN);
    float rcpDirMin = 1.0 / (min(abs(dir.x), abs(dir.y)) + dirReduce);

    dir = min(float2(FXAA_SPAN_MAX, FXAA_SPAN_MAX),
          max(float2(-FXAA_SPAN_MAX, -FXAA_SPAN_MAX), dir * rcpDirMin)) * PixelSize;

    float3 rgbA = 0.5 * (
        tex2D(SpriteTextureSampler, uv + dir * (1.0 / 3.0 - 0.5)).xyz +
        tex2D(SpriteTextureSampler, uv + dir * (2.0 / 3.0 - 0.5)).xyz);

    float3 rgbB = rgbA * 0.5 + 0.25 * (
        tex2D(SpriteTextureSampler, uv + dir * -0.5).xyz +
        tex2D(SpriteTextureSampler, uv + dir * 0.5).xyz);

    float lumaB = GetLuma(rgbB);
    float3 finalAA = ((lumaB < lumaMin) || (lumaB > lumaMax)) ? rgbA : rgbB;

    float3 avgColor = (rgbNW + rgbNE + rgbSW + rgbSE + rgbM) * 0.2;
    return lerp(rgbM, lerp(finalAA, avgColor, blendL * 0.10f), 0.80f);
}

// =======================================================================
// 2. SUBTLE BLOOM
// =======================================================================
float3 ComputeBloom(float2 uv)
{
    static const float2 offsets[12] = {
        float2(-0.326, -0.406), float2(-0.840, -0.074),
        float2(-0.696,  0.457), float2(-0.203,  0.621),
        float2( 0.962, -0.195), float2( 0.473, -0.480),
        float2( 0.519,  0.767), float2( 0.185, -0.893),
        float2( 0.507,  0.064), float2( 0.896,  0.412),
        float2(-0.322, -0.933), float2(-0.792, -0.598)
    };

    float3 bloomSum = float3(0.0, 0.0, 0.0);
    float2 stepSize = PixelSize * BloomRadius;

    [unroll]
    for (int i = 0; i < 12; i++)
    {
        float3 col = tex2D(SpriteTextureSampler, uv + offsets[i] * stepSize).xyz;
        float luma = GetLuma(col);
        float weight = saturate((luma - BloomThreshold) / max(1.0 - BloomThreshold, 0.001));
        bloomSum += col * (weight * weight);
    }

    return (bloomSum / 12.0) * BloomIntensity;
}

float3 WorldRay(float2 uv)
{
    float2 ndc = float2(2.0 * uv.x - 1.0, 1.0 - 2.0 * uv.y);
    return normalize(mul(float4(ndc, 0.0, 1.0), InverseViewProjection).xyz);
}

float SkyCoverage(float2 uv)
{
    // Clamped samples beyond the viewport must not turn its edge into a light source.
    float2 edge = min(uv, 1.0 - uv);
    float inside = saturate(min(edge.x / PixelSize.x, edge.y / PixelSize.y) + 0.5);
    return smoothstep(0.70, 1.0, tex2D(SpriteTextureSampler, uv).a) * inside;
}

float ScatterReceiver(float2 uv)
{
    return smoothstep(0.0, 0.15, tex2D(SpriteTextureSampler, uv).a);
}

float SceneRayLimit(float alpha)
{
    // Lower bound of each encoded eye-depth interval, never behind the nearest surface.
    return 6.0 * step(0.08, alpha) + 12.0 * step(0.23, alpha) +
        30.0 * step(0.40, alpha) + 62.0 * step(0.59, alpha);
}

float SunShadowVisibility(float3 position, float eyeDepth)
{
    float3 shadow;
    float occluder;
    [branch]
    if (eyeDepth < SunShadowLimits.x)
    {
        shadow = mul(float4(position, 1.0), SunShadowNearTransform).xyz;
        occluder = tex2Dlod(SunShadowNear, float4(shadow.xy, 0.0, 0.0)).r;
    }
    else
    {
        shadow = mul(float4(position, 1.0), SunShadowFarTransform).xyz;
        occluder = tex2Dlod(SunShadowFar, float4(shadow.xy, 0.0, 0.0)).r;
    }
    float2 edge = min(shadow.xy, 1.0 - shadow.xy);
    float coverage = smoothstep(0.0, 0.025, min(edge.x, edge.y)) * step(0.0, shadow.z) * step(shadow.z, 1.0);
    return 1.0 - coverage * smoothstep(0.00009, 0.00065, shadow.z - occluder);
}

float IntegrateSunShaft(float3 ray, float eyeDepthLimit, float discVisibility)
{
    // The shaft extends from the ground toward the sun. Light travels along the
    // opposite direction, so a low sun produces a shallow shaft in world space.
    const float radius = 16.0;
    float3 fromFoot = SunCameraPosition - SunShaftFoot;
    float axialStart = dot(fromFoot, SunDirection);
    float axialStep = dot(ray, SunDirection);
    float3 acrossStart = fromFoot - axialStart * SunDirection;
    float3 acrossStep = ray - axialStep * SunDirection;
    float a = dot(acrossStep, acrossStep);
    float b = dot(acrossStart, acrossStep);
    float c = dot(acrossStart, acrossStart) - radius * radius;
    float eyeDepthPerMetre = max(dot(ray, SunCameraForward), 0.18);
    bool hasSunShadows = SunShadowLimits.y > 0.0;
    float start = 0.0;
    float end = (hasSunShadows ? min(eyeDepthLimit, SunShadowLimits.y) : eyeDepthLimit) / eyeDepthPerMetre;
    // Restrict sampling to the part of the viewing ray inside the shaft.
    [branch]
    if (a > 0.000001)
    {
        float discriminant = b * b - a * c;
        if (discriminant <= 0.0) return 0.0;
        float root = sqrt(discriminant);
        start = max(start, (-b - root) / a);
        end = min(end, (-b + root) / a);
    }
    else if (c >= 0.0) return 0.0;

    float interval = end - start;
    if (interval <= 0.0) return 0.0;
    float integrated = 0.0;
    const int sampleCount = 8;
    [unroll]
    for (int i = 0; i < sampleCount; i++)
    {
        float distanceAlongRay = start + interval * (i + 0.5) / sampleCount;
        float axial = axialStart + axialStep * distanceAlongRay;
        float3 across = acrossStart + acrossStep * distanceAlongRay;
        float density = (1.0 - smoothstep(4.0, radius * radius, dot(across, across))) *
            smoothstep(-10.0, 5.0, axial) * (1.0 - smoothstep(95.0, 145.0, axial));
        [branch]
        if (hasSunShadows && density > 0.001)
            density *= SunShadowVisibility(SunCameraPosition + ray * distanceAlongRay, distanceAlongRay * eyeDepthPerMetre);
        integrated += density * LocalFogTransmission(distanceAlongRay, FogMedium);
    }
    float fallbackVisibility = hasSunShadows ? 1.0 : lerp(1.0, discVisibility, SunViewportWeight);
    return (1.0 - exp2(-integrated * interval / (sampleCount * 21.0))) * fallbackVisibility;
}

float SunVisibility()
{
    // Estimate how much light reaches the camera from the disc. Its silhouette is never
    // stretched along the ray, so a moving branch cannot turn into a screen-wide shadow.
    float2 diagonal = SunDiscUV * 0.7071;
    return SkyCoverage(SunScreenPos) * 0.20 +
        (SkyCoverage(SunScreenPos + float2(SunDiscUV.x, 0.0)) +
         SkyCoverage(SunScreenPos - float2(SunDiscUV.x, 0.0)) +
         SkyCoverage(SunScreenPos + float2(0.0, SunDiscUV.y)) +
         SkyCoverage(SunScreenPos - float2(0.0, SunDiscUV.y))) * 0.12 +
        (SkyCoverage(SunScreenPos + diagonal) +
         SkyCoverage(SunScreenPos - diagonal) +
         SkyCoverage(SunScreenPos + float2(diagonal.x, -diagonal.y)) +
         SkyCoverage(SunScreenPos + float2(-diagonal.x, diagonal.y))) * 0.08;
}

float4 PS_Scatter(VertexShaderOutput input) : COLOR0
{
    float2 uv = input.TextureCoordinates;
    float2 delta = uv - SunScreenPos;
    float2 aspect = float2(PixelSize.y / PixelSize.x, 1.0);
    float2 offset = delta * aspect;
    float distance = length(offset);

    float discVisibility = SunVisibility();
    float3 ray = WorldRay(uv);
    float alignment = clamp(dot(ray, SunDirection), -1.0, 1.0);
    float sunAngle = sqrt(saturate(0.5 - 0.5 * alignment)) * 2.0;

    float eyeDepthLimit = SceneRayLimit(tex2D(SpriteTextureSampler, uv).a);
    float shafts = IntegrateSunShaft(ray, eyeDepthLimit, discVisibility) * (0.12 + 0.12 * Haze);
    float airGlow = exp2(-sunAngle * lerp(14.0, 6.0, Haze)) * (0.045 + 0.16 * Haze);
    float3 airColor = lerp(float3(1.0, 0.99, 0.97), float3(1.0, 0.76, 0.47), SunsetStrength);
    float3 scattering = (float3(1.0, 0.995, 0.985) * shafts +
        airColor * airGlow * discVisibility * SunViewportWeight) * ScatterReceiver(uv);

    // A separate lens contribution follows the camera's optical axis and the visible disc.
    float centered = 1.0 - smoothstep(0.07, 0.38, length((SunScreenPos - 0.5) * aspect));
    float halo = exp2(-distance * 7.0) * 0.17;
    float veil = exp2(-distance * 2.9) * 0.04;
    float glare = (halo + veil) * centered * discVisibility * SunViewportWeight;

    return float4(scattering, glare) * SunStrength;
}

float3 ApplySunset(float3 color, float3 ray, float sky)
{
    float horizon = exp2(-max(0.0, ray.y) * 3.0);
    float sunSide = smoothstep(-0.55, 0.95, dot(ray, SunDirection));
    float tint = SunsetStrength * sky * horizon * lerp(0.44, 0.80, sunSide);
    float tone = GetLuma(color);
    float3 warmSky = lerp(float3(0.38, 0.16, 0.14), float3(0.99, 0.53, 0.34), smoothstep(0.03, 0.63, tone));
    return lerp(color, warmSky, tint);
}

float3 ApplyColorGrade(float3 color)
{
    color = (color - 0.5) * (1.0 + 0.5 * ColorGrade.y) + 0.5 + 0.25 * ColorGrade.x;
    float luma = dot(color, float3(0.2126, 0.7152, 0.0722));
    color = lerp(luma.xxx, color, 1.0 + ColorGrade.z);
    float3 balance = ColorGrade.w * float3(0.18, 0.0, -0.18)
        + ColorGradeTint * float3(0.08, -0.05, 0.08);
    return color * (1.0 + balance);
}

float3 CompositeColor(VertexShaderOutput input)
{
    float2 uv = input.TextureCoordinates;
    float3 color = SceneEdgeAA > 0.5f ? ApplyFXAA(uv) : tex2D(SpriteTextureSampler, uv).rgb;
    if (SunStrength > 0.001 || SunsetStrength > 0.001)
    {
        float3 worldRay = WorldRay(uv);
        float sky = SkyCoverage(uv);
        color = ApplySunset(color, worldRay, sky);
        if (SunStrength > 0.001)
        {
            float angularRadius = length(cross(worldRay, SunDirection));
            float edge = clamp(fwidth(angularRadius) * 0.6, 0.00015, 0.002);
            float disc = (1.0 - smoothstep(0.00465 - edge, 0.00465 + edge, angularRadius)) *
                step(0.0, dot(worldRay, SunDirection));
            color = lerp(color, float3(1.0, 0.995, 0.985), disc * sky * SunStrength * SunViewportWeight);
            float4 sunlight = tex2D(SolarSampler, uv);
            color += sunlight.rgb * ScatterReceiver(uv) + sunlight.a * float3(1.0, 0.99, 0.97);
        }
    }

    return color + ComputeBloom(uv);
}

float4 PS_Main(VertexShaderOutput input) : COLOR0
{
    return float4(saturate(CompositeColor(input)), 1.0) * input.Color;
}

float4 PS_GradedMain(VertexShaderOutput input) : COLOR0
{
    return float4(saturate(ApplyColorGrade(CompositeColor(input))), 1.0) * input.Color;
}

float3 UnpackSceneNormal(float2 packed)
{
    float3 normal = float3(packed, 1 - abs(packed.x) - abs(packed.y));
    float folded = saturate(-normal.z);
    normal.xy += float2(normal.x < 0 ? folded : -folded, normal.y < 0 ? folded : -folded);
    return normalize(normal);
}

float2 ProjectScenePoint(float3 viewPosition)
{
    float4 clip = mul(float4(viewPosition, 1), ReflectionProjection);
    return float2(clip.x, -clip.y) * (0.5f / max(clip.w, 0.01f)) + 0.5f;
}

// Ray-march the opaque scene depth, then sample its saved colour at the hit.
float4 PS_SceneReflection(VertexShaderOutput input) : COLOR0
{
    float2 uv = input.TextureCoordinates;
    float4 surface = tex2Dlod(SceneGeometrySampler, float4(uv, 0, 0));
    float distanceFade = 1.0f - LimitDistantReflections * smoothstep(90.0f, 160.0f, surface.z);
    [branch] if (surface.z <= 0 || abs(surface.w) < 0.004f || distanceFade <= 0.0f) return 0;

    float2 ndc = float2(2 * uv.x - 1, 1 - 2 * uv.y);
    float4 viewRay = mul(float4(ndc, 1, 1), ReflectionInverseProjection);
    float3 origin = viewRay.xyz * (surface.z / max(-viewRay.z, 0.00001f));
    float3 normal = UnpackSceneNormal(surface.xy);
    float3 ray = reflect(normalize(origin), normal);
    float stride = lerp(0.44f, 2.6f, saturate(surface.z / 120.0f));
    origin += normal * max(0.08f, stride * 0.22f);
    float previousDistance = 0;
    float previousGap = -1;
    [loop] for (int stepIndex = 0; stepIndex < 16; stepIndex++)
    {
        float distance = stride * (1 + stepIndex) * (1 + stepIndex * 0.08f);
        float3 samplePosition = origin + ray * distance;
        if (samplePosition.z >= -0.12f) break;
        float2 hitUV = ProjectScenePoint(samplePosition);
        if (any(hitUV <= 0.001f) || any(hitUV >= 0.999f)) break;

        float hitDepth = tex2Dlod(SceneGeometrySampler, float4(hitUV, 0, 0)).z;
        if (hitDepth <= 0)
        {
            previousDistance = distance;
            previousGap = -1;
            continue;
        }

        float gap = -samplePosition.z - hitDepth;
        float thickness = 0.35f + 0.018f * hitDepth + stride * 0.90f;
        if (previousGap <= 0 && gap > 0 && gap < thickness && abs(hitDepth - surface.z) > 0.15f)
        {
            float lower = previousDistance;
            float upper = distance;
            [unroll] for (int refine = 0; refine < 3; refine++)
            {
                float mid = (lower + upper) * 0.5f;
                float3 midPosition = origin + ray * mid;
                float depth = tex2Dlod(SceneGeometrySampler, float4(ProjectScenePoint(midPosition), 0, 0)).z;
                if (depth > 0 && -midPosition.z > depth) upper = mid;
                else lower = mid;
            }

            hitUV = ProjectScenePoint(origin + ray * upper);
            float4 hitSurface = tex2Dlod(SceneGeometrySampler, float4(hitUV, 0, 0));
            float3 hitNormal = UnpackSceneNormal(hitSurface.xy);
            // Reject back faces and very short self-intersections.
            float facing = lerp(0.32f, 1.0f, smoothstep(-0.16f, 0.32f, -dot(ray, hitNormal)));
            float separation = smoothstep(0.18f, 0.70f, upper);
            if (hitSurface.z <= 0 || facing * separation < 0.001f) return 0;
            float edgeDistance = min(min(hitUV.x, hitUV.y), min(1 - hitUV.x, 1 - hitUV.y));
            float edge = smoothstep(0.005f, 0.10f, edgeDistance);
            float separationDepth = abs(hitSurface.z - surface.z);
            float refinedGap = max(0, -(origin + ray * upper).z - hitSurface.z);
            float confidence = edge * (1 - smoothstep(thickness * 0.20f, thickness, refinedGap)) *
                smoothstep(0.15f, 0.65f, separationDepth) *
                (1 - smoothstep(stride * 17.0f, stride * 35.0f, distance));
            float opacity = abs(surface.w) * ReflectionStrength * confidence * facing * separation * distanceFade;
            float3 reflected = tex2Dlod(SpriteTextureSampler, float4(hitUV, 0, 0)).rgb;
            float3 surfaceColor = tex2Dlod(SpriteTextureSampler, float4(uv, 0, 0)).rgb;
            // Keep partially covered hits from introducing dark speckles in bright wet paint.
            reflected = max(surfaceColor * 0.88f, reflected);
            return float4(reflected * opacity, opacity);
        }
        previousDistance = distance;
        previousGap = gap;
    }
    return 0;
}

float4 PS_ResolveReflection(VertexShaderOutput input) : COLOR0
{
    float2 uv = input.TextureCoordinates;
    float4 receiver = tex2Dlod(SceneGeometrySampler, float4(uv, 0, 0));
    [branch] if (receiver.z <= 0 || abs(receiver.w) < 0.004f || (LimitDistantReflections > 0.5f && receiver.z >= 160.0f)) return 0;

    float2 offset = PixelSize * (receiver.w < 0 ? 5.0f * RouteSceneBlur.y : 3.0f * RouteSceneBlur.x);
    float4 result = tex2D(SpriteTextureSampler, uv) * 2;
    float total = 2;
    const float2 directions[4] = { float2(-1, 0), float2(1, 0), float2(0, -1), float2(0, 1) };
    [unroll] for (int i = 0; i < 4; i++)
    {
        float2 sampleUV = uv + offset * directions[i];
        float4 sampleSurface = tex2Dlod(SceneGeometrySampler, float4(sampleUV, 0, 0));
        float weight = saturate(1 - abs(sampleSurface.z - receiver.z) / (0.08f * receiver.z + 0.32f));
        weight *= step(0.004f, abs(sampleSurface.w));
        weight *= step(0.0f, receiver.w * sampleSurface.w);
        result += tex2D(SpriteTextureSampler, sampleUV) * weight;
        total += weight;
    }
    return result / total;
}

technique ResolveSceneReflection
{
    pass P0
    {
        PixelShader = compile ps_4_0 PS_ResolveReflection();
    }
}

technique SceneReflection
{
    pass P0
    {
        PixelShader = compile ps_4_0 PS_SceneReflection();
    }
}

technique ScatterSun
{
    pass P0
    {
        PixelShader = compile ps_4_0 PS_Scatter();
    }
}

technique Composite
{
    pass P0
    {
        PixelShader = compile ps_4_0 PS_Main();
    }
}

technique GradedComposite
{
    pass P0
    {
        PixelShader = compile ps_4_0 PS_GradedMain();
    }
}
