using System.Globalization;

namespace RealisticBrakes.Core
{
 public static class PressureText
    {
        /// <summary>One pound per square inch, Pa.</summary>
        public const double PsiPascals = 6894.757;

        /// <summary>Whether pressures read in psi rather than bar.</summary>
        public static bool Psi { get; set; }

        /// <summary>The unit's name.</summary>
        public static string Unit => Psi ? "psi" : "bar";

        /// <summary><paramref name="gauge"/> Pa as a number in the unit: bar by <paramref name="barFormat"/>, psi in whole pounds.</summary>
        public static string Number(double gauge, string barFormat = "F1") =>
            Psi ? (gauge / PsiPascals).ToString("F0", CultureInfo.InvariantCulture)
                : (gauge / Air.Bar).ToString(barFormat, CultureInfo.InvariantCulture);

        /// <summary>As <see cref="Number"/>, with the unit.</summary>
        public static string Of(double gauge, string barFormat = "F1") => $"{Number(gauge, barFormat)} {Unit}";
    }
}
