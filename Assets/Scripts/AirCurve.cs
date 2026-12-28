namespace VacuumPlumes
{
    /// <summary>
    /// How real air thins with height: measured for Earth (US Standard Atmosphere 1976), as shares of
    /// the value at the ground. Simple exponential air is close up to about 120 km, but far too thin
    /// above it (at 200 km by hundreds of times), where the sun heats the real one.
    /// </summary>
    public static class AirCurve
    {
        /// <summary>The scale height (m) the game gives Earth: other planets' heights are measured against it.</summary>
        public const double EarthScaleHeight = 8477;

        // Kilometres, density (kg/m3), pressure (Pa).
        private static readonly double[] Table =
        {
            0, 1.2250, 101325, 5, 0.73643, 54048, 10, 0.41351, 26500, 15, 0.19476, 12112,
            20, 0.088910, 5529.3, 25, 0.040084, 2549.2, 30, 0.018410, 1197.0, 35, 0.0084634, 574.59,
            40, 0.0039957, 287.14, 45, 0.0019663, 149.10, 50, 0.0010269, 79.779, 55, 5.6810e-4, 42.525,
            60, 3.0968e-4, 21.959, 65, 1.6321e-4, 10.930, 70, 8.2829e-5, 5.2209, 75, 3.9921e-5, 2.3881,
            80, 1.8458e-5, 1.0525, 85, 8.2196e-6, 0.44568, 90, 3.416e-6, 0.18359, 95, 1.393e-6, 0.075966,
            100, 5.604e-7, 0.032011, 110, 9.708e-8, 7.1042e-3, 120, 2.222e-8, 2.5382e-3, 130, 8.152e-9, 1.2505e-3,
            140, 3.831e-9, 7.2028e-4, 150, 2.076e-9, 4.5422e-4, 160, 1.233e-9, 3.0395e-4, 180, 5.194e-10, 1.5271e-4,
            200, 2.541e-10, 8.4736e-5, 250, 6.073e-11, 2.4767e-5, 300, 1.916e-11, 8.7704e-6, 350, 7.014e-12, 3.4498e-6,
            400, 2.803e-12, 1.4518e-6, 450, 1.184e-12, 6.4468e-7, 500, 5.215e-13, 3.0236e-7, 600, 1.137e-13, 8.2130e-8,
            700, 3.070e-14, 3.1908e-8, 800, 1.136e-14, 1.7036e-8, 900, 5.759e-15, 1.0873e-8, 1000, 3.561e-15, 7.5138e-9,
        };

        public static double Density(double altitude, double scaleHeight) => Share(altitude, scaleHeight, 1);

        public static double Pressure(double altitude, double scaleHeight) => Share(altitude, scaleHeight, 2);

        private static double Share(double altitude, double scaleHeight, int column)
        {
            var km = System.Math.Max(altitude, 0) * EarthScaleHeight / scaleHeight / 1000;
            var last = (Table.Length / 3) - 2;
            var i = 0;
            while (i < last && km > Table[(i + 1) * 3])
            {
                i++;
            }

            // Even in the logarithm between two heights; past the table on at the last rate.
            var at = (km - Table[i * 3]) / (Table[(i + 1) * 3] - Table[i * 3]);
            var low = System.Math.Log(Table[(i * 3) + column]);
            var high = System.Math.Log(Table[((i + 1) * 3) + column]);
            return System.Math.Exp(low + ((high - low) * at)) / Table[column];
        }
    }
}
