namespace VacuumPlumes
{
    using System.Collections.Generic;
    using UnityEngine;

    /// <summary>One nozzle as the plumes see it; <see cref="EngineNozzle"/> reads it from the game.</summary>
    public abstract class Nozzle
    {
        public string Name = "nozzle";

        /// <summary>The craft it is on: nozzles of different crafts never share a plume.</summary>
        public object Craft;
        public Vector3 Position;

        /// <summary>The way the gas leaves.</summary>
        public Vector3 Back = Vector3.down;
        public Vector3 Forward = Vector3.forward;
        public Vector3 Velocity;
        public float Radius = 0.3f;

        /// <summary>N and kg/s, of this nozzle alone.</summary>
        public float Thrust;
        public float Flow;
        public bool Burning;

        /// <summary>The colour of the game's own smoke for this engine; alpha: how dense (0: it doesn't smoke).</summary>
        public Color Smoke = Color.clear;

        /// <summary>How far the exhaust expands past the nozzle, as the game works it out: its smoke thins with it.</summary>
        public float Expansion = 1f;

        /// <summary>1 if its exhaust can burn on in the air (soot and leftover fuel), 0 if not.</summary>
        public float Soot;

        /// <summary>The physics body it sits on: the streaks turn with it.</summary>
        public Transform Body;

        /// <summary>How far it counts in its group's averages, 0 to 1 (NozzleGroup), and its flow when it last burned.</summary>
        internal float Ramp;
        internal float LastFlow;

        internal float Weight => this.Ramp * this.LastFlow;

        /// <summary>Reads the nozzle as it is now; false once it no longer exists.</summary>
        public abstract bool Read();
    }

    /// <summary>
    /// The nozzles that share one plume, and what the plume takes from them: thrust and flow added
    /// up over the burning ones; place, direction and speed averaged by flow. A nozzle that starts
    /// or stops counts in or out of the averages over RampTime, so the plume's start slides
    /// instead of jumping.
    /// </summary>
    public class NozzleGroup
    {
        private const float RampTime = 0.3f;

        private Transform _sideBody;
        private Vector3 _sideLocal;
        private bool _wasBurning;
        private readonly List<Vector2> _across = new List<Vector2>();

        public NozzleGroup(List<Nozzle> nozzles)
        {
            this.Nozzles = nozzles;
            this.Refresh(0f);
        }

        public List<Nozzle> Nozzles { get; }

        public bool Burning { get; private set; }

        public float Thrust { get; private set; }

        public float Flow { get; private set; }

        public Vector3 Position { get; private set; }

        public Vector3 Back { get; private set; } = Vector3.down;

        public Vector3 Velocity { get; private set; }

        /// <summary>The nozzles' smoke colour (alpha: how dense) and expansion, averaged by flow.</summary>
        public Color Smoke { get; private set; } = Color.clear;

        public float Expansion { get; private set; } = 1f;

        /// <summary>How much of the exhaust can burn on in the air (EntryFire), averaged by flow.</summary>
        public float Soot { get; private set; }

        /// <summary>Of the circle around the nozzles; for one nozzle its own.</summary>
        public float Radius { get; private set; } = 0.3f;

        /// <summary>How far apart the nozzles are: their average (rms) distance from the middle, 0 for one.</summary>
        public float Spread { get; private set; }

        /// <summary>
        /// Lobes: how many (the burning engines on the cluster's outside, 0 for a single one), the
        /// angle of the first from Side times that number, and how far they are there (0 to 1: they
        /// flatten and grow back when the number changes).
        /// </summary>
        public int LobeCount { get; private set; }

        public float LobePhase { get; private set; }

        public float LobeSize { get; private set; }

        /// <summary>
        /// The bright beam along the plume's middle: 1 behind a single engine, 0 behind several (asked for
        /// by the user). Counted by flow, so a small steering engine beside a large one hardly counts.
        /// </summary>
        public float Beam { get; private set; } = 1f;

        /// <summary>The direction the streaks are counted from, fixed to the craft.</summary>
        public Vector3 Side { get; private set; } = Vector3.forward;

        public string Name => this.Nozzles.Count == 0 ? "no nozzle" : (this.Nozzles.Count == 1 ? this.Nozzles[0].Name : $"{this.Nozzles.Count} nozzles ({this.Nozzles[0].Name}, ...)");

        /// <summary>The frame's velocity changed while no nozzle is left to read it from.</summary>
        public void Shift(Vector3 position, Vector3 velocity)
        {
            this.Position += position;
            this.Velocity += velocity;
        }

