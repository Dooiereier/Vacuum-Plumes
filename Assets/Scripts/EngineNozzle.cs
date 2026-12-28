namespace VacuumPlumes
{
    using Assets.Scripts.Craft.Parts.Modifiers.Propulsion;
    using ModApi.Craft;
    using ModApi.Craft.Parts.Modifiers.Propulsion;
    using ModApi.Craft.Propulsion;
    using UnityEngine;

    /// <summary>A nozzle of an engine in the game (one <see cref="ExhaustSystemScript"/>). Only reads.</summary>
    public class EngineNozzle : Nozzle
    {
        private const float ThrustToNewtons = 100f;

        private readonly IReactionEngine _engine;
        private bool _smokeRead;

        public EngineNozzle(ExhaustSystemScript exhaust, IReactionEngine engine, int exhaustsOnEngine)
        {
            this.Exhaust = exhaust;
            this._engine = engine;
            this.ExhaustsOnEngine = exhaustsOnEngine;
            this.Name = exhaust.name;
            this.Read();
        }

        public ExhaustSystemScript Exhaust { get; }

        /// <summary>An engine's thrust and flow are shared evenly by its nozzles (those switched on).</summary>
        public int ExhaustsOnEngine { get; set; }

        public override bool Read()
        {
            if (this.Exhaust == null)
            {
                this.Burning = false;
                return false;
            }

            var exhaust = this.Exhaust.transform;
            var scale = exhaust.lossyScale;
            var body = this.Exhaust.GetComponentInParent<Rigidbody>(true);
            this.Position = exhaust.position;
            this.Back = -exhaust.up;
            this.Forward = exhaust.forward;
            this.Body = body != null ? body.transform : null;
            this.Velocity = body != null ? body.GetPointVelocity(this.Position) : Vector3.zero;
            this.Radius = Mathf.Max(0.3f, this.Exhaust.NozzleRadius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z)));

            // Burning: the engine has thrust and mass flow, and its flame is on. CurrentThrust is in
            // hundredths of a newton: the game itself multiplies it by 100 before working out the
            // Isp (RocketEngineScript.CalculateRocketPerformance).
            var nozzles = Mathf.Max(1, this.ExhaustsOnEngine);
            // A craft that just got out of the game's Physics Distance stands still in the frame, with its last thrust.
            this.Burning = (this.Craft as ICraftScript)?.IsPhysicsEnabled != false
                && this.Exhaust.gameObject.activeInHierarchy && this._engine != null
                && this._engine.CurrentMassFlowRate > 1e-4f && this._engine.CurrentThrust > 1f;
            this.Thrust = this.Burning ? this._engine.CurrentThrust * ThrustToNewtons / nozzles : 0f;
            this.Flow = this.Burning ? this._engine.CurrentMassFlowRate / nozzles : 0f;
            this.Expansion = Mathf.Max(1f, this.Exhaust.ExpansionRatio);
            if (this.Burning && !this._smokeRead)
            {
                // The engine's own smoke colour: the player's if painted, else the fuel's. It can't
                // change in flight. Jets have no plume up here, so they get no smoke from us.
                this._smokeRead = true;
                var data = (this._engine as RocketEngineScript)?.Data;
                this.Smoke = data != null && data.HasSmoke ? data.SmokeColor : Color.clear;
                this.Soot = Burns(data?.FuelType) ? 1f : 0f;
                PlumeLog.Debug($"{this.Name}: smoke colour {this.Smoke}, fuel {data?.FuelType?.Id ?? "unknown"}{(this.Soot > 0f ? " (can make a burning ball)" : string.Empty)}.");
            }

            return true;
        }

        /// <summary>Fuels with carbon: kerosene, methane and solid fuel leave soot and gas that burns on in the air. Hydrogen and the others don't.</summary>
        private static bool Burns(FuelType fuel)
        {
            var id = fuel?.Id ?? string.Empty;
            return id == "Solid" || id.EndsWith("RP1") || id.EndsWith("CH4") || fuel?.FuelComponentId == "RP1" || fuel?.FuelComponentId == "CH4";
        }
    }
}
