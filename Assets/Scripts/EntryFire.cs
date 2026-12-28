namespace VacuumPlumes
{
    using UnityEngine;

    /// <summary>
    /// The burning ball round the engines of a craft that brakes into the wind (Design-colliding-plumes.md, the entry burn):
    /// leftover fuel and soot of the exhaust burning in the air it is blown back by. One per plume. Heights, colours and
    /// speeds are fitted to video of Falcon 9 entry burns.
    /// </summary>
    public class EntryFire
    {
        /// <summary>
        /// Full in air of the first density (kg/m³; about 60 km up on Earth), gone at the second (about 75 km): it burns with the
        /// air. The videos don't tell heights: an estimate.
        /// </summary>
        private const float FullDensity = 3e-4f;
        private const float NoDensity = 4e-5f;

        /// <summary>How far the exhaust points into the wind (cosine), and how fast that is (m/s), from nothing to all of it.</summary>
        private const float FacingFrom = 0.5f;
        private const float FacingFull = 0.8f;
        private const float SpeedFrom = 400f;
        private const float SpeedFull = 800f;

        /// <summary>
        /// The billows go by at this part of the wind's speed. In the videos every picture, 1/30 s apart, shows a new pattern:
        /// slower looks like a slow fire.
        /// </summary>
        private const float FlowShare = 0.35f;

        /// <summary>The noise repeats after this many radii of flow (both its sizes: 0.42 and 1.05 tiles a radius).</summary>
        private const float FlowWrap = 100f / 21f;

        /// <summary>Seconds in which it grows as the engine lights, is blown apart when it stops, follows other changes; and the green flash.</summary>
        private const float GrowTime = 0.5f;
        private const float OutTime = 0.25f;
        private const float EaseTime = 0.25f;
        private const float GreenTime = 0.12f;
        private const float SmallAtFirst = 0.12f;

        /// <summary>How far a fire that hardly burns (thin air) is torn apart.</summary>
        private const float WeakTorn = 0.22f;

        /// <summary>Hot spots round the ring: about what the videos show, not the number of engines.</summary>
        private const float Bumps = 8f;

        /// <summary>The push of the wind that holds a plume in, as EnginePlume.WindShare: for how much narrower the wake of a ball is.</summary>
        private const float WindShare = 0.33f;

        private readonly Transform _parent;
        private readonly int _layer;
        private PlumeFire _fire;
        private bool _wasBurning;
        private float _lit;
        private float _out = 1f;
        private float _flow;
        private float _radius;
        private Vector3 _axis = Vector3.forward;

        public EntryFire(Transform parent, int layer)
        {
            this._parent = parent;
            this._layer = layer;
        }

        /// <summary>How much of the ball there is, 0 to 1: with height, speed, direction and fuel.</summary>
        public float Amount { get; private set; }

        /// <summary>Its size as it lights, 0 to 1.</summary>
        public float Grown => Mathf.SmoothStep(0f, 1f, this._lit / GrowTime);

        /// <summary>How wide the gas behind the ball is, as a share of a plume's width without one.</summary>
        public float Wake { get; private set; } = 1f;

        public void Destroy()
        {
            this._fire?.Destroy();
            this._fire = null;
        }

        public void Clear()
        {
            this.Amount = 0f;
            this._out = 1f;
            this._wasBurning = false;
            this._fire?.Hide();
        }

        /// <summary>One frame of game time.</summary>
        public void Step(float dt, NozzleGroup group, in PlumeFrame frame)
        {
            var burning = group.Burning && frame.Release;
            var wind = group.Velocity - frame.AirVelocity;
            var speed = wind.magnitude;
            var target = 0f;
            if (burning && speed > SpeedFrom && frame.EntryFire > 0f && frame.Density > NoDensity && group.Soot > 0f && PlumeFire.Available)
            {
                var push = frame.Density * speed * speed;
                var radius = (float)System.Math.Sqrt(group.Thrust / (System.Math.PI * (frame.Pressure + push)));
                target = frame.EntryFire * group.Soot * Smooth(SpeedFrom, SpeedFull, speed)
                    * Smooth(FacingFrom, FacingFull, Vector3.Dot(group.Back, wind / speed))
                    * Smooth(Mathf.Log(NoDensity), Mathf.Log(FullDensity), Mathf.Log((float)frame.Density))
                    * Smooth(1.2f, 2f, radius / group.Radius);
                var ease = this._wasBurning && this.Amount > 0f ? 1f - Mathf.Exp(-dt / EaseTime) : 1f;
                this._radius = Mathf.Lerp(this._radius, radius, ease);
                this._axis = -wind / speed;
                this.Wake = Mathf.Sqrt((float)((frame.Pressure + (WindShare * push)) / (frame.Pressure + push)));
            }

            if (burning)
            {
                if (!this._wasBurning)
                {
                    this._lit = 0f;
                    this.Amount = target;
                }

                this._lit += dt;
                this._out = 0f;
                this.Amount = Mathf.Lerp(this.Amount, target, 1f - Mathf.Exp(-dt / EaseTime));
                this.Amount = this.Amount < 0.002f && target <= 0f ? 0f : this.Amount;
            }
            else
            {
                this._out = Mathf.Min(this._out + (dt / OutTime), 1f);
            }

            this._wasBurning = burning;
            this._flow = (this._flow + (dt * FlowShare * speed / Mathf.Max(this._radius, 1f))) % FlowWrap;
        }

        /// <summary>Once per frame before the cameras draw: at the engines as they are now.</summary>
        public void Build(NozzleGroup group, bool visible)
        {
            if (!visible || this.Amount <= 0f || this._out >= 1f)
            {
                this._fire?.Hide();
                return;
            }

            this._fire ??= new PlumeFire(false, this._parent, this._layer);

            // Straight into the wind it sits round the engines; at an angle it goes along with the exhaust.
            var middle = group.Position + (0.35f * this._radius * (group.Back + this._axis));
            var green = 1f - Mathf.Clamp01(this._lit / GreenTime);
            this._fire.ShowBall(middle, this._radius, this._axis, group.Side, this._flow, Bumps, Mathf.Lerp(SmallAtFirst, 1f, this.Grown), Mathf.Clamp01(this.Amount), (1.2f * this._out) + (WeakTorn * (1f - Mathf.Clamp01(this.Amount))), green);
        }

        public void Fill(Camera camera)
        {
            this._fire?.Fill(camera);
        }

        private static float Smooth(float from, float to, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, x));
    }
}
