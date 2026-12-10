// COPYRIGHT 2009, 2010, 2011, 2012, 2013 by the Open Rails project.
// 
// This file is part of Open Rails.
// 
// Open Rails is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
// 
// Open Rails is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
// 
// You should have received a copy of the GNU General Public License
// along with Open Rails.  If not, see <http://www.gnu.org/licenses/>.

// This file is the responsibility of the 3D & Environment Team. 

////////////////////////////////////////////////////////////////////////////////
//                 S C E N E R Y   O B J E C T   S H A D E R                  //
////////////////////////////////////////////////////////////////////////////////

////////////////////    G L O B A L   V A L U E S    ///////////////////////////

float4x4 World;         // model -> world
float4x4 View;          // world -> view
float4x4 Projection;    // view -> projection
float4x4 LightViewProjectionShadowProjection0;  // world -> light view -> light projection -> shadow map projection
float4x4 LightViewProjectionShadowProjection1;
float4x4 LightViewProjectionShadowProjection2;
float4x4 LightViewProjectionShadowProjection3;
texture  ShadowMapTexture0;
texture  ShadowMapTexture1;
texture  ShadowMapTexture2;
texture  ShadowMapTexture3;
float4   ShadowMapLimit;
float4   NearShadowMap; // first two map sizes and their reciprocals, in pairs
float4   ShadowDepthRanges;
float4   ShadowTexelWorldSize;
float    ShadowReceiver;
float    ShadowTrainReceiver;
float4   ZBias_Lighting;  // x = z-bias, y = diffuse, z = specular, w = step(1, z)
float4   Fog;  // rgb = color of fog; a = reciprocal of distance from camera, everything is
			   // normal color; FogDepth = FogStart, i.e. FogEnd = 2 * FogStart.
float4   LightVector_ZFar;  // xyz = direction vector to sun (world), w = z-far distance
float4   HeadlightPosition;     // xyz = position; w = lighting fading.
float3   CabHeadlightView;
float    HeadlightFogExtinction; // base-2 attenuation per metre
float4   HeadlightDirection;    // xyz = normalized direction (length = distance to light); w = 0.5 * (1 - min dot product).
float    HeadlightRcpDistance;  // reciprocal length = reciprocal distance to light
float4   HeadlightColor;        // rgba = color
// Shader Model 4 / HiDef: three float4 arrays (6 KiB), capped per scene.
#define MAX_PROJECTED_LIGHTS 128
// Signal illumination has its own budget and controls; the 128 loco slots are unchanged.
#define MAX_SIGNAL_CAST_LIGHTS 32
#define MAX_ROUTE_LIGHTS 24
int RouteLightCount;
float4 RouteLightPositions[MAX_ROUTE_LIGHTS]; // xyz position, w inverse radius
float4 RouteLightDirections[MAX_ROUTE_LIGHTS]; // xyz direction, w cone cosine (-1 for point)
float4 RouteLightColors[MAX_ROUTE_LIGHTS]; // rgb colour, w intensity

int SignalCastLightCount;
int SignalCastReceiver; // 0 scenery, 1 signal housing, 2 passenger coach
float4 SignalCastLightPositions[MAX_SIGNAL_CAST_LIGHTS]; // xyz position, w reciprocal range
float4 SignalCastLightDirections[MAX_SIGNAL_CAST_LIGHTS]; // xyz horizontal lens forward (+local Z)
float4 SignalCastLightColors[MAX_SIGNAL_CAST_LIGHTS]; // rgb aspect, a intensity * fade
int ProjectedLightCount;
float4 ProjectedLightPositions[MAX_PROJECTED_LIGHTS]; // xyz position, w reciprocal range (negative for headlights)
float4 ProjectedLightDirections[MAX_PROJECTED_LIGHTS]; // xyz direction, w cone softness or negative inverse spill radius
float4 ProjectedLightColors[MAX_PROJECTED_LIGHTS]; // rgb color, a fade and daylight intensity
float2   Overcast;      // Lower saturation & brightness when overcast. x = FullBrightness, y = HalfBrightness
float4 FogMedium;
float LightningFlash;
float3 LightningTint;
float WetSurfaceKind;
float PlatformPuddlesEnabled;
float WetReflectionStrength;
float4 WetReflectionReceivers = float4(1, 1, 1, 1); // Train, track, terrain, platform.
float3 RoutePlatformWet;
float3 RouteTrainWet;
float3 RouteTerrainWet;
float2 WetReflectionTexelSize;
float SceneReflectionGeometryEnabled;
float4 WetWeather; // rain, time, route tile origin in XZ
float4x4 WetReflectionProjection;
float2 WetReflectionPlane; // representative ground height, capture available
texture WetReflectionMap;
sampler WetReflectionSampler = sampler_state
{
    Texture = (WetReflectionMap);
    MinFilter = Linear;
    MagFilter = Linear;
    MipFilter = Linear;
    AddressU = Clamp;
    AddressV = Clamp;
};
float4 LightningVolume; // xyz: cloud light origin, w: reciprocal spread radius
float3   ViewerPos;     // Viewer's world coordinates.
float    ImageTextureIsNight;
float    NightColorModifier;
float    HalfNightColorModifier;
float    VegetationAmbientModifier;
float    SignalLightIntensity;
float4   EyeVector;
float3   SideVector;
float    ReferenceAlpha;
texture  ImageTexture;
texture  OverlayTexture;
float	 OverlayScale;

sampler Image = sampler_state
{
	Texture = (ImageTexture);
	MagFilter = Linear;
	MinFilter = Anisotropic;
	MipFilter = Linear;
	MaxAnisotropy = 16;
};

sampler Overlay = sampler_state
{
	Texture = (OverlayTexture);
	MagFilter = Linear;
	MinFilter = Linear;
	MipFilter = Linear;
	MipLodBias = 0;
	AddressU = Wrap;
	AddressV = Wrap;
};

sampler ShadowMap0 = sampler_state
{
	Texture = (ShadowMapTexture0);
	MagFilter = Linear;
	MinFilter = Linear;
	MipFilter = Linear;
};

sampler NearShadowDepth = sampler_state
{
	Texture = (ShadowMapTexture0);
	MagFilter = Point;
	MinFilter = Point;
	MipFilter = Point;
	AddressU = Clamp;
	AddressV = Clamp;
};

sampler ShadowMap1 = sampler_state
{
	Texture = (ShadowMapTexture1);
	MagFilter = Point;
	MinFilter = Point;
	MipFilter = Point;
	AddressU = Clamp;
	AddressV = Clamp;
};

sampler ShadowMap2 = sampler_state
{
	Texture = (ShadowMapTexture2);
	MagFilter = Point;
	MinFilter = Point;
	MipFilter = Point;
	AddressU = Clamp;
	AddressV = Clamp;
};

sampler ShadowMap3 = sampler_state
{
	Texture = (ShadowMapTexture3);
	MagFilter = Point;
	MinFilter = Point;
	MipFilter = Point;
	AddressU = Clamp;
	AddressV = Clamp;
};

////////////////////    V E R T E X   I N P U T S    ///////////////////////////

struct VERTEX_INPUT
{
	float4 Position  : POSITION;
	float2 TexCoords : TEXCOORD0;
	float3 Normal    : NORMAL;
	float4x4 Instance : TEXCOORD1;
};

struct VERTEX_INPUT_FOREST
{
	float4 Position  : POSITION;
	float2 TexCoords : TEXCOORD0;
	float3 Normal    : NORMAL;
};

struct VERTEX_INPUT_SIGNAL
{
	float4 Position  : POSITION;
	float2 TexCoords : TEXCOORD0;
	float4 Color     : COLOR0;
};

struct VERTEX_INPUT_TRANSFER
{
	float4 Position  : POSITION;
	float2 TexCoords : TEXCOORD0;
};

////////////////////    V E R T E X   O U T P U T S    /////////////////////////

struct VERTEX_OUTPUT
{
	float4 Position     : POSITION;  // position x, y, z, w
	float4 RelPosition  : TEXCOORD0; // rel position x, y, z; position z
	float2 TexCoords    : TEXCOORD1; // tex coords x, y
	float4 Color        : COLOR0;    // color r, g, b, a
	float4 Normal_Light : TEXCOORD2; // normal x, y, z; light dot
	float4 LightDir_Fog : TEXCOORD3; // light dir x, y, z; fog fade
	float4 Shadow       : TEXCOORD4; // Level9_1<shadow map texture and depth x, y, z> Level9_3<abs position x, y, z, w>
	float ShadowOwner   : TEXCOORD5;
    float3 WetLocalPosition : TEXCOORD6;
};

////////////////////    V E R T E X   S H A D E R S    /////////////////////////

void _VSNormalProjection(in VERTEX_INPUT In, inout VERTEX_OUTPUT Out)
{
	// Project position, normal and copy texture coords
	Out.Position = mul(mul(mul(In.Position, World), View), Projection);
	Out.RelPosition.xyz = mul(In.Position, World).xyz - ViewerPos;
	Out.RelPosition.w = Out.Position.z;
	Out.TexCoords.xy = In.TexCoords;
	Out.Normal_Light.xyz = normalize(mul(In.Normal, (float3x3)World).xyz);
	
	// Normal lighting (range 0.0 - 1.0)
	// Need to calc. here instead of _VSLightsAndShadows() to avoid calling it from VSForest(), where it has gone into pre-shader in Shaders.cs
	Out.Normal_Light.w = dot(Out.Normal_Light.xyz, LightVector_ZFar.xyz) * 0.5 + 0.5;
}

void _VSSignalProjection(uniform bool Glow, in VERTEX_INPUT_SIGNAL In, inout VERTEX_OUTPUT Out)
{
	// Project position, normal and copy texture coords
	float3 relPos = mul(In.Position, World).xyz - ViewerPos;
	// Position 1.5cm in front of signal.
	In.Position.z += 0.015;
	if (Glow) {
		// Position glow a further 1.5cm in front of the light.
		In.Position.z += 0.015;
		// The glow around signal lights scales according to distance; there is a cut-off which controls when the glow
		// starts, a scaling factor which determines how quickly it expands (logarithmically), and ZBias_Lighting.x is
		// an overall "glow power" control which determines the effectiveness of glow on any individual light. This is
		// used to have different glows in the day and night, and to prevent theatre boxes from glowing!
		const float GlowCutOffM = 100;
		const float GlowScalingFactor = 40;
		In.Position.xyz *= log(1 + max(0, length(relPos) - GlowCutOffM) / GlowScalingFactor) * ZBias_Lighting.x;
	}
	Out.Position = mul(mul(mul(In.Position, World), View), Projection);
	Out.RelPosition.xyz = relPos;
	Out.RelPosition.w = Out.Position.z;
	Out.TexCoords.xy = In.TexCoords;
	Out.Color = In.Color;
}

void _VSTransferProjection(in VERTEX_INPUT_TRANSFER In, inout VERTEX_OUTPUT Out)
{
	// Project position, normal and copy texture coords
	Out.Position = mul(mul(mul(In.Position, World), View), Projection);
	Out.RelPosition.xyz = mul(In.Position, World).xyz - ViewerPos;
	Out.RelPosition.w = Out.Position.z;
	Out.TexCoords.xy = In.TexCoords;
	Out.Normal_Light.w = 1;
}

