// COPYRIGHT 2009 - 2023 by the Open Rails project.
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

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORTS.Common;

namespace Orts.Viewer3D
{
    [CallOnThread("Render")]
    public class WaterShader : Shader
    {
        readonly EffectParameter world;
        readonly EffectParameter view;
        readonly EffectParameter projection;
        readonly EffectParameter lightVector;
        readonly EffectParameter sunColor;
        readonly EffectParameter fog;
        readonly EffectParameter viewerPos;
        readonly EffectParameter time;
        readonly EffectParameter deepWaterColor;
        readonly EffectParameter shallowWaterColor;
        readonly EffectParameter waveScale;
        readonly EffectParameter waveSpeed;
        readonly EffectParameter distortionScale;
        readonly EffectParameter fresnelPower;
        readonly EffectParameter fresnelBias;
        readonly EffectParameter specularPower;
        readonly EffectParameter hasReflection;
        readonly EffectParameter baseTexture;
        readonly EffectParameter normalMapTexture;
        readonly EffectParameter reflectionTexture;
        readonly EffectParameter reflectionProjection;
        readonly EffectParameter rainIntensity;

        public WaterShader(GraphicsDevice graphicsDevice)
            : base(graphicsDevice, "WaterShader")
        {
            world = Parameters["World"];
            view = Parameters["View"];
            projection = Parameters["Projection"];
            lightVector = Parameters["LightVector"];
            sunColor = Parameters["SunColor"];
            fog = Parameters["Fog"];
            viewerPos = Parameters["ViewerPos"];
            time = Parameters["Time"];
            deepWaterColor = Parameters["DeepWaterColor"];
            shallowWaterColor = Parameters["ShallowWaterColor"];
            waveScale = Parameters["WaveScale"];
            waveSpeed = Parameters["WaveSpeed"];
            distortionScale = Parameters["DistortionScale"];
            fresnelPower = Parameters["FresnelPower"];
            fresnelBias = Parameters["FresnelBias"];
            specularPower = Parameters["SpecularPower"];
            hasReflection = Parameters["HasReflection"];
            baseTexture = Parameters["BaseTexture"];
            normalMapTexture = Parameters["NormalMapTexture"];
            reflectionTexture = Parameters["ReflectionTexture"];
            reflectionProjection = Parameters["ReflectionProjection"];
            rainIntensity = Parameters["RainIntensity"];

            // Active natural water with prominent ripples, animated swell, and dancing sun glitter
            deepWaterColor?.SetValue(new Vector4(0.03f, 0.07f, 0.06f, 1.0f));
            shallowWaterColor?.SetValue(new Vector4(0.06f, 0.13f, 0.10f, 1.0f));
            waveScale?.SetValue(0.09f);
            waveSpeed?.SetValue(0.085f);
            distortionScale?.SetValue(0.024f);
            fresnelPower?.SetValue(4.0f);
            fresnelBias?.SetValue(0.12f);
            specularPower?.SetValue(180.0f);
            hasReflection?.SetValue(0.0f);
            rainIntensity?.SetValue(0.0f);
        }

        public void SetMatrix(Matrix w, ref Matrix v, ref Matrix p)
        {
            world?.SetValue(w);
            view?.SetValue(v);
            projection?.SetValue(p);
        }

        public void SetEnvironment(Vector3 lightDir, Vector3 sunCol, Vector4 fogParam, Vector3 camPos, float elapsedTime, float rain = 0.0f)
        {
            lightVector?.SetValue(lightDir);
            sunColor?.SetValue(sunCol);
            fog?.SetValue(fogParam);
            viewerPos?.SetValue(camPos);
            time?.SetValue(elapsedTime);
            rainIntensity?.SetValue(rain);
        }

        public float RainIntensity
        {
            set => rainIntensity?.SetValue(value);
        }

        public Texture2D BaseTexture
        {
            set => baseTexture?.SetValue(value);
        }

        public Texture2D NormalMapTexture
        {
            set => normalMapTexture?.SetValue(value);
        }

        internal void SetReflection(Texture2D texture, Matrix capturedProjection)
        {
            reflectionTexture?.SetValue(texture);
            if (texture != null)
                reflectionProjection?.SetValue(capturedProjection);
            hasReflection?.SetValue(texture != null ? 1f : 0f);
        }
    }
}
