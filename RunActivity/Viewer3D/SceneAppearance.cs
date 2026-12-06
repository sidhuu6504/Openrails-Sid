using System;
using Microsoft.Xna.Framework;
using Orts.Formats.Msts;
using ORTS.Settings;

namespace Orts.Viewer3D
{
    internal readonly record struct SceneAppearance(SceneColorGrade? Grade, float DarknessChange, float MoonlightChange)
    {
        public const int ColorControlCount = 5;
        public const int ControlCount = 7;
        public const int ProfileCount = 6;

        public float Darkness => 1f + DarknessChange;
        public float Moonlight => 1f + MoonlightChange;

        public static int FirstControl(WeatherType weather, bool night)
        {
            int weatherIndex = weather switch
            {
                WeatherType.Rain => 1,
                WeatherType.Snow => 2,
                _ => 0,
            };
            return (weatherIndex * 2 + (night ? 1 : 0)) * ControlCount;
        }

        public static bool IsNight(float sunHeight) => sunHeight < 0f;

        public static int Read(int[] profiles, int index) =>
            profiles != null && index < profiles.Length ? Math.Clamp(profiles[index], -100, 100) : 0;

        public static SceneAppearance ForFrame(UserSettings settings, WeatherType weather, float sunHeight)
        {
            var profiles = settings.SceneAppearanceProfiles;
            if (profiles == null || profiles.Length == 0)
                return default;

            bool night = IsNight(sunHeight);
            int first = FirstControl(weather, night);
            // Fade the active profile through the horizon without using another weather or time profile.
            float weight = MathHelper.SmoothStep(0f, 1f, Math.Clamp(Math.Abs(sunHeight) / 0.08f, 0f, 1f)) / 100f;
            var levels = new Vector4(Read(profiles, first), Read(profiles, first + 1),
                Read(profiles, first + 2), Read(profiles, first + 3)) * weight;
            float tint = Read(profiles, first + 4) * weight;
            SceneColorGrade? grade = levels == Vector4.Zero && tint == 0f ? null : new SceneColorGrade(levels, tint);
            float darkness = night ? Read(profiles, first + 5) * weight : 0f;
            float moonlight = night ? Read(profiles, first + 6) * weight : 0f;
            return new SceneAppearance(grade, darkness, moonlight);
        }
    }
}