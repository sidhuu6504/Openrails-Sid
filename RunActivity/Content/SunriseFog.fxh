// Use the same distance-fog color for terrain and for the sky behind it.
float3 SunriseFogColor(float3 baseColor, float3 viewDirection, float3 sunDirection, float strength)
{
    float sunward = smoothstep(-0.55, 0.92, dot(viewDirection, sunDirection));
    // The brightest scatter remains low, with diffuse sunlight also visible higher up.
    float horizon = lerp(0.55, 1.0, exp2(-max(0.0, viewDirection.y) * 1.7));
    float scatter = strength * horizon * lerp(0.25, 0.65, sunward);
    return lerp(baseColor, float3(0.88, 0.89, 0.90), scatter);
}

float PeakMorningMistOpticalDepth(float strength)
{
    return 0.52 * strength;
}

float MorningMistOpticalDepth(float distanceM, float strength)
{
    // A soft foreground contribution joins the long-distance extinction everywhere in the scene.
    // There is no ground-height or camera-radius boundary.
    return PeakMorningMistOpticalDepth(strength) * (1.0 - exp2(-distanceM / 11.0));
}

float3 MorningMistColor(float3 fogColor, float strength)
{
    return lerp(fogColor, float3(0.87, 0.88, 0.89), 0.65 * strength);
}

float MorningFogOpacity(float distanceM, float3 extinction, float mistStrength)
{
    const float distantFogStartM = 500.0;
    const float distantFogRampM = 300.0;
    float beyond = max(0.0, distanceM - distantFogStartM);
    float t = saturate(beyond / distantFogRampM);
    // Integrate the density ramp so both the fog and its rate of change stay continuous.
    float hazeDistance = distantFogRampM * t * t * t * (1.0 - 0.5 * t) + max(0.0, beyond - distantFogRampM);
    float routeTransmittance = 2.0 / (1.0 + exp(2.0 * distanceM * extinction.x));
    float opticalDepth = MorningMistOpticalDepth(distanceM, mistStrength) +
        distanceM * extinction.y + hazeDistance * extinction.z;
    float morningTransmittance = exp2(-opticalDepth);
    return 1.0 - routeTransmittance * morningTransmittance;
}