void _VSLightsAndShadows(uniform bool ShaderModel3, in float4 InPosition, inout VERTEX_OUTPUT Out)
{
	// Headlight lighting
	Out.LightDir_Fog.xyz = mul(InPosition, World).xyz - HeadlightPosition.xyz;

	// Optical distance is independent of the camera's pitch, yaw and zoom.
	Out.LightDir_Fog.w = (2.0 / (1.0 + exp(length(Out.RelPosition.xyz) * Fog.a * -2.0))) - 1.0;

	// Absolute position for shadow mapping
	if (ShaderModel3) {
		Out.Shadow = mul(InPosition, World);
	} else {
		Out.Shadow.xyz = mul(mul(InPosition, World), LightViewProjectionShadowProjection0).xyz;
	}
}

VERTEX_OUTPUT VSGeneral(uniform bool ShaderModel3, in VERTEX_INPUT In)
{
	VERTEX_OUTPUT Out = (VERTEX_OUTPUT)0;
	Out.ShadowOwner = ShadowReceiver;
    Out.WetLocalPosition = In.Position.xyz;
	
	if (ShaderModel3) {
		if (determinant(In.Instance) != 0) {
			float instanceIndex = In.Instance[3][3];
			In.Instance[3][3] = 1;
			In.Position = mul(In.Position, transpose(In.Instance));
			In.Normal = mul(In.Normal, (float3x3)transpose(In.Instance));
			if (instanceIndex > 1)
				Out.ShadowOwner = instanceIndex - 1;
		}
	}

	_VSNormalProjection(In, Out);
	_VSLightsAndShadows(ShaderModel3, In.Position, Out);

	// Z-bias to reduce and eliminate z-fighting on track ballast. ZBias is 0 or 1.
	Out.Position.z -= ZBias_Lighting.x * saturate(In.TexCoords.x) / 1000;

	return Out;
}

VERTEX_OUTPUT VSGeneral9_3(in VERTEX_INPUT In)
{
    return VSGeneral(true, In);
}

VERTEX_OUTPUT VSGeneral9_1(in VERTEX_INPUT In)
{
    return VSGeneral(false, In);
}

VERTEX_OUTPUT VSTransfer(uniform bool ShaderModel3, in VERTEX_INPUT_TRANSFER In)
{
	VERTEX_OUTPUT Out = (VERTEX_OUTPUT)0;
	_VSTransferProjection(In, Out);
	_VSLightsAndShadows(ShaderModel3, In.Position, Out);

	// Z-bias to reduce and eliminate z-fighting on track ballast. ZBias is 0 or 1.
	Out.Position.z -= ZBias_Lighting.x * saturate(In.TexCoords.x) / 1000;

	return Out;
}

VERTEX_OUTPUT VSTransfer3(in VERTEX_INPUT_TRANSFER In)
{
    return VSTransfer(true, In);
}

VERTEX_OUTPUT VSTransfer9_1(in VERTEX_INPUT_TRANSFER In)
{
    return VSTransfer(false, In);
}

VERTEX_OUTPUT VSTerrain(uniform bool ShaderModel3, in VERTEX_INPUT In)
{
	VERTEX_OUTPUT Out = (VERTEX_OUTPUT)0;
	_VSNormalProjection(In, Out);
	_VSLightsAndShadows(ShaderModel3, In.Position, Out);
	return Out;
}

VERTEX_OUTPUT VSTerrain9_3(in VERTEX_INPUT In)
{
    return VSTerrain(true, In);
}

VERTEX_OUTPUT VSTerrain9_1(in VERTEX_INPUT In)
{
    return VSTerrain(false, In);
}

VERTEX_OUTPUT VSForest(in VERTEX_INPUT_FOREST In)
{
	VERTEX_OUTPUT Out = (VERTEX_OUTPUT)0;

	// Start with the three vectors of the view.
	float3 upVector = float3(0, -1, 0); // This constant is also defined in Shareds.cs

	// Move the vertex left/right/up/down based on the normal values (tree size).
	float3 newPosition = In.Position.xyz;
	newPosition += (In.TexCoords.x - 0.5f) * SideVector * In.Normal.x;
	newPosition += (In.TexCoords.y - 1.0f) * upVector * In.Normal.y;
	In.Position = float4(newPosition, 1);

	// Project vertex with fixed w=1 and normal=eye.
	Out.Position = mul(mul(mul(In.Position, World), View), Projection);
	Out.RelPosition.xyz = mul(In.Position, World).xyz - ViewerPos;
	Out.RelPosition.w = Out.Position.z;
	Out.TexCoords.xy = In.TexCoords;
	Out.Normal_Light = EyeVector;
	Out.ShadowOwner = ShadowReceiver;

	_VSLightsAndShadows(true, In.Position, Out);

	return Out;
}

VERTEX_OUTPUT VSSignalLight(in VERTEX_INPUT_SIGNAL In)
{
	VERTEX_OUTPUT Out = (VERTEX_OUTPUT)0;
	_VSSignalProjection(false, In, Out);
	return Out;
}

VERTEX_OUTPUT VSSignalLightGlow(in VERTEX_INPUT_SIGNAL In)
{
	VERTEX_OUTPUT Out = (VERTEX_OUTPUT)0;
	_VSSignalProjection(true, In, Out);
	return Out;
}

////////////////////    P I X E L   S H A D E R S    ///////////////////////////

// Gets the ambient light effect.
float _PSGetAmbientEffect(in VERTEX_OUTPUT In)
{
	return In.Normal_Light.w * ZBias_Lighting.y;
}

// Gets the specular light effect.
float _PSGetSpecularEffect(in VERTEX_OUTPUT In)
{
	float3 halfVector = normalize(-In.RelPosition.xyz) + LightVector_ZFar.xyz;
	return In.Normal_Light.w * ZBias_Lighting.w * pow(saturate(dot(In.Normal_Light.xyz, normalize(halfVector))), ZBias_Lighting.z);
}

// Gets the shadow effect.
float3 _Level9_1GetShadowEffect(in VERTEX_OUTPUT In)
{
	return float3(tex2Dlod(ShadowMap0, float4(In.Shadow.xy, 0, 0)).xy, In.Shadow.z);
}

float3 _Level9_3GetShadowEffect(in VERTEX_OUTPUT In)
{
	float depth = In.RelPosition.w;
	float3 rv = 0;
	if (depth < ShadowMapLimit.x) {
		float3 pos0 = mul(In.Shadow, LightViewProjectionShadowProjection0).xyz;
		rv = float3(tex2Dlod(ShadowMap0, float4(pos0.xy, 0, 0)).xy, pos0.z);
	} else {
		if (depth < ShadowMapLimit.y) {
			float3 pos1 = mul(In.Shadow, LightViewProjectionShadowProjection1).xyz;
			rv = float3(tex2Dlod(ShadowMap1, float4(pos1.xy, 0, 0)).xy, pos1.z);
		} else {
			if (depth < ShadowMapLimit.z) {
				float3 pos2 = mul(In.Shadow, LightViewProjectionShadowProjection2).xyz;
				rv = float3(tex2Dlod(ShadowMap2, float4(pos2.xy, 0, 0)).xy, pos2.z);
			} else {
				if (depth < ShadowMapLimit.w) {
					float3 pos3 = mul(In.Shadow, LightViewProjectionShadowProjection3).xyz;
					rv = float3(tex2Dlod(ShadowMap3, float4(pos3.xy, 0, 0)).xy, pos3.z);
				}
			}
		}
	}
	return rv;
}

void _PSApplyShadowColor(inout float3 Color, in VERTEX_OUTPUT In)
{
	float depth = In.RelPosition.w;
	if (depth < ShadowMapLimit.x) {
		Color.rgb *= 0.9;
		Color.r += 0.1;
	} else {
		if (depth < ShadowMapLimit.y) {
			Color.rgb *= 0.9;
			Color.g += 0.1;
		} else {
			if (depth < ShadowMapLimit.z) {
				Color.rgb *= 0.9;
				Color.b += 0.1;
			} else {
				if (depth < ShadowMapLimit.w) {
					Color.rgb *= 0.9;
					Color.rg += 0.1;
				}
			}
		}
	}
}

float VarianceShadow(float3 moments)
{
	float depthDifference = moments.z - moments.x;
	float variance = clamp(moments.y - moments.x * moments.x, 0.00005, 1.0);
	return saturate((depthDifference < 0.00005) + pow(variance / (variance + depthDifference * depthDifference), 50));
}

// Filter comparison results, since interpolating depths or IDs would blend unrelated casters.
float SmoothOwnedShadowEdge(sampler map, float2 texel, float2 mapSize, float receiverDepth, float owner, float bias)
{
	float2 center = floor(texel + 0.5);
	float2 fraction = texel - center;
	float3 offsets = float3(-1, 0, 1);
	float3 weightX = max(0, 1.5 - abs(offsets - fraction.x));
	float3 weightY = max(0, 1.5 - abs(offsets - fraction.y));
	float blocked = 0;
	[unroll]
	for (int y = 0; y < 3; y++)
	{
		[unroll]
		for (int x = 0; x < 3; x++)
		{
			float2 uv = (center + float2(offsets[x], offsets[y]) + 0.5) * mapSize.y;
			float2 caster = tex2Dlod(map, float4(uv, 0, 0)).rg;
			float tap = step(bias, receiverDepth - caster.x);
			if (owner > 0.5)
				tap *= step(0.5, abs(caster.y * 65535 - owner));
			blocked += tap * weightX[x] * weightY[y];
		}
	}
	return blocked / (dot(weightX, 1) * dot(weightY, 1));
}

float SampleOwnedShadow(sampler map, float3 position, float owner, float normalToLight,
	float2 mapSize, float depthRange, float worldTexel, uniform bool close)
{
	float2 texel = position.xy * mapSize.x - 0.5;
	float2 fraction = frac(texel);
	float2 origin = (floor(texel) + 0.5) * mapSize.y;
	float stepUV = mapSize.y;
	float2 sample00 = tex2Dlod(map, float4(origin, 0, 0)).rg;
	float2 sample10 = tex2Dlod(map, float4(origin + float2(stepUV, 0), 0, 0)).rg;
	float2 sample01 = tex2Dlod(map, float4(origin + float2(0, stepUV), 0, 0)).rg;
	float2 sample11 = tex2Dlod(map, float4(origin + stepUV, 0, 0)).rg;
	float4 casterDepth = float4(sample00.r, sample10.r, sample01.r, sample11.r);
	float4 casterOwner = float4(sample00.g, sample10.g, sample01.g, sample11.g) * 65535;
	float4 weight = float4((1 - fraction.y) * float2(1 - fraction.x, fraction.x),
		fraction.y * float2(1 - fraction.x, fraction.x));
	float4 separation = (position.z - casterDepth) * depthRange;
	// At grazing angles, neighbouring texels can be much closer to the light
	// even on the same surface. Account for that slope before comparing depths.
	float incidence = abs(2 * normalToLight - 1);
	float slope = sqrt(saturate(1 - incidence * incidence)) / max(0.26, incidence);
	float bias = 0.025 + depthRange * (2.0 / 65535) + 0.75 * worldTexel * slope;
	float4 blocked = step(bias, separation);
	// The consist is one shadow owner. Tagged roof equipment casts with owner zero.
	if (owner > 0.5)
		blocked *= step(0.5, abs(casterOwner - owner));
	float amount = dot(weight, blocked);
	if (close)
	{
		// Spend the wider filter on edges only. Fully lit and fully shaded texels use four taps.
		[branch]
		if (amount > 0.003 && amount < 0.997)
		{
			float tentBias = (bias + 0.55 * worldTexel * slope) / depthRange;
			float smoothed = SmoothOwnedShadowEdge(map, texel, mapSize, position.z, owner, tentBias);
			float edgeWeight = saturate(4 * min(amount, 1 - amount));
			amount = lerp(amount, smoothed, edgeWeight);
		}
	}
	return 1 - amount;
}

