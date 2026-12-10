float hash1(float2 p)
{
    return frac(sin(dot(p, float2(127.1f, 311.7f))) * 43758.5453f);
}

float2 hash2(float2 p)
{
    float2 d = float2(dot(p, float2(127.1f, 311.7f)), dot(p, float2(269.5f, 183.3f)));
    return frac(sin(d) * 43758.5453f);
}

// Seamless Voronoi concentric rain ripple generator
void SampleRainRipples(float2 worldPosXZ, float time, float scale, float speed,
                       inout float2 normalDistort, inout float rippleLuma)
{
    float2 uv = worldPosXZ * scale;
    float2 baseCell = floor(uv);
    float2 fracPos = frac(uv);

    [unroll]
    for (int y = -1; y <= 1; y++)
    {
        [unroll]
        for (int x = -1; x <= 1; x++)
        {
            float2 cellOffset = float2((float)x, (float)y);
            float2 cellId = baseCell + cellOffset;

            // Modulo on cell coordinates prevents precision loss at large world coordinates
            float2 cellMod = cellId - 64.0f * floor(cellId * 0.015625f);

            // Primary droplet impact in cell
            float2 rnd = hash2(cellMod);
            float2 dropPos = cellOffset + rnd;
            float2 diff = fracPos - dropPos;
            float dist = length(diff);

            // Staggered timing for droplets
            float dropSeed = hash1(cellMod + float2(13.7f, 37.1f));
            float cycleSpeed = 1.0f + dropSeed * 0.6f;
            float dropAge = frac((time * speed * cycleSpeed) + dropSeed);

            // Expanding concentric ripple rings
            float maxRadius = 1.25f;
            float currentRadius = dropAge * maxRadius;
            float delta = dist - currentRadius;

            // Concentric wave packet (expanding outward)
            float waveFreq = 26.0f;
            float wave = sin(delta * waveFreq);

            // Smooth radial envelope masking the ring wavefront
            float ringWidth = 0.22f;
            float ringMask = smoothstep(ringWidth, 0.0f, abs(delta));

            // Temporal fade as ring expands
            float fade = (1.0f - dropAge) * smoothstep(0.015f, 0.08f, currentRadius);
            float ring = wave * ringMask * fade;

            // Radial surface slope perturbation
            float2 dir = (dist > 0.001f) ? (diff / dist) : float2(0.0f, 0.0f);
            normalDistort += dir * ring;

            // Ripple crest highlight
            rippleLuma += max(0.0f, ring) * fade;

            // Droplet center splash crown / bead
            float impactCenter = smoothstep(0.08f, 0.0f, dist);
            float impactTime = smoothstep(0.15f, 0.0f, dropAge);
            rippleLuma += impactCenter * impactTime * 2.2f;

            // Secondary staggered droplet in same cell (doubles droplet density with minimal overhead)
            float2 rnd2 = hash2(cellMod + float2(41.3f, 17.9f));
            float2 dropPos2 = cellOffset + rnd2;
            float2 diff2 = fracPos - dropPos2;
            float dist2 = length(diff2);
            float dropSeed2 = hash1(cellMod + float2(59.1f, 83.3f));
            float dropAge2 = frac((time * (speed * 1.15f) * (1.0f + dropSeed2 * 0.5f)) + dropSeed2);
            float currentRadius2 = dropAge2 * maxRadius;
            float delta2 = dist2 - currentRadius2;
            float wave2 = sin(delta2 * 30.0f);
            float ringMask2 = smoothstep(0.20f, 0.0f, abs(delta2));
            float fade2 = (1.0f - dropAge2) * smoothstep(0.015f, 0.08f, currentRadius2);
            float ring2 = wave2 * ringMask2 * fade2;
            float2 dir2 = (dist2 > 0.001f) ? (diff2 / dist2) : float2(0.0f, 0.0f);
            normalDistort += dir2 * (ring2 * 0.75f);
            rippleLuma += (max(0.0f, ring2) * fade2 + smoothstep(0.07f, 0.0f, dist2) * smoothstep(0.14f, 0.0f, dropAge2) * 1.8f) * 0.75f;
        }
    }
}

float2 CalculateWaterRainSplashes(float2 worldPosXZ, float t, float rainFactor, out float splashLuma)
{
    splashLuma = 0.0f;
    if (rainFactor <= 0.005f)
        return float2(0.0f, 0.0f);

    float2 totalSlope = float2(0.0f, 0.0f);
    float totalLuma = 0.0f;

    // Layer 1: Medium expanding circular ripples (~1.8m cell scale)
    SampleRainRipples(worldPosXZ, t, 1.8f, 1.1f, totalSlope, totalLuma);

    // High-frequency capillary wave disturbance (surface tension agitated by thousands of micro impacts)
    float chop1 = sin(worldPosXZ.x * 22.0f + t * 26.0f) * cos(worldPosXZ.y * 18.0f - t * 24.0f);
    float chop2 = cos(worldPosXZ.x * 17.0f - t * 25.0f) * sin(worldPosXZ.y * 23.0f + t * 28.0f);
    totalSlope += float2(chop1, chop2) * 0.16f;

    splashLuma = totalLuma * 0.55f * rainFactor;
    return totalSlope * (0.35f * rainFactor);
}

