using System;

namespace RealisticBrakes.Core
{
 public static class ShoeFriction
    {
        private static readonly double[] Speeds = { 0, 20, 40, 60, 120 };
        private static readonly double[] Frictions = { 0.27, 0.15, 0.105, 0.09, 0.09 };

        /// <summary>
        /// The friction the game's one force stands for: the constant one that
        /// stops a car from 50 km/h in the same distance as the curve does.
        /// Chosen here, so that a stop from there is as long as it was.
        /// </summary>
        public const double Reference = 0.1205;

        /// <summary>A shoe's friction at <paramref name="speed"/> m/s.</summary>
        public static double At(double speed)
        {
            var kmh = Math.Abs(speed) * 3.6;
            for (var i = 1; i < Speeds.Length; i++)
                if (kmh < Speeds[i])
                    return Frictions[i - 1] + (Frictions[i] - Frictions[i - 1]) * (kmh - Speeds[i - 1]) / (Speeds[i] - Speeds[i - 1]);
            return Frictions[Frictions.Length - 1];
        }

        /// <summary>
        /// What to multiply the cylinder's force by at <paramref name="speed"/>
        /// m/s. With its wheels sliding (<paramref name="slide"/>, 0 to 1) the
        /// shoes don't rub and the rails do the braking, so the game's own
        /// force for a slide stands. The curve goes to a hundredth, so that a
        /// steady speed gives a steady force, but not the slide's share: a step
        /// there set the wheels sliding and gripping by turns.
        /// </summary>
        public static double Factor(double speed, double slide = 0)
        {
            var factor = Math.Round(At(speed) / Reference, 2);
            slide = Math.Max(0, Math.Min(1, slide));
            return factor + (1 - factor) * slide;
        }

        /// <summary>
        /// What to multiply the game's force per kg by for a car without a
        /// rigging of its own (<see cref="BrakeRigging"/>): the game brakes by
        /// the greater of the cylinder's factor <paramref name="air"/> and the
        /// hand brake's <paramref name="hand"/>, and only the cylinder's share
        /// follows <paramref name="friction"/>.
        /// </summary>
        public static double ForceMultiplier(double air, double hand, double friction)
        {
            air = Math.Max(0, Math.Min(1, air));
            hand = Math.Max(0, Math.Min(1, hand));
            var factor = Math.Max(air, hand);
            return factor > 0.001 ? Math.Max(air * friction, hand) / factor : 1;
        }
    }
}