        /// <summary>Reads the nozzles as they are now; dt: game time since the last call that moved time.</summary>
        public void Refresh(float dt)
        {
            for (var i = this.Nozzles.Count - 1; i >= 0; i--)
            {
                if (!this.Nozzles[i].Read())
                {
                    this.Nozzles.RemoveAt(i);
                }
            }

            this.Burning = false;
            this.Thrust = 0f;
            this.Flow = 0f;
            foreach (var nozzle in this.Nozzles)
            {
                if (nozzle.Burning)
                {
                    this.Burning = true;
                    this.Thrust += nozzle.Thrust;
                    this.Flow += nozzle.Flow;
                    nozzle.LastFlow = nozzle.Flow;
                }
            }

            if (this.Nozzles.Count == 0)
            {
                // The last values stay: the gas still flying is measured against them.
                this._wasBurning = false;
                return;
            }

            // With nothing burning the weights stay as they were.
            if (this.Burning)
            {
                var total = 0f;
                foreach (var nozzle in this.Nozzles)
                {
                    var to = nozzle.Burning ? 1f : 0f;
                    nozzle.Ramp = this._wasBurning ? Mathf.MoveTowards(nozzle.Ramp, to, dt / RampTime) : to;
                    total += nozzle.Weight;
                }

                if (total <= 0f)
                {
                    foreach (var nozzle in this.Nozzles)
                    {
                        nozzle.Ramp = nozzle.Burning ? 1f : 0f;
                    }
                }
            }

            this._wasBurning = this.Burning;
            var sum = 0f;
            var squares = 0f;
            foreach (var nozzle in this.Nozzles)
            {
                sum += nozzle.Weight;
                squares += nozzle.Weight * nozzle.Weight;
            }

            if (squares > 0f)
            {
                this.Beam = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.2f, 1.9f, sum * sum / squares));
            }

