namespace VacuumPlumes
{
    using UnityEngine;

    /// <summary>
    /// Sunlight that passed low over the planet before it reaches the gas (Design-plume-colour.md): the lower its ray came, the
    /// more air it crossed, which takes out blue first, then green, then red. PlumeVolume.shader works out the same for each
    /// spot's colour (Dusk, Hue); here is how bright a ring is lit.
    /// </summary>
    public static class PlumeDusk
    {
        private static readonly int PlanetId = Shader.PropertyToID("_DuskPlanet");
        private static readonly int SunId = Shader.PropertyToID("_DuskSun");
        private static readonly int AirId = Shader.PropertyToID("_DuskAir");

        /// <summary>How much green light one vertical column of Earth's air takes out (optical depth): the air itself about 0.1, haze the rest.</summary>
        private const float Column = 0.16f;
        private const float EarthDensity = 1.225f;

        /// <summary>A camera shows dim things brighter than they are: the light left, to this power.</summary>
        private const float Eye = 0.35f;

        /// <summary>For the shader, once per frame before anything is drawn.</summary>
        public static void Set(in PlumeFrame frame)
        {
            var on = Works(frame);
            var air = Air(frame);
            Shader.SetGlobalVector(PlanetId, new Vector4(frame.PlanetCentre.x, frame.PlanetCentre.y, frame.PlanetCentre.z, frame.PlanetRadius));
            Shader.SetGlobalVector(SunId, new Vector4(frame.ToSun.x, frame.ToSun.y, frame.ToSun.z, on ? frame.DuskColours : 0f));
            Shader.SetGlobalVector(AirId, air);
        }

        /// <summary>How bright the sun lights gas here (0..1).</summary>
        public static float Light(Vector3 position, in PlumeFrame frame)
        {
            if (!Works(frame))
            {
                return 1f;
            }

            var air = Air(frame);
            var toCentre = frame.PlanetCentre - position;
            var along = Vector3.Dot(toCentre, frame.ToSun);
            var low = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-air.z, air.z, along));
            var over = (toCentre - (frame.ToSun * along)).magnitude - frame.PlanetRadius;
            var depth = low * air.x * Mathf.Exp(Mathf.Min(-over / air.y, 5f));
            var left = (0.3f * Mathf.Exp(-0.5f * depth)) + (0.6f * Mathf.Exp(-depth)) + (0.1f * Mathf.Exp(-2f * depth));
            return Mathf.Pow(left, Eye);
        }

        public static bool Works(in PlumeFrame frame)
        {
            return frame.HasSun && frame.DuskColours > 0f && frame.PlanetRadius > 0f && frame.AirHeight > 0f && frame.AirGround > 0f;
        }

        /// <summary>x: depth of a ray that just touches the ground; y: how fast that falls with height (m); z: how far (m) before and past the ray's lowest point its air lies.</summary>
        private static Vector4 Air(in PlumeFrame frame)
        {
            var height = Mathf.Max(frame.AirHeight, 1f);
            var way = Mathf.Sqrt(2f * Mathf.PI * frame.PlanetRadius * 0.8f * height);
            return new Vector4(Column * (frame.AirGround / EarthDensity) * way / height, 0.85f * height, 1.5f * Mathf.Sqrt(frame.PlanetRadius * height), 0f);
        }
    }
}