float FirstCascade(in VERTEX_OUTPUT In, float3 position)
{
	return SampleOwnedShadow(NearShadowDepth, position, In.ShadowOwner,
		In.Normal_Light.w, NearShadowMap.xy, ShadowDepthRanges.x, ShadowTexelWorldSize.x, true);
}

float DistantOwnedShadow(sampler map, float3 position, float owner, float depthRange, float worldTexel)
{
	float2 caster = tex2Dlod(map, float4(position.xy, 0, 0)).rg;
	float bias = (0.035 + 0.9 * worldTexel) / depthRange + 2.0 / 65535;
	float blocked = step(bias, position.z - caster.r);
	if (owner > 0.5)
		blocked *= step(0.5, abs(caster.g * 65535 - owner));
	return 1 - blocked;
}

float SecondCascade(in VERTEX_OUTPUT In)
{
	return SampleOwnedShadow(ShadowMap1, mul(In.Shadow, LightViewProjectionShadowProjection1).xyz, In.ShadowOwner,
		In.Normal_Light.w, NearShadowMap.zw, ShadowDepthRanges.y, ShadowTexelWorldSize.y, false);
}

float ThirdCascade(in VERTEX_OUTPUT In)
{
	return DistantOwnedShadow(ShadowMap2, mul(In.Shadow, LightViewProjectionShadowProjection2).xyz, In.ShadowOwner,
		ShadowDepthRanges.z, ShadowTexelWorldSize.z);
}

float SunShadow(uniform bool ShaderModel3, in VERTEX_OUTPUT In)
{
	float depth = In.RelPosition.w;
	float result = 1;
	[branch]
	if (ShadowMapLimit.x > 0 && depth < max(max(ShadowMapLimit.x, ShadowMapLimit.y), max(ShadowMapLimit.z, ShadowMapLimit.w)))
	{
		[branch]
		if (NearShadowMap.x > 0)
		{
			if (!ShaderModel3)
				result = FirstCascade(In, In.Shadow.xyz);
			else if (depth < ShadowMapLimit.x)
			{
				float3 position = mul(In.Shadow, LightViewProjectionShadowProjection0).xyz;
				result = FirstCascade(In, position);
				float blend = smoothstep(ShadowMapLimit.x * 0.86, ShadowMapLimit.x, depth);
				[branch]
				if (ShadowMapLimit.y > 0 && blend > 0)
					result = lerp(result, SecondCascade(In), blend);
			}
			else if (depth < ShadowMapLimit.y)
			{
				result = SecondCascade(In);
				float blend = smoothstep(ShadowMapLimit.y * 0.88, ShadowMapLimit.y, depth);
				[branch]
				if (ShadowMapLimit.z > 0 && blend > 0)
					result = lerp(result, ThirdCascade(In), blend);
			}
			else if (depth < ShadowMapLimit.z)
				result = ThirdCascade(In);
			else
				result = DistantOwnedShadow(ShadowMap3, mul(In.Shadow, LightViewProjectionShadowProjection3).xyz,
					In.ShadowOwner, ShadowDepthRanges.w, ShadowTexelWorldSize.w);
		}
		else if (ShaderModel3)
			result = VarianceShadow(_Level9_3GetShadowEffect(In));
		else
			result = VarianceShadow(_Level9_1GetShadowEffect(In));
	}
	return result;
}

float FixedShadeShadowing(in VERTEX_OUTPUT In)
{
	float shadow = 1;
	// Keep translucent overlays and emissive night textures at authored brightness.
	[branch]
	if (NearShadowMap.x > 0 && ImageTextureIsNight < 0.5 &&
		(ReferenceAlpha < 0 || ReferenceAlpha >= 0.78 || ShadowTrainReceiver > 0.5))
		shadow = SunShadow(true, In);
	return lerp(0.65, 1, shadow);
}

// Gets the overcast color.
float3 _PSGetOvercastColor(in float4 Color, in VERTEX_OUTPUT In)
{
	// Value used to determine equivalent grayscale color.
	const float3 LumCoeff = float3(0.2125, 0.7154, 0.0721);

	float intensity = dot(Color.rgb, LumCoeff);
	return lerp(intensity, Color.rgb, 0.8) * 0.5;
}

// Applies the lighting effect of the train's headlights, including
// fade-in/fade-out animations.
#define PI 3.14159265359
#define MAT_TRAIN_AND_OBJECTS 0
#define MAT_VEGETATION 1
#define MAT_TERRAIN 2
float3 FresnelSchlick(float cosTheta, float3 F0)
{
    return F0 + (1.0f - F0) * pow(saturate(1.0f - cosTheta), 5.0f);
}

float DistributionGGX(float3 N, float3 H, float roughness)
{
    float a = roughness * roughness;
    float a2 = a * a;
    float NdotH = max(dot(N, H), 0.0f);
    float NdotH2 = NdotH * NdotH;
    return a2 / max(PI * (NdotH2 * (a2 - 1.0f) + 1.0f) * (NdotH2 * (a2 - 1.0f) + 1.0f), 0.0001f);
}

float GeometrySchlickGGX(float NdotV, float roughness)
{
    float r = (roughness + 1.0f);
    float k = (r * r) / 8.0f;
    return NdotV / max(NdotV * (1.0f - k) + k, 0.0001f);
}

float GeometrySmith(float3 N, float3 V, float3 L, float roughness)
{
    return GeometrySchlickGGX(max(dot(N, V), 0.0f), roughness) * GeometrySchlickGGX(max(dot(N, L), 0.0f), roughness);
}

float3 CalculatePBRLight(float3 L, float3 V, float3 N, float3 albedo, float roughness, float metallic, float3 lightColor, uniform int materialType)
{
    float3 H = normalize(V + L);
    float NdotL = max(dot(N, L), 0.0f);
    float wrapNdotL = saturate((dot(N, L) + 0.25f) / 1.25f);
    float NdotV = max(dot(N, V), 0.001f);
     
    float3 F0 = lerp(float3(0.04f, 0.04f, 0.04f), albedo, metallic);
    float3 F = FresnelSchlick(max(dot(H, V), 0.0f), F0);
    float NDF = DistributionGGX(N, H, roughness);
    float G = GeometrySmith(N, V, L, roughness);
     
    float3 specular = (NDF * G * F / (4.0f * NdotV * NdotL + 0.001f)) * 1.35f;
    if (materialType == MAT_VEGETATION || materialType == MAT_TERRAIN)
        specular = float3(0.0f, 0.0f, 0.0f);
     
    float3 kD = (float3(1.0f, 1.0f, 1.0f) - F) * (1.0f - metallic);
    return (kD * albedo / PI) * lightColor * wrapNdotL + specular * lightColor * NdotL;
}

// Forward/downward lamp beam. Analytic hood cutoff, not mesh shadow-map occlusion.
#include "SunriseFog.fxh"

void _PSApplyRouteLights(inout float3 color, in float3 albedo, in VERTEX_OUTPUT input)
{
    if (RouteLightCount == 0) return;
    // Match the renderer's 550 m range at the lit surface, even when the lamp is off screen.
    float distanceSquared = dot(input.RelPosition.xyz, input.RelPosition.xyz);
    float visibility = 1 - smoothstep(525.0f * 525.0f, 550.0f * 550.0f, distanceSquared);
    if (visibility <= 0) return;
    float3 position = input.RelPosition.xyz + ViewerPos;
    float3 normal = normalize(input.Normal_Light.xyz);
    float3 illumination = 0;
    [loop]
    for (int i = 0; i < min(RouteLightCount, MAX_ROUTE_LIGHTS); i++)
    {
        float3 delta = position - RouteLightPositions[i].xyz;
        float inverseRadius = RouteLightPositions[i].w;
        float lampDistanceSquared = dot(delta, delta);
        if (lampDistanceSquared * inverseRadius * inverseRadius >= 1) continue;
        float distance = sqrt(lampDistanceSquared);
        float range = distance * inverseRadius;
        float3 ray = delta / max(distance, 0.001f);
        float coneCosine = RouteLightDirections[i].w;
        float cone = coneCosine < 0 ? 1 : smoothstep(coneCosine,
            lerp(coneCosine, 1, 0.35f), dot(ray, RouteLightDirections[i].xyz));
        float facing = saturate(dot(normal, -ray));
        float falloff = 1 - range;
        illumination += RouteLightColors[i].rgb * (RouteLightColors[i].w * cone * facing * falloff * falloff);
    }
    color += albedo * illumination * visibility;
}

void _PSApplySignalCastLights(inout float3 Color, in float3 OriginalColor, in VERTEX_OUTPUT In)
{
    bool isHousing = SignalCastReceiver == 1;
    bool isNight = LightVector_ZFar.y < 0.0f;
    if (!isHousing && !isNight)
        return;

    float3 worldPosition = In.RelPosition.xyz + ViewerPos;
    float3 N = normalize(In.Normal_Light.xyz);
    [loop]
    for (int i = 0; i < min(SignalCastLightCount, MAX_SIGNAL_CAST_LIGHTS); ++i)
    {
        float3 delta = SignalCastLightPositions[i].xyz - worldPosition;
        float distanceSquared = dot(delta, delta);
        float distance = sqrt(distanceSquared);
        float ratio = distance * SignalCastLightPositions[i].w;
        if (ratio < 1.0f)
        {
            float3 L = delta / max(distance, 0.001f);
            float3 ray = -L; // lens to receiving surface
            float3 forward = SignalCastLightDirections[i].xyz;
            // Every signal contribution stays in front of the lens plane.
            float forwardDistance = dot(-delta, forward);
            if (forwardDistance <= 0.0f)
                continue;

            float diffuse = saturate(dot(N, L));

            float3 signalRGB = SignalCastLightColors[i].rgb;
            float maximumChannel = max(signalRGB.r, max(signalRGB.g, signalRGB.b));
            float minimumChannel = min(signalRGB.r, min(signalRGB.g, signalRGB.b));
            bool isWhite = minimumChannel > maximumChannel * 0.50f;

            // Keep the existing coloured spill at night. White spill only reaches coach bodies.
            float beam = 0.0f;
            if (isNight && delta.y >= 0.0f && (!isWhite || SignalCastReceiver == 2))
            {
                float3 beamAxis = forward * 0.9063078f + float3(0.0f, -0.4226183f, 0.0f);
                float angular = smoothstep(0.7660444f, 0.9063078f, dot(ray, beamAxis));
                // Nearby coach roof/side keeps the coach strength. Up-facing surfaces well
                // below the lamp use the weaker ground strength instead.
                float groundWeight = saturate(N.y) * smoothstep(1.5f, 3.5f, delta.y);
                float surfaceStrength = lerp(0.55f, 0.16f, groundWeight);

                // Use the reference's 10 m range, 50% light alpha and 15% short-range gain for coloured spill.
                float spillRatio = isWhite ? ratio : distance / 10.0f;
                float spillEdge = saturate(1.0f - spillRatio * spillRatio);
                float spillGain = isWhite ? 1.0f : 0.5f * 0.15f;
                beam = angular * spillEdge * spillEdge * surfaceStrength * spillGain / (1.0f + 0.12f * distanceSquared);
            }

            // Local hood fill is independent of the down beam. This is the only term allowed
            // above the lens: a small front ellipsoid, ending within 32 cm vertically/laterally.
            // The surface must face the lamp, keeping outward-facing hood surfaces dark.
            float lateralSquared = max(0.0f, distanceSquared - forwardDistance * forwardDistance - delta.y * delta.y);
            float hoodMetric = forwardDistance * forwardDistance / (0.65f * 0.65f)
                + (lateralSquared + delta.y * delta.y) / (0.32f * 0.32f);
            float hood = isHousing ? 0.50f * (1.0f - smoothstep(0.15f, 1.0f, hoodMetric)) : 0.0f;
            // Do not double the brightness where local hood fill meets the main beam.
            float illumination = max(beam, hood);
            // Keep the original white-lamp gain on both the housing and the spill.
            float whiteSignalGain = isWhite ? 0.08f : 1.0f;
            Color += OriginalColor * signalRGB * SignalCastLightColors[i].a
                * illumination * diffuse * whiteSignalGain * LocalFogTransmission(distance, FogMedium);
        }
    }
}