            this.Average();
            this.TurnSide();
            this.FindLobes(dt);
        }

        /// <summary>
        /// The lobes of nozzles at these places across the thrust: those on the outline (the furthest
        /// out in some direction from the cluster's middle), and the even spacing that fits them best,
        /// so a ring with engines out keeps its spacing. Returns how well it fits (1: exactly).
        /// </summary>
        public static float Lobes(List<Vector2> places, Vector2 middle, out int count, out float phase)
        {
            count = 0;
            phase = 0f;
            if (places.Count < 2)
            {
                return 0f;
            }

            var far = 0f;
            foreach (var place in places)
            {
                far = Mathf.Max(far, (place - middle).magnitude);
            }

            if (far < 1e-3f)
            {
                return 0f;
            }

            const int Directions = 72;
            var angles = new List<float>();
            foreach (var place in places)
            {
                var outside = false;
                for (var i = 0; i < Directions && !outside; i++)
                {
                    var angle = i * 2f * Mathf.PI / Directions;
                    var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    var most = float.MinValue;
                    foreach (var other in places)
                    {
                        most = Mathf.Max(most, Vector2.Dot(other - middle, direction));
                    }

                    outside = Vector2.Dot(place - middle, direction) > most - (0.02f * far);
                }

                if (!outside || (place - middle).magnitude < 0.2f * far)
                {
                    continue;
                }

                // Behind another in the same direction (engines in a line): one lobe for both.
                var own = Mathf.Atan2(place.y - middle.y, place.x - middle.x);
                var hidden = false;
                foreach (var angle in angles)
                {
                    hidden |= Mathf.Abs(Mathf.DeltaAngle(own * Mathf.Rad2Deg, angle * Mathf.Rad2Deg)) < 5f;
                }

                if (!hidden)
                {
                    angles.Add(own);
                }
            }

            if (angles.Count < 2)
            {
                return 0f;
            }

            var best = 0f;
            for (var n = angles.Count; n <= Mathf.Max(2 * angles.Count, 8); n++)
            {
                var sum = Vector2.zero;
                foreach (var angle in angles)
                {
                    sum += new Vector2(Mathf.Cos(n * angle), Mathf.Sin(n * angle)) / angles.Count;
                }

                // More lobes than engines only where that fits clearly better.
                var fit = sum.magnitude - (n > angles.Count ? 0.2f : 0f);
                if (fit > best)
                {
                    best = fit;
                    count = n;
                    phase = Mathf.Atan2(sum.y, sum.x);
                }
            }

            return Mathf.Clamp01(best + (count > angles.Count ? 0.2f : 0f));
        }

        private void FindLobes(float dt)
        {
            if (!this.Burning)
            {
                return;
            }

            var e1 = Vector3.ProjectOnPlane(this.Side, this.Back).normalized;
            var e2 = Vector3.Cross(this.Back, e1);
            this._across.Clear();

            // Around the middle of the whole cluster, engines that are out included.
            var middle = Vector2.zero;
            foreach (var nozzle in this.Nozzles)
            {
                var from = nozzle.Position - this.Position;
                middle += new Vector2(Vector3.Dot(from, e1), Vector3.Dot(from, e2)) / this.Nozzles.Count;
                if (nozzle.Burning)
                {
                    var away = nozzle.Position - this.Position;
                    this._across.Add(new Vector2(Vector3.Dot(away, e1), Vector3.Dot(away, e2)));
                }
            }

            var fit = Lobes(this._across, middle, out var count, out var phase);
            if (count == this.LobeCount || this.LobeSize <= 0f)
            {
                var fresh = this.LobeCount == 0 && dt <= 0f;
                this.LobeCount = count;
                this.LobePhase = phase;
                this.LobeSize = fresh ? fit : Mathf.MoveTowards(this.LobeSize, fit, dt / RampTime);
            }
            else
            {
                this.LobeSize = Mathf.MoveTowards(this.LobeSize, 0f, dt / RampTime);
            }
        }

        /// <summary>This nozzle's share of the group's light (they add up to 1).</summary>
        public float Share(Nozzle nozzle)
        {
            var total = 0f;
            foreach (var other in this.Nozzles)
            {
                total += other.Weight;
            }

            return total > 0f ? nozzle.Weight / total : 0f;
        }

        private void Average()
        {
            var first = this.Nozzles[0];
            var total = 0f;
            foreach (var nozzle in this.Nozzles)
            {
                total += nozzle.Weight;
            }

            var even = total <= 0f;
            total = even ? this.Nozzles.Count : total;
            var offset = Vector3.zero;
            var velocity = Vector3.zero;
            var back = Vector3.zero;
            var radius = 0f;
            var smoke = Vector3.zero;
            var dense = 0f;
            var expansion = 0f;
            var soot = 0f;
            foreach (var nozzle in this.Nozzles)
            {
                var share = (even ? 1f : nozzle.Weight) / total;
                offset += share * (nozzle.Position - first.Position);
                velocity += share * (nozzle.Velocity - first.Velocity);
                back += share * nozzle.Back;
                radius += share * nozzle.Radius;
                dense += share * nozzle.Smoke.a;
                smoke += share * nozzle.Smoke.a * new Vector3(nozzle.Smoke.r, nozzle.Smoke.g, nozzle.Smoke.b);
                expansion += share * nozzle.Expansion;
                soot += share * nozzle.Soot;
            }

            this.Position = first.Position + offset;
            this.Velocity = first.Velocity + velocity;
            this.Back = back.sqrMagnitude > 1e-6f ? back.normalized : first.Back;

            smoke /= Mathf.Max(dense, 1e-6f);
            this.Smoke = new Color(smoke.x, smoke.y, smoke.z, dense);
            this.Expansion = expansion;
            this.Soot = soot;

            var spread = 0f;
            foreach (var nozzle in this.Nozzles)
            {
                var away = nozzle.Position - this.Position;
                var across = Vector3.ProjectOnPlane(away, this.Back).magnitude;
                radius = Mathf.Max(radius, (even ? 1f : nozzle.Ramp) * (across + nozzle.Radius));
                spread += (even ? 1f : nozzle.Weight) / total * away.sqrMagnitude;
            }

            this.Radius = radius;
            this.Spread = Mathf.Sqrt(spread);
        }

        private void TurnSide()
        {
            var kept = false;
            foreach (var nozzle in this.Nozzles)
            {
                kept |= nozzle.Body != null && nozzle.Body == this._sideBody;
            }

            if (kept)
            {
                this.Side = this._sideBody.rotation * this._sideLocal;
                return;
            }

            // The first time from the nozzle itself; when its body has left the group, the
            // direction goes on as it was, now fixed to another nozzle's body.
            var side = this._sideLocal == Vector3.zero ? this.Nozzles[0].Forward : this.Side;
            this._sideBody = this.Nozzles[0].Body;
            this._sideLocal = this._sideBody != null ? Quaternion.Inverse(this._sideBody.rotation) * side : side;
            this.Side = side;
        }
    }
}
