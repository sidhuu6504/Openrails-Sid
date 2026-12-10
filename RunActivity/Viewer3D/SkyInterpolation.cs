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

namespace Orts.Viewer3D
{
    internal static class SkyInterpolation
    {
        internal const int Steps = 72;
        const double SecondsPerDay = 24 * 60 * 60;
        const double SecondsPerStep = SecondsPerDay / Steps;

        internal static void GetDirections(Vector3[] solarPositions, Vector3[] lunarPositions, double clockTime,
            int daylightOffsetHours, out Vector3 solarDirection, out Vector3 lunarDirection)
        {
            double seconds = (clockTime + daylightOffsetHours * 3600d) % SecondsPerDay;
            if (seconds < 0)
                seconds += SecondsPerDay;

            // Resolve the samples from the current clock even after a rewind or a midnight crossing.
            double position = seconds / SecondsPerStep;
            int first = (int)position % Steps;
            int second = (first + 1) % Steps;
            float fraction = (float)(position - (int)position);
            solarDirection = Vector3.Normalize(Vector3.Lerp(solarPositions[first], solarPositions[second], fraction));
            lunarDirection = Vector3.Normalize(Vector3.Lerp(lunarPositions[first], lunarPositions[second], fraction));
        }
    }
}