void _PSApplyHeadlights(inout float3 Color, in float3 OriginalColor, in VERTEX_OUTPUT In, uniform float roughness, uniform float intensity)
{
    // Negative count retains the legacy path and its effect parameters.
    // Normal rendering always supplies a count in [0, 128].
    if (ProjectedLightCount >= 0)
    {
        float3 worldPosition = In.RelPosition.xyz + ViewerPos;
        float3 N = normalize(In.Normal_Light.xyz);
        float3 V = normalize(-In.RelPosition.xyz);
        [loop]
        for (int i = 0; i < min(ProjectedLightCount, MAX_PROJECTED_LIGHTS); ++i)
        {
            float3 lightToPixel = worldPosition - ProjectedLightPositions[i].xyz;
            float aperture = ProjectedLightDirections[i].w;
            if (aperture < 0)
            {
                // Short, diffuse transfer on an outward-facing wagon or locomotive end panel.
                // Depth follows the plane of the receiving face, including on curves and gradients.
                float3 faceNormal = ProjectedLightDirections[i].xyz;
                float depth = dot(lightToPixel, faceNormal);
                float3 across = lightToPixel - depth * faceNormal;
                across.y *= 1.10f;
                float radiusSquared = dot(across, across) * aperture * aperture;
                if (depth > -0.40f && depth < 0.46f && radiusSquared < 1)
                {
                    float facing = smoothstep(0.12f, 0.76f, dot(N, faceNormal));
                    float core = 1 - smoothstep(0.36f, 0.52f, radiusSquared);
                    float edge = lerp(0.20f, 1.0f, core) * (1 - smoothstep(0.48f, 1.0f, radiusSquared));
                    float face = smoothstep(-0.40f, -0.14f, depth) * (1 - smoothstep(0.18f, 0.46f, depth));
                    float4 spill = ProjectedLightColors[i];
                    Color += spill.rgb * (spill.a * edge * face * facing * 0.65f) * OriginalColor;
                }
                continue;
            }
            float distanceToLight = length(lightToPixel);
            float signedRange = ProjectedLightPositions[i].w;
            float reciprocalRange = abs(signedRange);
            float distanceRatio = distanceToLight * reciprocalRange;
            if (distanceRatio < 1.0f && reciprocalRange > 0)
            {
                float3 ray = lightToPixel / max(distanceToLight, 0.0001f);
                float coneDot = dot(ray, ProjectedLightDirections[i].xyz);
                float minDot = 1.0f - 2.0f * ProjectedLightDirections[i].w;
                float cabFacing = signedRange < 0
                    ? smoothstep(0.57f, 0.91f, dot(CabHeadlightView, ProjectedLightDirections[i].xyz)) : 0;
                // The forward cab view needs a broad, low-contrast edge, including outside the authored cone.
                float outerDot = minDot - (1.0f - minDot) * 1.65f * cabFacing;
                if (coneDot > outerDot)
                {
                    float angularFade = saturate((coneDot - minDot) / max(1.0f - minDot, 0.0001f));
                    float rangeFade = saturate(1.0f - distanceRatio * distanceRatio);
                    float falloff = angularFade * rangeFade;
                    float3 tint = ProjectedLightColors[i].rgb;
                    if (signedRange < 0)
                    {
                        if (cabFacing > 0)
                        {
                            float cabSpread = smoothstep(outerDot, 1.0f, coneDot);
                            float cabRange = 1.0f - smoothstep(0.28f, 1.0f, distanceRatio);
                            falloff = lerp(falloff, cabSpread * cabRange, cabFacing);
                            // Keep the bulb tint in the core and blend the outer spill into the surrounding mist.
                            float fringe = cabFacing * (1.0f - angularFade);
                            float luminance = dot(tint, float3(0.2126f, 0.7152f, 0.0722f));
                            tint = lerp(tint, luminance.xxx, 0.65f * fringe);
                        }
                        falloff *= WorldFogTransmission(distanceToLight, FogMedium) * exp2(-HeadlightFogExtinction * distanceToLight);
                    }
                    else
                        falloff *= LocalFogTransmission(distanceToLight, FogMedium);
                    float scale = reciprocalRange < 0.02f ? intensity : intensity * 0.15f;
                    float3 lightColor = tint * (ProjectedLightColors[i].a * falloff) * scale;
                    Color += CalculatePBRLight(normalize(-ray + N * 0.20f), V, N, OriginalColor,
                        roughness, 0.0f, lightColor, MAT_TRAIN_AND_OBJECTS);
                }
            }
        }
        return;
    }
	float3 headlightToSurface = normalize(In.LightDir_Fog.xyz);
	float coneDot = dot(headlightToSurface, HeadlightDirection.xyz);

	float shading = step(0, coneDot);
	shading *= step(0, dot(In.Normal_Light.xyz, -headlightToSurface));
	shading *= saturate(HeadlightDirection.w / (1 - coneDot));
	float distanceToLight = length(In.LightDir_Fog.xyz);
	shading *= saturate(1 - distanceToLight * HeadlightRcpDistance) *
        WorldFogTransmission(distanceToLight, FogMedium) * exp2(-HeadlightFogExtinction * distanceToLight);
	shading *= HeadlightPosition.w;
	Color += OriginalColor * HeadlightColor.rgb * HeadlightColor.a * shading;
}

// Applies distance fog to the pixel.
float2 TwilightFog; // sunrise haze, sunset glow

void _PSApplyFog(inout float3 Color, in VERTEX_OUTPUT In)
{
    float distanceM = max(length(In.RelPosition.xyz), 0.0001);
    float daylight = saturate((LightVector_ZFar.y + 0.05) / 0.20);
    float3 fogColor = FogMistColor(Fog.rgb, FogMedium.y, daylight);
    float fogWeight = In.LightDir_Fog.w;
    [branch]
    if (FogMedium.y > 0.0)
        fogWeight = 1.0 - WorldFogTransmission(distanceM, FogMedium);
    [branch]
    if (TwilightFog.x + TwilightFog.y > 0.001)
    {
        float3 viewDirection = In.RelPosition.xyz / distanceM;
        float sunward = smoothstep(0.1, 0.98, dot(viewDirection, LightVector_ZFar.xyz));
        float lowSky = exp2(-max(0.0, viewDirection.y) * 3.0);
        fogColor = SunriseFogColor(fogColor, viewDirection, LightVector_ZFar.xyz, TwilightFog.x);
        fogColor = lerp(fogColor, float3(0.77, 0.43, 0.33),
            TwilightFog.y * (0.20 + 0.27 * sunward) * lowSky);
    }
    Color = lerp(Color, fogColor, fogWeight);
    if (LightningFlash > 0.0f)
    {
        // Approximate scattering along the visible camera ray, stopping at the surface.
        // The cloud lights a broad region of fog that stays fixed as the camera moves.
        float3 ray = In.RelPosition.xyz * LightningVolume.w;
        float3 cloud = (LightningVolume.xyz - ViewerPos) * LightningVolume.w;
        float along = saturate(dot(ray, cloud) / max(dot(ray, ray), 0.000001f));
        float3 separation = ray * along - cloud;
        float spread = exp2(-2.5f * dot(separation, separation));
        float mist = fogWeight;
        float3 atSurface = ray - cloud;
        float surface = 0.04f + 0.25f * (1 - smoothstep(0.10f, 1.50f, dot(atSurface, atSurface)));
        float night = 1 - smoothstep(-0.07f, 0.16f, LightVector_ZFar.y);
        float cloudTransmission = LocalFogTransmission(length(separation) / LightningVolume.w, FogMedium);
        Color += LightningFlash * LightningTint * cloudTransmission *
            (lerp(0.61f, 0.52f, night) * mist * spread + Color * surface);
    }
}

void _PSSceneryFade(inout float4 Color, in VERTEX_OUTPUT In)
{
	if (ReferenceAlpha < 0.01) Color.a = 1;
	Color.a *= saturate((LightVector_ZFar.w - length(In.RelPosition.xyz)) / 50);
}

int CabRainPaneCount;
float4x4 CabRainWorldToCab;
float4 CabRainOrigins[16];
float4 CabRainAxesU[16];
float4 CabRainAxesV[16];
float4 CabRainNormals[16];
float4 CabRainEnabled[16];
float CabRainTime;
float CabRainIntensity;
float CabRainVisibilityStrength;
float CabRainDropRecovery;
float2 CabRainAirflow; // integrated lateral travel (m), smoothed lateral speed (m/s)
float CabRainArrivalTime;
float CabRainSceneAvailable;
float2 CabRainSceneInvSize;
texture CabRainMaskTexture;
texture CabRainSceneTexture;
texture CabRainDropAtlas;
sampler CabRainDropSampler = sampler_state
{
    Texture = (CabRainDropAtlas);
    MinFilter = Linear; MagFilter = Linear; MipFilter = None;
    AddressU = Clamp; AddressV = Clamp;
};
sampler CabRainMaskSampler = sampler_state
{
    Texture = (CabRainMaskTexture);
    MinFilter = Linear; MagFilter = Linear; MipFilter = None;
    AddressU = Clamp; AddressV = Clamp;
};
sampler CabRainSceneSampler = sampler_state
{
    Texture = (CabRainSceneTexture);
    MinFilter = Linear; MagFilter = Linear; MipFilter = None;
    AddressU = Clamp; AddressV = Clamp;
};

// Point sampling prevents interpolating the packed timer bytes at patch edges.
sampler CabRainAgeSampler = sampler_state
{
    Texture = (CabRainMaskTexture);
    MinFilter = Point; MagFilter = Point; MipFilter = None;
    AddressU = Clamp; AddressV = Clamp;
};

struct CabRainOptics
{
    float3 Color;
    float Coverage;
    float BaseAlpha;
    float CombinedAlpha;
};

float CabRainHash(float2 p)
{
    float3 h = frac(float3(p.x, p.y, p.x) * 0.1031f);
    h += dot(h, h.yzx + 33.33f);
    return frac((h.x + h.y) * h.z);
}

