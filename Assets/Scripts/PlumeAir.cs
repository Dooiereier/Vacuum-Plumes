namespace VacuumPlumes
{
    using ModApi.Planet;

    /// <summary>
    /// The air as the plumes see it: the planet's own at the ground, thinning with height as real air
    /// does (AirCurve, scaled by the planet's scale height), and without the game's cutoff (which
    /// PlanetAtmosphereData.SampleAltitude applies), so it goes on smoothly past the atmosphere's top.
    /// </summary>
    public static class PlumeAir
    {
        public static double Density(IPlanetAtmosphereData air, double altitude)
        {
            if (air == null || !air.HasPhysicsAtmosphere || air.ScaleHeight <= 0)
            {
                return 0;
            }

            return air.SurfaceAirDensity * AirCurve.Density(altitude, air.ScaleHeight);
        }

        /// <summary>The pressure: the game's own at the ground (PlanetAtmosphereData.SampleAltitude's formula).</summary>
        public static double Pressure(IPlanetAtmosphereData air, double altitude)
        {
            if (air == null || !air.HasPhysicsAtmosphere || air.ScaleHeight <= 0)
            {
                return 0;
            }

            var ground = PlanetAtmosphereData.CalculateAirPressure(0, air.ScaleHeight, air.SurfaceAirDensity, air.MeanSurfaceTemperature, air.MeanMassPerMolecule);
            return ground * AirCurve.Pressure(altitude, air.ScaleHeight);
        }

        /// <summary>
        /// The radius where the exhaust's push matches the air's pressure: √(thrust / (π × pressure)).
        /// In near-vacuum the cap (Maximum Size) decides.
        /// </summary>
        public static float MaxRadius(double thrust, double pressure, float cap)
        {
            if (pressure <= 0)
            {
                return cap;
            }

            var radius = System.Math.Sqrt(System.Math.Max(thrust, 0) / (System.Math.PI * pressure));
            return (float)System.Math.Min(radius, cap);
        }
    }
}
