// Open Rails Native Post-Processing: Crisp FXAA + Distinct Small Sun Disc + Clean God Rays & Subtle Glare
// MonoGame 3.8 DirectX 11 SpriteBatch Compatible

Texture2D SpriteTexture;

sampler2D SpriteTextureSampler = sampler_state
{
    Texture = <SpriteTexture>;
    MinFilter = Linear;
    MagFilter = Linear;
    AddressU = Clamp;
    AddressV = Clamp;
};

float2 PixelSize;

float2 SunScreenPos = float2(0.15, 0.20);
float SunActiveFactor = 0.0;

// --- 1. FXAA SETTINGS ---
float FXAA_Subpix = 0.75;

// --- 2. CONTROLLED BLOOM ---
float BloomThreshold = 0.90;
float BloomIntensity = 0.10;
float BloomRadius = 3.0;

// --- 3. CLEAN LONG-REACH GOLDEN GOD RAYS ---
float GodRayIntensity = 0.65;
float GodRayDensity = 0.98;
float GodRayDecay = 0.992;

// --- 4. SUBTLE LENS GLARE (സൂര്യന്റെ വൃത്തം മറയാത്ത മിതമായ ഗ്ലെയർ) ---
float LensGlareIntensity = 0.26;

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
    float FXAA_SPAN_MAX = 8.0;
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
    return lerp(finalAA, avgColor, blendL * 0.25);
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

// =======================================================================
// 3. DISTINCT SMALL CIRCULAR SUN DISC (ചെറിയ വട്ടത്തിലുള്ള സൂര്യൻ)
// =======================================================================
float3 RenderCrispSunDisc(float2 uv, float3 currentScene)
{
    if (SunActiveFactor <= 0.001) return currentScene;

    bool sunOnScreen = (SunScreenPos.x >= -0.05 && SunScreenPos.x <= 1.05 && SunScreenPos.y >= -0.05 && SunScreenPos.y <= 1.05);
    if (!sunOnScreen) return currentScene;

    // ആകാശത്ത് മാത്രമേ സൂര്യനെ വരയ്ക്കാവൂ (മരങ്ങളോ കെട്ടിടങ്ങളോ പ്ലാറ്റ്‌ഫോമോ ആണെങ്കിൽ സൂര്യൻ മറയും)
    float pixelLuma = GetLuma(currentScene);
    float isSky = smoothstep(0.55, 0.72, pixelLuma);
    if (isSky <= 0.01) return currentScene;

    float2 aspect = float2(1.77, 1.0);
    float dist = length((uv - SunScreenPos) * aspect);

    // 1. കൃത്യമായ ചെറിയ വൃത്താകൃതിയിലുള്ള സൂര്യബിംബം (Radius ~ 0.019)
    float sunCore = smoothstep(0.022, 0.015, dist);

    // 2. സൂര്യന് തൊട്ടുചുറ്റുമുള്ള നേരിയ സ്വർണ്ണ തിളക്കം (Soft Corona)
    float sunCorona = exp(-dist * 38.0) * 0.45;

    float3 discColor = float3(1.0, 0.98, 0.90);
    float3 coronaColor = float3(1.05, 0.90, 0.65);

    // സൂര്യന്റെ വൃത്തം നല്ല വൃത്തിയായി തെളിഞ്ഞു കാണാൻ lerp ഉപയോഗിക്കുന്നു
    float3 result = lerp(currentScene, discColor, sunCore * isSky * SunActiveFactor);
    result += coronaColor * sunCorona * isSky * SunActiveFactor;

    return result;
}

// =======================================================================
// 4. VOLUMETRIC GOD RAYS (Leaves Center Clean so Sun Disc Stands Out)
// =======================================================================
float3 ComputeGodRays(float2 uv)
{
    if (SunActiveFactor <= 0.001) return float3(0.0, 0.0, 0.0);

    const int NUM_SAMPLES = 64;
    float2 deltaTexCoord = (uv - SunScreenPos);
    deltaTexCoord *= (1.0 / (float)NUM_SAMPLES) * GodRayDensity;

    float2 sunDir = uv - SunScreenPos;
    float angle = atan2(sunDir.y, sunDir.x * 1.77);
    float rawWave = 0.5 + 0.5 * sin(angle * 9.0 + 0.6) * cos(angle * 5.0);
    float beamPattern = 0.25 + 0.75 * pow(rawWave, 2.4);

    float2 currentUV = uv;
    float illuminationDecay = 1.0;
    float3 godRays = float3(0.0, 0.0, 0.0);

    [unroll]
    for (int i = 0; i < NUM_SAMPLES; i++)
    {
        currentUV -= deltaTexCoord;

        bool isInsideScreen = (currentUV.x >= 0.0 && currentUV.x <= 1.0 && currentUV.y >= 0.0 && currentUV.y <= 1.0);

        float3 sampleCol;
        float skyMask;

        if (isInsideScreen)
        {
            sampleCol = tex2D(SpriteTextureSampler, currentUV).xyz;
            float luma = GetLuma(sampleCol);

            float lumaLeft  = GetLuma(tex2D(SpriteTextureSampler, saturate(currentUV + float2(-PixelSize.x * 4.0, 0.0))).xyz);
            float lumaRight = GetLuma(tex2D(SpriteTextureSampler, saturate(currentUV + float2( PixelSize.x * 4.0, 0.0))).xyz);
            float lumaUp    = GetLuma(tex2D(SpriteTextureSampler, saturate(currentUV + float2(0.0, -PixelSize.y * 4.0))).xyz);
            float wireImmuneLuma = max(luma, max(lumaLeft, max(lumaRight, lumaUp)));

            skyMask = smoothstep(0.68, 0.88, wireImmuneLuma);
        }
        else
        {
            float offscreenVerticalFade = smoothstep(-0.25, 0.05, SunScreenPos.y);
            sampleCol = float3(1.0, 0.98, 0.92);
            skyMask = (currentUV.y < 0.45) ? (0.80 * offscreenVerticalFade) : 0.0;
        }
        
        float distToSun = length((currentUV - SunScreenPos) * float2(0.75, 0.85));
        float radialMask = saturate(1.80 - distToSun * 0.42);

        sampleCol *= skyMask * radialMask * illuminationDecay;
        godRays += sampleCol;
        illuminationDecay *= GodRayDecay;
    }

    // സൂര്യന്റെ വൃത്തത്തിന് ചുറ്റും (dist < 0.18) തിളക്കം കുറച്ചു നിർത്തുന്നു, അതിനാൽ ചെറിയ സൂര്യബിംബം വ്യക്തമായി കാണാം
    float screenDist = length((uv - SunScreenPos) * float2(1.77, 1.0));
    float nearSunDamping = lerp(0.12, 1.0, smoothstep(0.03, 0.24, screenDist));

    float groundProtection = saturate(1.15 - uv.y * 0.60);
    float3 naturalSunTint = float3(1.12, 0.98, 0.78);

    return (godRays / (float)NUM_SAMPLES) * GodRayIntensity * naturalSunTint * beamPattern * nearSunDamping * groundProtection * SunActiveFactor;
}