// Procedural surface-tension approximation: a sphere intersecting the glass.
// Contact radius is one; capHeight controls the contact angle / lens curvature.
// Small beads are radial; gravity is applied separately to larger footprints.
float4 CabRainSphericalCap(float2 offset, float capHeight, float active, float pixelRadius, float variation, bool running)
{
    if (active < 0.002f || any(abs(offset) > 1.18f)) return 0;
    // Four columns, with resting beads in the first two rows and running drops below them.
    float index = min(7.0f, floor(variation * 8.0f)) + (running ? 8.0f : 0.0f);
    float2 cell = float2(fmod(index, 4), floor(index / 4));
    float2 atlasUV = (cell + saturate(0.5f + offset * float2(0.41f, -0.41f))) * 0.25f;
    float4 drop = tex2Dlod(CabRainDropSampler, float4(atlasUV, 0, 0));
    float rr = dot(offset, offset);
    float r = sqrt(rr);
    float aa = clamp(pixelRadius, 0.025f, 0.85f);
    float edge = 1 - smoothstep(1.0f - aa, 1.15f + aa, r);
    float body = smoothstep(0.28f, 0.82f, drop.a) * edge;
    float sphereRadius = (1 + capHeight * capHeight) / (2 * capHeight);
    float root = sqrt(max(0.0025f, sphereRadius * sphereRadius - min(rr, 1)));
    float height = saturate((root - (sphereRadius - capHeight)) / capHeight);
    height *= lerp(0.7f, 1.25f, dot(drop.rgb, float3(0.30f, 0.59f, 0.11f)));
    float2 slope = offset / root;
    return float4(slope * body, height * body, body) * active;
}

// xy: surface gradient; z: lens height; w: coverage. Stable seed per glass cell.
float4 CabRainBeads(float2 metres, float scale, float seed, float wet, float exposed, float pixelM, float airflow)
{
    float2 q = metres * scale + float2(seed * 13.71f, seed * 4.39f);
    float2 id = floor(q);
    float a = CabRainHash(id + seed);
    float b = CabRainHash(id + seed + 71.3f);
    float c = CabRainHash(id + seed + 29.8f);
    float life = frac(CabRainTime * (0.008f + a * 0.006f) + c);
    // Beads develop rounded lenses after landing, rather than simply fading
    // all droplets up together with the total water mask.
    float growth = lerp(0.70f, 1.0f, smoothstep(0.0f, 0.85f, life));
    growth *= lerp(0.55f, 1, smoothstep(0.03f, 0.65f, exposed));
    float radius = lerp(0.14f, 0.35f, a * a) * growth;
    float physicalRadius = radius / scale;
    float gravity = smoothstep(0.0018f, 0.0055f, physicalRadius);
    float stretch = 1 + gravity * (0.30f + 0.55f * abs(airflow));
    float margin = min(0.49f, radius * max(1, stretch) + 0.015f);
    float2 center = margin + (1 - 2 * margin) * float2(b, c);
    float2 delta = frac(q) - center;
    // The contact line of a small resting bead is circular on the glass.
    // Larger beads stretch along gravity, not a random rotated ellipse.
    delta.x += delta.y * gravity * airflow * 0.35f;
    float2 offset = delta / (radius * float2(1, stretch));
    // Occupancy must not reuse the size random variable: doing so would hide
    // every large bead until the glass was almost completely saturated.
    float occupancy = CabRainHash(id + seed + 173.21f);
    float rain = saturate(CabRainIntensity / 3);
    float density = smoothstep(occupancy - 0.035f, occupancy + 0.035f, wet * lerp(0.26f, 0.88f, rain));
    float fade = (1 - smoothstep(0.94f, 1.0f, life)) * density;
    fade *= smoothstep(0.015f, 0.07f, exposed);
    float capHeight = lerp(0.58f, 0.76f, gravity);
    float4 cap = CabRainSphericalCap(offset, capHeight, fade, pixelM / physicalRadius, c, false);
    cap.y /= stretch;
    return cap;
}

// A separate arrival clock integrates real liquid rain, so new landing events
// stop when rain stops and advance faster at higher precipitation intensity.
float4 CabRainImpacts(float2 metres, float seed, float wet, float exposed, float pixelM)
{
    float intensity = saturate(CabRainIntensity / 3);
    if (CabRainIntensity < 0.001f || wet < 0.004f) return 0;
    float2 q = metres * float2(58, 65) + seed * float2(13.71f, 9.37f);
    float2 cell = floor(q);
    float a = CabRainHash(cell + seed);
    float phase = CabRainArrivalTime * lerp(0.08f, 0.23f, a)
        + CabRainHash(cell + seed + 19);
    float eventNumber = floor(phase);
    float age = frac(phase);
    float2 eventCell = cell + float2(eventNumber * 3.17f, eventNumber * 7.93f);
    float eventRandom = CabRainHash(eventCell + seed + 51);
    float2 center = 0.28f + float2(CabRainHash(eventCell + 27), CabRainHash(eventCell + 91)) * 0.44f;
    float growth = smoothstep(0, 0.025f, age);
    float radius = lerp(0.13f, 0.30f, eventRandom) * lerp(0.35f, 1, growth);
    float2 offset = (frac(q) - center) / radius;
    // Heavier rain reveals more independent events as well as advancing their
    // clock faster. Both size and placement stay independent of occupancy.
    float occupancy = CabRainHash(eventCell + seed + 173);
    float density = smoothstep(occupancy - 0.035f, occupancy + 0.035f, lerp(0.14f, 0.98f, intensity));
    float lifetime = 1 - smoothstep(0.22f, 0.48f, age);
    float secondsSinceLanding = age / max(0.001f, lerp(0.08f, 0.23f, a) * CabRainIntensity);
    // An event that predates the last blade contact cannot return as an old drop.
    float afterBlade = 1 - smoothstep(exposed, exposed + 0.03f, secondsSinceLanding);
    float visibility = growth * lifetime * density * afterBlade * smoothstep(0.004f, 0.035f, wet)
        * smoothstep(0.015f, 0.05f, exposed);
    return CabRainSphericalCap(offset, 0.60f, visibility, pixelM * 65 / radius, eventRandom, false);
}

float4 CabRainRunner(float2 metres, float seed, float wet, float side, float pixelM, float airflow)
{
    // Advect the sliding heads continuously; changing speed never resets rain.
    metres.x -= side * CabRainAirflow.x;
    float lane = floor(metres.x * 44.0f + seed);
    float a = CabRainHash(float2(lane, seed));
    float b = CabRainHash(float2(lane, seed + 19));
    float speed = lerp(0.035f, 0.140f, a * a) * lerp(0.75f, 1.40f, saturate(CabRainIntensity / 3));
    float period = lerp(0.16f, 0.32f, b);
    float y = frac((metres.y + CabRainTime * speed) / period + b) * period;
    float x = (lane + 0.20f + b * 0.60f - seed) / 44.0f;
    x += sin(metres.y * 27 + b * 80) * 0.0011f;
    float headRadius = lerp(0.0025f, 0.0056f, a);
    float behind = y - 0.05f;
    float stretch = lerp(1.08f, 1.60f, a) + airflow * 0.65f + 0.85f * saturate(CabRainIntensity / 3);
    float shear = side * CabRainAirflow.y * behind / max(0.035f, speed);
    float2 offset = float2((metres.x - x + clamp(shear * 0.5f, -0.006f, 0.006f)) / headRadius,
        behind / (headRadius * stretch));
    float4 head = CabRainSphericalCap(offset, 0.74f, 1, pixelM / headRadius, b, true);
    float tail = smoothstep(0, 0.006f, behind) * (1 - smoothstep(0.025f, lerp(0.075f, 0.125f, airflow), behind));
    float trailX = x - clamp(shear, -0.035f, 0.035f);
    tail *= 1 - smoothstep(0.00055f, 0.0018f, abs(metres.x - trailX));
    float runnerDensity = 0.18f + 0.60f * saturate(CabRainIntensity / 3) + 0.18f * wet;
    float active = smoothstep(0.24f, 0.70f, wet) * step(1 - runnerDensity, a);
    head.y /= stretch;
    float2 slope = head.xy + float2(sin(metres.x * 3300), 0) * tail * 0.20f;
    return float4(slope * active, (head.z + tail * 0.12f) * active,
        saturate(head.w + tail * 0.32f) * active);
}

float3 CabRainFilm(float2 screenUV, float2 metres, float film)
{
    // Water flowing in uneven sheets warps and softens the transmitted scene.
    float2 flow = metres * float2(94, 21) + float2(CabRainTime * 0.8f, CabRainTime * 4.0f);
    float2 warp = float2(sin(flow.x + sin(flow.y)), cos(flow.y + cos(flow.x * 0.65f)));
    float2 uv = screenUV + warp * float2(0.005f, 0.007f) * film;
    float2 radius = float2(0.029f, 0.040f) * film;
    float2 x = float2(radius.x, 0);
    float2 y = float2(0, radius.y);
    float3 sample = tex2Dlod(CabRainSceneSampler, float4(uv, 0, 0)).rgb * 0.14f;
    sample += (tex2Dlod(CabRainSceneSampler, float4(uv + x, 0, 0)).rgb
             + tex2Dlod(CabRainSceneSampler, float4(uv - x, 0, 0)).rgb
             + tex2Dlod(CabRainSceneSampler, float4(uv + y, 0, 0)).rgb
             + tex2Dlod(CabRainSceneSampler, float4(uv - y, 0, 0)).rgb) * 0.13f;
    sample += (tex2Dlod(CabRainSceneSampler, float4(uv + (x + y) * 0.63f, 0, 0)).rgb
             + tex2Dlod(CabRainSceneSampler, float4(uv - (x + y) * 0.63f, 0, 0)).rgb
             + tex2Dlod(CabRainSceneSampler, float4(uv + (x - y) * 0.63f, 0, 0)).rgb
             + tex2Dlod(CabRainSceneSampler, float4(uv - (x - y) * 0.63f, 0, 0)).rgb) * 0.085f;
    return sample;
}

CabRainOptics EvaluateCabRain(inout float4 color, in VERTEX_OUTPUT In)
{
    CabRainOptics result = (CabRainOptics)0;
    result.BaseAlpha = color.a;
    result.CombinedAlpha = color.a;
    if (CabRainPaneCount == 0) return result;
    float3 worldPoint = In.RelPosition.xyz + ViewerPos;
    float3 local = mul(float4(worldPoint, 1), CabRainWorldToCab).xyz;
    float3 localDx = ddx(local);
    float3 localDy = ddy(local);
    float airflow = saturate(CabRainAirflow.y / 0.20f);
    [loop]
    for (int i = 0; i < CabRainPaneCount; ++i)
    {
        if (CabRainEnabled[i].x < 0.5f) continue;
        float3 d = local - CabRainOrigins[i].xyz;
        if (abs(dot(d, CabRainNormals[i].xyz)) > CabRainOrigins[i].w) continue;
        float2 uv = float2(dot(d, CabRainAxesU[i].xyz), dot(d, CabRainAxesV[i].xyz));
        if (any(uv < 0) || any(uv > 1)) continue;
        float2 maskUV = float2((uv.x * 95 + 0.5f) / 96,
            (i * 96 + uv.y * 95 + 0.5f) / (96 * CabRainPaneCount));
        float2 water = tex2Dlod(CabRainMaskSampler, float4(maskUV, 0, 0)).rg;
        float2 ageBytes = tex2Dlod(CabRainAgeSampler, float4(maskUV, 0, 0)).ba;
        float exposed = lerp(64, dot(ageBytes, float2(65280, 255)) / 1024,
            saturate(CabRainDropRecovery));
        if (max(water.x, water.y) < 0.002f) continue;
        float2 metres = uv * float2(CabRainAxesU[i].w, CabRainAxesV[i].w);
        float pixelM = 0.55f * max(length(localDx), length(localDy));
        float3 u = normalize(CabRainAxesU[i].xyz);
        float3 v = normalize(CabRainAxesV[i].xyz);
        float paneCenterX = CabRainOrigins[i].x + u.x * CabRainAxesU[i].w * 0.5f;
        float airflowSide = abs(paneCenterX) > 0.05f ? (paneCenterX < 0 ? -1 : 1)
            : (metres.x < CabRainAxesU[i].w * 0.5f ? -1 : 1);
        float4 shape = CabRainBeads(metres, 49, i + 1.31f, water.x, exposed, pixelM, airflow * airflowSide);
        float4 large = CabRainBeads(metres, 23, i + 17.76f, water.x, exposed, pixelM, airflow * airflowSide);
        float4 joined = CabRainBeads(metres, 15, i + 45.18f, water.x * 0.60f, exposed, pixelM, airflow * airflowSide);
        float heavy = smoothstep(1.3f, 2.9f, CabRainIntensity);
        float cluster = CabRainHash(floor(metres * float2(13, 10)) + i);
        float clusteredWetness = water.x * heavy * lerp(0.32f, 0.96f, cluster);
        float4 clustered = CabRainBeads(metres, 34, i + 61.9f, clusteredWetness, exposed, pixelM, airflow * airflowSide);
        float4 runner = CabRainRunner(metres, i + 3.12f, water.x, airflowSide, pixelM, airflow);
        float4 impacts = CabRainImpacts(metres, i + 31.73f, water.x, exposed, pixelM);
        shape = large.z > shape.z ? large : shape;
        shape = joined.z > shape.z ? joined : shape;
        shape = clustered.z > shape.z ? clustered : shape;
        // Stagger extra drops across the whole pane as it saturates. Each layer uses
        // the existing bead sizes and the same local water and wiper exposure maps.
        float crowded = heavy * smoothstep(0.16f, 0.64f, water.x);
        if (crowded > 0.015f && exposed > 0.05f)
        {
            float wetness = water.x * crowded;
            float lateralFlow = airflow * airflowSide;
            [loop]
            for (int layer = 0; layer < 7; ++layer)
            {
                float scale = layer < 3 ? 49 : (layer < 6 ? 34 : 23);
                float seed = i + 83.43f + layer * 29.617f;
                float4 extra = CabRainBeads(metres, scale, seed, wetness, exposed, pixelM, lateralFlow);
                shape = extra.z > shape.z ? extra : shape;
            }
        }
        shape = runner.z > shape.z ? runner : shape;
        shape = impacts.z > shape.z ? impacts : shape;
        // Wetness controls the number of occupied cells, not a second fading
        // layer over each lens. The first new drops stay visible behind a blade.
        // Side and animated door glazing have a lateral normal in pane coordinates.
        float3 paneNormal = CabRainNormals[i].xyz;
        float sidePane = smoothstep(0.55f, 0.85f, abs(paneNormal.x));
        float beadOpacity = lerp(1.40f, 2.40f, sidePane);
        float beadCoverage = saturate(shape.w * smoothstep(0.002f, 0.018f, water.x) * beadOpacity);
        // The same water map governs drops and the continuous film. A freshly swept
        // patch remains clear while rain builds back up around it.
        float film = smoothstep(0.24f, 0.83f, water.x) * smoothstep(0.22f, 0.80f, exposed)
            * lerp(0.14f, 0.27f, heavy);
        float coverage = 1 - (1 - beadCoverage) * (1 - film);
        float opticalStrength = saturate(CabRainVisibilityStrength);
        // Preserve transmitted scenery; visibility loss comes from spatially
        // varying water optics, never a constant dark/opaque pane color.
        coverage *= opticalStrength;
        // An opaque marking/frame on the same atlas must not turn into a hole
        // showing the outside scene when a droplet passes over it.
        coverage *= 1 - smoothstep(0.65f, 0.98f, color.a);
        if (coverage < 0.002f) continue;
        float3 slope = u * shape.x + v * shape.y;
        float3 localOffset = -slope * lerp(0.0017f, 0.0052f, saturate(shape.z)) * opticalStrength;
        // Cab transforms are rigid: inverse rotation's transpose maps these
        // local directions to world directions, expressed here as matrix*vector.
        float3 worldOffset = mul((float3x3)CabRainWorldToCab, localOffset);
        result.Color = 0;
        if (CabRainSceneAvailable > 0.5f)
        {
            float4 projected = mul(mul(float4(worldPoint, 1), View), Projection);
            float2 screenUV = projected.xy / max(projected.w, 0.0001f) * float2(0.5f, -0.5f) + 0.5f;
            float4 shifted = mul(mul(float4(worldPoint + worldOffset, 1), View), Projection);
            float2 refractedUV = shifted.xy / max(shifted.w, 0.0001f) * float2(0.5f, -0.5f) + 0.5f;
            refractedUV = screenUV + clamp(refractedUV - screenUV, -0.010f, 0.010f);
            refractedUV = clamp(refractedUV, CabRainSceneInvSize * 0.5f, 1 - CabRainSceneInvSize * 0.5f);
            float3 background = tex2Dlod(CabRainSceneSampler, float4(refractedUV, 0, 0)).rgb;
            if (film > 0.04f)
                background = lerp(background, CabRainFilm(refractedUV, metres, film), film);
            // A curved water-air interface transmits the scene and catches a soft sky highlight.
            float3 eye = normalize(mul(-In.RelPosition.xyz, (float3x3)CabRainWorldToCab));
            paneNormal *= dot(paneNormal, eye) < 0 ? -1 : 1;
            float3 normal = normalize(paneNormal + slope);
            float fresnel = 0.0204f + 0.9796f * pow(1 - saturate(dot(normal, eye)), 5);
            float3 worldReflection = mul((float3x3)CabRainWorldToCab, reflect(-eye, normal));
            float sky = smoothstep(-0.08f, 0.72f, worldReflection.y);
            float daylight = smoothstep(-0.09f, 0.20f, LightVector_ZFar.y);
            float3 reflected = lerp(float3(0.025f, 0.031f, 0.046f), float3(0.76f, 0.82f, 0.88f), sky * daylight);
            float rim = smoothstep(0.25f, 0.95f, length(shape.xy));
            // The curved edge catches a narrow reflection from the upper sky.
            float highlight = pow(saturate(worldReflection.y), 5) * rim;
            float shininess = min(0.74f, fresnel * 1.32f + 0.22f * highlight);
            // Droplet cores replace a little transmitted light with diffuse sky colour.
            // Keep this within the bead mask so a stronger side drop never tints dry glass.
            float3 diffuseReflection = lerp(float3(0.13f, 0.16f, 0.20f),
                float3(0.52f, 0.58f, 0.64f), daylight);
            float diffuseOpacity = lerp(0.055f, 0.24f, sidePane) * saturate(beadCoverage * 1.5f);
            float rimContrast = lerp(0.28f, 0.38f, sidePane);
            float3 transmission = lerp(background, diffuseReflection, diffuseOpacity);
            result.Color = lerp(transmission * (1 - rimContrast * rim), reflected, shininess);
            result.Color += float3(0.87f, 0.93f, 1.0f) * highlight * (0.12f + daylight * 0.24f);
        }
        else coverage = 0; // No capture: leave the glass unchanged.

        result.Coverage = coverage;
        result.CombinedAlpha = color.a + coverage * (1 - color.a);
        color.a = result.CombinedAlpha;
        break;
    }
    return result;
}

float3 CompositeCabRain(float3 shadedGlass, CabRainOptics rain)
{
    if (rain.Coverage < 0.002f) return shadedGlass;
    // Captured scenery has already been lit, fogged and tone mapped. Composite
    // after those operations so the background does not get processed twice.
    // Preserve the complete dry-glass term. Removing it beneath every droplet
    // would turn tinted glass into bright scene-coloured dots even without glint.
    // Over a uniform scene this produces exactly the same colour as dry glass.
    return (shadedGlass * rain.BaseAlpha
        + rain.Color * rain.Coverage * (1 - rain.BaseAlpha))
        / max(rain.CombinedAlpha, 0.0001f);
}

#include "WaterRainRipples.fxh"

float WetHash(float2 cell)
{
    float3 p = frac(cell.xyx * float3(0.1031f, 0.1030f, 0.0973f));
    p += dot(p, p.yzx + 33.33f);
    return frac((p.x + p.y) * p.z);
}

float WetNoise(float2 p)
{
    float2 cell = floor(p);
    float2 f = frac(p);
    f = f * f * (3 - 2 * f);
    return lerp(lerp(WetHash(cell), WetHash(cell + float2(1, 0)), f.x),
        lerp(WetHash(cell + float2(0, 1)), WetHash(cell + 1), f.x), f.y);
}

float4 SampleWetReflection(float4 projected, float2 distortion, float blur, float confidence)
{
    [branch] if (WetReflectionPlane.y < 0.5f) return 0;
    if (projected.w <= 0.001f) return 0;
    float2 uv = projected.xy / projected.w * float2(0.5f, -0.5f) + 0.5f;
    uv += distortion;
    float edge = min(min(uv.x, uv.y), min(1 - uv.x, 1 - uv.y));
    float coverage = smoothstep(0.004f, 0.065f, edge) * confidence;
    if (coverage <= 0.001f) return 0;

    float2 offset = WetReflectionTexelSize * blur;
    float3 reflected = 0.40f * tex2Dlod(WetReflectionSampler, float4(uv, 0, 0)).rgb;
    reflected += 0.15f * tex2Dlod(WetReflectionSampler, float4(uv + float2(offset.x, 0), 0, 0)).rgb;
    reflected += 0.15f * tex2Dlod(WetReflectionSampler, float4(uv - float2(offset.x, 0), 0, 0)).rgb;
    reflected += 0.15f * tex2Dlod(WetReflectionSampler, float4(uv + float2(0, offset.y), 0, 0)).rgb;
    reflected += 0.15f * tex2Dlod(WetReflectionSampler, float4(uv - float2(0, offset.y), 0, 0)).rgb;
    return float4(reflected, coverage);
}

float4 WetReflection(float3 world, float3 normal, float blur, bool track)
{
    float elevation = abs(world.y - WetReflectionPlane.x);
    world.y = WetReflectionPlane.x;
    float4 projected = mul(float4(world, 1), WetReflectionProjection);
    float onPlane = 1 - smoothstep(track ? 1.8f : 0.70f, track ? 4.4f : 3.0f, elevation);
    return SampleWetReflection(projected, float2(normal.x, -normal.z) * 0.002f, blur, onPlane);
}

float4 WetTrainEnvironment(float3 world, float3 reflectedDirection, float blur)
{
    // Read real scene colour along the reflection ray. The biased point retains
    // some parallax for nearby poles and scenery in the shared mirrored view.
    float3 sampleWorld = world + reflectedDirection * 28.0f;
    sampleWorld.y = 2 * WetReflectionPlane.x - sampleWorld.y;
    float4 projected = mul(float4(sampleWorld, 1), WetReflectionProjection);
    return SampleWetReflection(projected, 0, blur, 1.0f);
}

float WetReflectionReceiver()
{
    if (WetSurfaceKind < 1.5f) return WetReflectionReceivers.x;
    if (WetSurfaceKind < 2.5f) return WetReflectionReceivers.y;
    if (WetSurfaceKind < 4.5f) return WetReflectionReceivers.z;
    return WetReflectionReceivers.w;
}