// =======================================================================
// 5. SUBTLE CAMERA LENS GLARE & FLARE GHOSTS
// =======================================================================
float3 ComputeLensGlare(float2 uv)
{
    if (SunActiveFactor <= 0.001) return float3(0.0, 0.0, 0.0);

    bool sunOnScreen = (SunScreenPos.x >= -0.05 && SunScreenPos.x <= 1.05 && SunScreenPos.y >= -0.05 && SunScreenPos.y <= 1.05);
    float sunVisibility = 0.0;

    if (sunOnScreen)
    {
        float2 spread = float2(0.025, 0.04);
        float maxSkyLuma = 0.0;

        [unroll]
        for (int y = -1; y <= 1; y++)
        {
            [unroll]
            for (int x = -1; x <= 1; x++)
            {
                float2 checkUV = saturate(SunScreenPos + float2(x, y) * spread);
                float l = GetLuma(tex2D(SpriteTextureSampler, checkUV).xyz);
                maxSkyLuma = max(maxSkyLuma, l);
            }
        }
        sunVisibility = smoothstep(0.68, 0.88, maxSkyLuma);
    }

    if (sunVisibility <= 0.01) return float3(0.0, 0.0, 0.0);

    float2 aspect = float2(1.77, 1.0);
    float2 delta = (uv - SunScreenPos) * aspect;
    float dist = length(delta);

    // സൂര്യന്റെ വൃത്തം മൂടാതിരിക്കാൻ സെന്ററിലെ ഹാലോ വളരെ മൃദുവാക്കി
    float halo = exp(-dist * 6.5) * 0.16;

    // നേർത്ത തിരശ്ചീന ലെൻസ് സ്ട്രീക്ക്
    float streakX = exp(-abs(delta.x) * 2.6) * exp(-abs(delta.y) * 42.0) * 0.45;

    // 6-പോയിന്റ് സ്റ്റാർബർസ്റ്റ്
    float angle = atan2(delta.y, delta.x);
    float starburst = pow(abs(cos(angle * 3.0)), 16.0) * exp(-dist * 5.5) * 0.25;

    // ലെൻസ് ഫ്ലെയർ വളയങ്ങൾ
    float2 center = float2(0.5, 0.5);
    float2 flareVec = (center - SunScreenPos);
    
    float2 ghost1Pos = SunScreenPos + flareVec * 0.55;
    float g1Dist = length((uv - ghost1Pos) * aspect);
    float ghost1 = smoothstep(0.055, 0.015, g1Dist) * 0.22;

    float2 ghost2Pos = SunScreenPos + flareVec * 1.15;
    float g2Dist = length((uv - ghost2Pos) * aspect);
    float ghost2 = smoothstep(0.085, 0.03, g2Dist) * 0.16;

    float2 ghost3Pos = SunScreenPos + flareVec * 1.65;
    float g3Dist = length((uv - ghost3Pos) * aspect);
    float ghost3 = smoothstep(0.04, 0.01, g3Dist) * 0.18;

    float3 warmGlare = float3(1.10, 0.95, 0.78) * (halo + streakX + starburst);
    float3 coolGhosts = float3(0.85, 0.98, 1.15) * ghost1 + float3(1.10, 0.90, 0.75) * ghost2 + float3(0.80, 1.05, 0.95) * ghost3;

    return (warmGlare + coolGhosts) * sunVisibility * LensGlareIntensity * SunActiveFactor;
}

float4 PS_Main(VertexShaderOutput input) : COLOR0
{
    float2 uv = input.TextureCoordinates;

    float3 sceneColor = ApplyFXAA(uv);
    float3 bloom = ComputeBloom(uv);
    float3 godRays = ComputeGodRays(uv);
    float3 lensGlare = ComputeLensGlare(uv);

    // ആദ്യം ആകാശത്ത് ചെറിയ വട്ടത്തിലുള്ള സൂര്യനെ തെളിച്ചു വരയ്ക്കുന്നു
    float3 sceneWithSun = RenderCrispSunDisc(uv, sceneColor);

    float3 finalColor = sceneWithSun + bloom + godRays + lensGlare;

    return float4(saturate(finalColor), 1.0) * input.Color;
}

technique SpriteDrawing
{
    pass P0
    {
        PixelShader = compile ps_4_0 PS_Main();
    }
};