void _PSApplyWetSurface(inout float3 color, in VERTEX_OUTPUT input)
{
    [branch] if (WetSurfaceKind < 0.5f || WetWeather.x <= 0.001f) return;
    float distanceSquared = dot(input.RelPosition.xyz, input.RelPosition.xyz);
    [branch] if (distanceSquared >= 500 * 500) return;
    float fade = 1 - smoothstep(285 * 285, 500 * 500, distanceSquared);

    float rain = smoothstep(0.01f, 0.48f, WetWeather.x) * fade;
    float3 N = normalize(input.Normal_Light.xyz);
    float3 V = normalize(-input.RelPosition.xyz);
    bool platform = WetSurfaceKind > 4.5f;
    bool train = WetSurfaceKind < 1.5f;
    bool track = WetSurfaceKind > 1.5f && WetSurfaceKind < 2.5f;
    float3 profile = platform ? RoutePlatformWet : train ? RouteTrainWet : RouteTerrainWet;
    float receiver = WetReflectionReceiver();
    float reflectionStrength = WetReflectionStrength * profile.y * receiver;
    rain = saturate(rain * profile.z);
    float3 world = input.RelPosition.xyz + ViewerPos;
    float2 worldXZ = world.xz + WetWeather.zw;
    float upward = saturate(N.y);
    float exposure = train ? smoothstep(-0.55f, -0.02f, N.y) : smoothstep(-0.75f, 0.10f, N.y);
    [branch] if (exposure <= 0) return;
    // Keep paint wetness attached to each moving vehicle.
    float variation = train ? WetNoise(mul(float2x3(
        0.38f, 0.13f, 0.21f, -0.12f, 0.26f, 0.42f), input.WetLocalPosition)) : WetNoise(worldXZ * 0.38f);
    float wetness = rain * exposure * lerp(0.54f, 1.0f, variation);
    float puddle = 0;
    float ripple = 0;
    float2 rippleSlope = 0;
    [branch] if (platform && PlatformPuddlesEnabled > 0.5f && upward > 0.72f)
    {
        float2 sampleXZ = worldXZ;
        float large = WetNoise(sampleXZ * 0.17f);
        float small = WetNoise(sampleXZ * 0.66f + 13.6f);
        float edgeNoise = WetNoise(sampleXZ * 2.15f);
        float retention = max(large, small * 0.93f) * 0.74f + small * 0.16f + edgeNoise * 0.10f;
        float threshold = 0.62f - rain * 0.13f;
        float flatness = smoothstep(0.77f, 0.995f, upward);
        puddle = smoothstep(threshold, threshold + 0.095f, retention) * flatness * rain;
        [branch] if (puddle > 0.015f && distanceSquared < 48 * 48)
        {
            float rippleFade = 1 - smoothstep(24 * 24, 48 * 48, distanceSquared);
            rippleSlope = CalculateWaterRainSplashes(worldXZ, WetWeather.y, puddle * rippleFade, ripple);
            N = normalize(N + float3(rippleSlope.x, 0, rippleSlope.y) * 0.72f);
        }
    }

    float grazing = pow(1 - saturate(dot(N, V)), 4);
    float3 reflection = reflect(-V, N);
    float skyMix = smoothstep(-0.10f, 0.78f, reflection.y);
    float daylight = saturate((LightVector_ZFar.y + 0.10f) * 3.8f);
    float3 sky = lerp(float3(0.09f, 0.12f, 0.15f), float3(0.43f, 0.49f, 0.55f), daylight);
    sky *= lerp(0.48f, 1, skyMix);
    float glint = pow(saturate(dot(reflection, LightVector_ZFar.xyz)), lerp(20.f, 75.f, puddle)) *
        daylight * (1 - 0.75f * Overcast.x);

    color *= 1 - (track ? 0.40f : train ? lerp(0.25f, 0.38f, upward) : 0.21f) * wetness;
    float skyLuma = dot(sky, float3(0.2126f, 0.7152f, 0.0722f));
    float coat = train ? lerp(2.2f, 2.8f, upward) : track ? 1.9f : 1.0f;
    color += lerp(skyLuma.xxx, sky, platform ? 0.12f : 0.35f) *
        ((0.07f + 0.27f * grazing) * coat * wetness * reflectionStrength);
    color += glint * (0.14f * coat * wetness * reflectionStrength + 0.19f * puddle * receiver);

    [branch] if (puddle < 0.12f)
    {
        // A thin coat of rainwater reflects the overcast environment across every wet material.
        // Keep it broad and subdued so the paint, ballast and platform textures remain visible.
        float reflectance = rain * exposure * (1 - smoothstep(0.003f, 0.12f, puddle)) * (0.065f + 0.18f * grazing + 0.055f * upward);
        color = lerp(color, skyLuma.xxx, reflectance * min(coat, 1.55f) * reflectionStrength);
    }

    [branch] if (platform && upward > 0.72f && reflectionStrength > 0.001f)
    {
        // Keep a continuous blurred reflection on the wet platform, with extra definition in the puddles.
        float4 reflected = WetReflection(world, N, profile.x * lerp(2.8f, 1.35f, puddle), false);
        float film = rain * smoothstep(0.72f, 0.98f, upward) * (0.24f + 0.34f * grazing);
        float mirror = saturate(film + puddle * (0.13f + 0.44f * grazing));
        // A missing capture fades back to the same surface colour, so no blue fallback travels across the puddle.
        float strength = saturate(reflectionStrength * 1.65f) * reflected.a;
        // Reflection can show objects darker than the floor, but a dark sample cannot hide the wet floor.
        float3 reflectionColor = max(reflected.rgb, color * 0.94f);
        color = lerp(color, reflectionColor, mirror * strength);
        color += reflected.rgb * (ripple * puddle * 0.025f * strength);
    }
    else if (!platform && !train && upward > 0.30f && reflectionStrength > 0.001f)
    {
        // A wet rail and sleeper reflect the same scene as a wet platform; the rough trackbed spreads it out.
        float4 reflected = WetReflection(world, N, (track ? 3.3f : 5.5f) * profile.x, true);
        float weight = rain * reflected.a * saturate(reflectionStrength * 1.6f) *
            smoothstep(0.30f, 0.95f, upward) * (0.25f + 0.40f * grazing) * (track ? 1.0f : 0.46f);
        color = lerp(color, max(reflected.rgb, color * 0.79f), weight);
    }
    else if (train && reflectionStrength > 0.001f)
    {
        // Screen-space hits add close detail on the nose and sides. The shared scene supplies broader wet reflections.
        float4 reflected = WetTrainEnvironment(world, reflection, profile.x * lerp(3.2f, 2.1f, upward));
        // A front-facing panel can reflect outside the camera. Blend toward the local
        // environment from the same scene capture as the ray approaches its edge.
        [branch] if (reflected.a < 0.45f)
        {
            float4 local = WetReflection(float3(world.x, WetReflectionPlane.x, world.z), N, 4.0f * profile.x, true);
            float localWeight = local.a * 0.60f * (1 - smoothstep(0.08f, 0.45f, reflected.a));
            reflected.rgb = (reflected.rgb * reflected.a + local.rgb * localWeight) / max(0.001f, reflected.a + localWeight);
            reflected.a = saturate(reflected.a + localWeight);
        }
        float weight = wetness * reflected.a * saturate(reflectionStrength * 2.2f) *
            (0.22f + 0.43f * grazing + 0.14f * upward);
        color = lerp(color, max(reflected.rgb, color * 0.76f), weight);
    }
}

float4 PSImage(uniform bool ShaderModel3, uniform bool ClampTexCoords, in VERTEX_OUTPUT In) : COLOR0
{
	const float FullBrightness = 1.0;
	const float ShadowBrightness = 0.5;

	float4 Color = tex2D(Image, In.TexCoords.xy);
	if (ShaderModel3 && ClampTexCoords) {
		// We need to clamp the rendering to within the [0..1] range only.
		if (saturate(In.TexCoords.x) != In.TexCoords.x || saturate(In.TexCoords.y) != In.TexCoords.y) {
			Color.a = 0;
		}
	}

	// Alpha testing:
	CabRainOptics rain = EvaluateCabRain(Color, In);
    clip(Color.a - ReferenceAlpha);
	// Ambient and shadow effects apply first; night-time textures cancel out all normal lighting.
	float directLight = SunShadow(ShaderModel3, In) * saturate(In.Normal_Light.w * 5 - 2);
	float3 litColor = Color.rgb * lerp(ShadowBrightness, FullBrightness, saturate(_PSGetAmbientEffect(In) * directLight + ImageTextureIsNight));
	// Specular effect next.
	litColor += _PSGetSpecularEffect(In) * directLight;
	// Overcast blanks out ambient, shadow and specular effects (so use original Color).
	litColor = lerp(litColor, _PSGetOvercastColor(Color, In), Overcast.x);
	// Night-time darkens everything, except night-time textures.
	litColor *= NightColorModifier;
    _PSApplyWetSurface(litColor, In);
	// Headlights effect use original Color.
	_PSApplyHeadlights(litColor, Color.rgb, In, .8f, 8.0f);
	_PSApplySignalCastLights(litColor, Color.rgb, In);
	_PSApplyRouteLights(litColor, Color.rgb, In);
	// And fogging is last.
	_PSApplyFog(litColor, In);
	if (ShaderModel3) _PSSceneryFade(Color, In);
	//if (ShaderModel3) _PSApplyShadowColor(litColor, In);
	return float4(CompositeCabRain(litColor, rain), Color.a);
}

float4 PSImage9_3(in VERTEX_OUTPUT In) : COLOR0
{
    return PSImage(true, false, In);
}

float4 PSImage9_3Clamp(in VERTEX_OUTPUT In) : COLOR0
{
    return PSImage(true, true, In);
}

float4 PSImage9_1(in VERTEX_OUTPUT In) : COLOR0
{
    return PSImage(false, false, In);
}

float4 PSVegetation(uniform bool ShaderModel3, in VERTEX_OUTPUT In) : COLOR0
{
	float4 Color = tex2D(Image, In.TexCoords.xy);
    // Alpha testing:
    clip(Color.a - ReferenceAlpha);
	// Vegetation uses a softer sunlight response to keep crossed planes from looking flat.
	float3 litColor = Color.rgb * VegetationAmbientModifier;
	// No specular effect for vegetation.
	litColor *= lerp(0.82, 1, SunShadow(ShaderModel3, In));
	litColor = lerp(litColor, _PSGetOvercastColor(Color, In), Overcast.x);
	// Night-time darkens everything, except night-time textures.
	litColor *= NightColorModifier;
	// Headlights effect use original Color.
	_PSApplyHeadlights(litColor, Color.rgb, In, .85f, 10.0f);
	_PSApplySignalCastLights(litColor, Color.rgb, In);
	_PSApplyRouteLights(litColor, Color.rgb, In);
	// And fogging is last.
	_PSApplyFog(litColor, In);
	_PSSceneryFade(Color, In);
	return float4(litColor, Color.a);
}

float4 PSVegetation9_1(in VERTEX_OUTPUT In) : COLOR0
{
	return PSVegetation(false, In);
}

float4 PSVegetation9_3(in VERTEX_OUTPUT In) : COLOR0
{
	return PSVegetation(true, In);
}

float4 PSTerrain(uniform bool ShaderModel3, in VERTEX_OUTPUT In) : COLOR0
{
	const float FullBrightness = 1.0;
	const float ShadowBrightness = 0.5;

	float4 Color = tex2D(Image, In.TexCoords.xy);
	// Ambient and shadow effects apply first; night-time textures cancel out all normal lighting.
	float directLight = SunShadow(ShaderModel3, In) * saturate(In.Normal_Light.w * 5 - 2);
	float3 litColor = Color.rgb * lerp(ShadowBrightness, FullBrightness, saturate(_PSGetAmbientEffect(In) * directLight + ImageTextureIsNight));
	// No specular effect for terrain.
	// Overcast blanks out ambient, shadow and specular effects (so use original Color).
	litColor = lerp(litColor, _PSGetOvercastColor(Color, In), Overcast.x);
	// Night-time darkens everything, except night-time textures.
	litColor *= NightColorModifier;
	// Overlay image for terrain.
	litColor.rgb *= tex2D(Overlay, In.TexCoords.xy * OverlayScale).rgb * 2;
    _PSApplyWetSurface(litColor, In);
	// Headlights effect use original Color.
	_PSApplyHeadlights(litColor, Color.rgb, In, .9f, 14.0f);
	_PSApplySignalCastLights(litColor, Color.rgb, In);
	_PSApplyRouteLights(litColor, Color.rgb, In);
	// And fogging is last.
	_PSApplyFog(litColor, In);
	_PSSceneryFade(Color, In);
	//if (ShaderModel3) _PSApplyShadowColor(litColor, In);
	return float4(litColor, Color.a);
}

float4 PSTerrain9_3(in VERTEX_OUTPUT In) : COLOR0
{
    return PSTerrain(true, In);
}

float4 PSTerrain9_1(in VERTEX_OUTPUT In) : COLOR0
{
    return PSTerrain(false, In);
}

float4 PSDarkShade(in VERTEX_OUTPUT In) : COLOR0
{
	const float ShadowBrightness = 0.5;

	float4 Color = tex2D(Image, In.TexCoords.xy);
    // Alpha testing:
    CabRainOptics rain = EvaluateCabRain(Color, In);
    clip(Color.a - ReferenceAlpha);
	// Fixed ambient and shadow effects at darkest level.
	float3 litColor = Color.rgb * ShadowBrightness;
	// No specular effect for dark shade.
	// Overcast blanks out ambient, shadow and specular effects (so use original Color).
	litColor = lerp(litColor, _PSGetOvercastColor(Color, In), Overcast.x);
	litColor *= FixedShadeShadowing(In);
	// Night-time darkens everything, except night-time textures.
	litColor *= NightColorModifier;
    _PSApplyWetSurface(litColor, In);
	// Headlights effect use original Color.
	_PSApplyHeadlights(litColor, Color.rgb, In, .8f, 8.0f);
	_PSApplySignalCastLights(litColor, Color.rgb, In);
	_PSApplyRouteLights(litColor, Color.rgb, In);
	// And fogging is last.
	_PSApplyFog(litColor, In);
	_PSSceneryFade(Color, In);
	return float4(CompositeCabRain(litColor, rain), Color.a);
}

float4 PSHalfBright(in VERTEX_OUTPUT In) : COLOR0
{
	const float HalfShadowBrightness = 0.75;

	float4 Color = tex2D(Image, In.TexCoords.xy);
    // Alpha testing:
    CabRainOptics rain = EvaluateCabRain(Color, In);
    clip(Color.a - ReferenceAlpha);
	// Fixed ambient and shadow effects at mid-dark level.
	float3 litColor = Color.rgb * HalfShadowBrightness;
	// No specular effect for half-bright.
	// Overcast blanks out ambient, shadow and specular effects (so use original Color).
	litColor = lerp(litColor, _PSGetOvercastColor(Color, In), Overcast.y);
	litColor *= FixedShadeShadowing(In);
	// Night-time darkens everything, except night-time textures.
	litColor *= HalfNightColorModifier;
    _PSApplyWetSurface(litColor, In);
	// Headlights effect use original Color.
	_PSApplyHeadlights(litColor, Color.rgb, In, .8f, 8.0f);
	_PSApplySignalCastLights(litColor, Color.rgb, In);
	_PSApplyRouteLights(litColor, Color.rgb, In);
	// And fogging is last.
	_PSApplyFog(litColor, In);
	_PSSceneryFade(Color, In);
	return float4(CompositeCabRain(litColor, rain), Color.a);
}

float4 PSFullBright(in VERTEX_OUTPUT In) : COLOR0
{
	float4 Color = tex2D(Image, In.TexCoords.xy);
    // Alpha testing:
    CabRainOptics rain = EvaluateCabRain(Color, In);
    clip(Color.a - ReferenceAlpha);
	// Fixed ambient and shadow effects at brightest level.
	float3 litColor = Color.rgb * FixedShadeShadowing(In);
	// No specular effect for full-bright.
	// No overcast effect for full-bright.
	// No night-time effect for full-bright.
	if (ImageTextureIsNight < 0.5f && max(Color.r, max(Color.g, Color.b)) < 0.92f)
        _PSApplyWetSurface(litColor, In);
    // Headlights effect use original Color.
	_PSApplyHeadlights(litColor, Color.rgb, In, .8f, 8.0f);
	_PSApplySignalCastLights(litColor, Color.rgb, In);
	_PSApplyRouteLights(litColor, Color.rgb, In);
	// And fogging is last.
	_PSApplyFog(litColor, In);
	_PSSceneryFade(Color, In);
	return float4(CompositeCabRain(litColor, rain), Color.a);
}

float4 PSSignalLight(in VERTEX_OUTPUT In) : COLOR0
{
	float4 Color = tex2D(Image, In.TexCoords.xy);
    // Alpha testing:
    clip(Color.a - ReferenceAlpha);
	// No ambient and shadow effects for signal lights.
	// Apply signal coloring effect.
	float3 litColor = lerp(Color.rgb, In.Color.rgb, Color.r);
	// No specular effect, overcast effect, night-time darkening, headlights or fogging effect for signal lights.
	return float4(litColor, Color.a * SignalLightIntensity);
}

////////////////////    T E C H N I Q U E S    /////////////////////////////////

////////////////////////////////////////////////////////////////////////////////
// IMPORTANT: ATI graphics cards/drivers do NOT like mixing shader model      //
//            versions within a technique/pass. Always use the same vertex    //
//            and pixel shader versions within each technique/pass.           //
////////////////////////////////////////////////////////////////////////////////

struct SceneReflectionOutput
{
    float4 Color : SV_Target0;
    float4 Geometry : SV_Target1;
};

SceneReflectionOutput WriteSceneReflection(float4 color, VERTEX_OUTPUT input)
{
    SceneReflectionOutput output;
    output.Color = color;
    output.Geometry = 0;
    [branch] if (SceneReflectionGeometryEnabled > 0.5f)
    {
        float3 position = mul(float4(input.RelPosition.xyz + ViewerPos, 1), View).xyz;
        float3 normal = normalize(mul(input.Normal_Light.xyz, (float3x3)View));
        float2 packed = normal.xy / max(dot(abs(normal), 1.0f.xxx), 0.001f);
        if (normal.z < 0)
            packed = (1 - abs(packed.yx)) * float2(packed.x < 0 ? -1 : 1, packed.y < 0 ? -1 : 1);
        float weight = 0;
        if (WetSurfaceKind >= 0.5f && WetReflectionReceiver() > 0.5f)
        {
            // Dry materials, underframes and distant surfaces only contribute hit depth.
            float exposure = smoothstep(-0.62f, 0.04f, normalize(input.Normal_Light.xyz).y);
            float3 profile = WetSurfaceKind > 4.5f ? RoutePlatformWet : WetSurfaceKind < 1.5f ? RouteTrainWet : RouteTerrainWet;
            float wetness = saturate(smoothstep(0.01f, 0.45f, WetWeather.x) * profile.z) * profile.y;
            float fresnel = pow(1 - saturate(dot(normal, normalize(-position))), 3);
            bool weakSurface = (WetSurfaceKind > 1.5f && WetSurfaceKind < 2.5f) ||
                (WetSurfaceKind > 3.5f && WetSurfaceKind < 4.5f);
            // The platform already has a planar reflection. Use gentle SSR only when that capture is missing.
            float response = weakSurface ? (WetSurfaceKind < 2.5f ? -0.26f : -0.12f) :
                WetSurfaceKind > 4.5f ? (WetReflectionPlane.y > 0.5f ? 0 : 0.20f) : 0.76f;
            weight = wetness * exposure * response * (0.25f + 0.75f * fresnel) *
                (1 - smoothstep(120.0f, 220.0f, -position.z));
        }
        output.Geometry = float4(packed, min(max(-position.z, 0), 60000), weight);
    }
    return output;
}

SceneReflectionOutput PSImageGeometry(VERTEX_OUTPUT In) { return WriteSceneReflection(PSImage9_3(In), In); }
SceneReflectionOutput PSTransferGeometry(VERTEX_OUTPUT In) { return WriteSceneReflection(PSImage9_3Clamp(In), In); }
SceneReflectionOutput PSVegetationGeometry(VERTEX_OUTPUT In) { return WriteSceneReflection(PSVegetation9_3(In), In); }
SceneReflectionOutput PSTerrainGeometry(VERTEX_OUTPUT In) { return WriteSceneReflection(PSTerrain9_3(In), In); }
SceneReflectionOutput PSDarkShadeGeometry(VERTEX_OUTPUT In) { return WriteSceneReflection(PSDarkShade(In), In); }
SceneReflectionOutput PSHalfBrightGeometry(VERTEX_OUTPUT In) { return WriteSceneReflection(PSHalfBright(In), In); }
SceneReflectionOutput PSFullBrightGeometry(VERTEX_OUTPUT In) { return WriteSceneReflection(PSFullBright(In), In); }

technique ImageLevel9_1 {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSGeneral9_1();
		PixelShader = compile ps_4_0 PSImage9_1();
	}
}

technique ImageLevel9_3 {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSGeneral9_3();
		PixelShader = compile ps_4_0 PSImageGeometry();
	}
}

technique TransferLevel9_1 {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSTransfer9_1();
		PixelShader = compile ps_4_0 PSImage9_1();
	}
}

technique TransferLevel9_3 {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSTransfer3();
		PixelShader = compile ps_4_0 PSTransferGeometry();
	}
}

technique Forest {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSForest();
		PixelShader = compile ps_4_0 PSVegetationGeometry();
	}
}

technique VegetationLevel9_1 {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSGeneral9_1();
		PixelShader = compile ps_4_0 PSVegetation9_1();
	}
}

technique VegetationLevel9_3 {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSGeneral9_3();
		PixelShader = compile ps_4_0 PSVegetationGeometry();
	}
}

technique TerrainLevel9_1 {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSTerrain9_1();
		PixelShader = compile ps_4_0 PSTerrain9_1();
	}
}

technique TerrainLevel9_3 {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSTerrain9_3();
		PixelShader = compile ps_4_0 PSTerrainGeometry();
	}
}

technique DarkShadeLevel9_1 {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSGeneral9_1();
		PixelShader = compile ps_4_0 PSDarkShade();
	}
}

technique DarkShadeLevel9_3 {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSGeneral9_3();
		PixelShader = compile ps_4_0 PSDarkShadeGeometry();
	}
}

technique HalfBrightLevel9_1 {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSGeneral9_1();
		PixelShader = compile ps_4_0 PSHalfBright();
	}
}

technique HalfBrightLevel9_3 {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSGeneral9_3();
		PixelShader = compile ps_4_0 PSHalfBrightGeometry();
	}
}

technique FullBrightLevel9_1 {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSGeneral9_1();
		PixelShader = compile ps_4_0 PSFullBright();
	}
}

technique FullBrightLevel9_3 {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSGeneral9_3();
		PixelShader = compile ps_4_0 PSFullBrightGeometry();
	}
}

technique SignalLight {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSSignalLight();
		PixelShader = compile ps_4_0 PSSignalLight();
	}
}

technique SignalLightGlow {
	pass Pass_0 {
		VertexShader = compile vs_4_0 VSSignalLightGlow();
		PixelShader = compile ps_4_0 PSSignalLight();
	}
}
