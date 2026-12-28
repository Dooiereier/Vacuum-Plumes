namespace VacuumPlumes
{
    using UnityEngine;

    /// <summary>
    /// The turbulence in exhaust blown back by the wind (Design-colliding-plumes.md): noise that stands
    /// still in the air, so its billows drift off with the gas. Two layers slide past each other
    /// while the engine burns, so they change shape on the way. Only with Low Resolution on.
    /// </summary>
    public class PlumeEddies
    {
        private static readonly int SizeId = Shader.PropertyToID("_EddySize");
        private static readonly int FirstId = Shader.PropertyToID("_EddyFirst");
        private static readonly int SecondId = Shader.PropertyToID("_EddySecond");
        private static readonly int TurnId = Shader.PropertyToID("_EddyTurn");

        /// <summary>The wind's way through the noise: along none of its sides or diagonals, so its repeats never lie behind each other.</summary>
        private static readonly Vector3 Across = new Vector3(1f, 0.618f, 0.273f);

        /// <summary>One tile of the noise is this many times as large as the widest the air lets the gas get.</summary>
        private const float TileShare = 3f;

        /// <summary>
        /// The tile follows a changing width by at most this share a second, so the billows don't visibly
        /// swell; more than TileOff times too large or small (an engine cut, fast warp) it starts afresh.
        /// </summary>
        private const float TileRate = 0.3f;
        private const float TileOff = 2f;

        /// <summary>How fast the layers slide past each other, as a share of the wind, and how long that goes on after shutdown (s).</summary>
        private const float Slide = 0.12f;
        private const float SlideTime = 2f;

        /// <summary>The air's thickness (Pa·s, high up). Below the first Reynolds number the flow stays smooth, from the second on it is turbulent.</summary>
        private const float Viscosity = 2e-5f;
        private const float SmoothBelow = 1e3f;
        private const float TurbulentFrom = 1e4f;

        private float _tile;
        private Vector3 _first;
        private Vector3 _second;
        private float _slide;
        private Quaternion _turn = Quaternion.identity;

        /// <summary>How turbulent the gas is now: the setting, and 0 where the air is too thin for it.</summary>
        public float Strength { get; private set; }

        /// <summary>Whether any gas drawn now is turbulent: the shader version with it takes longer.</summary>
        public bool Drawn;

        /// <summary>One frame: limit is the widest the newest gas can get, nozzle where the engine is, wind the air's velocity past it.</summary>
        public void Step(float dt, float setting, bool burning, float limit, float density, Vector3 nozzle, Vector3 airVelocity, Vector3 wind)
        {
            var target = Mathf.Max(TileShare * limit, 1f);
            var off = target / Mathf.Max(this._tile, 1e-3f);
            if (this._tile <= 0f || (burning && (off > TileOff || off < 1f / TileOff)))
            {
                if (this._tile <= 0f && wind.sqrMagnitude > 1f)
                {
                    this._turn = Quaternion.FromToRotation(wind, Across);
                }

                this._tile = target;
                this._first = nozzle;
                this._second = nozzle;
            }
            else if (burning)
            {
                var most = Mathf.Exp(TileRate * dt);
                this._tile *= Mathf.Clamp(off, 1f / most, most);
            }

            this._slide = burning ? 1f : this._slide * Mathf.Exp(-dt / SlideTime);
            this._first = this.Near(this._first + (airVelocity * dt), nozzle);
            this._second = this.Near(this._second + ((airVelocity - (wind * (Slide * this._slide))) * dt), nozzle);

            var reynolds = density * wind.magnitude * limit / Viscosity;
            if (burning)
            {
                this.Strength = setting * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Mathf.Log10(SmoothBelow), Mathf.Log10(TurbulentFrom), Mathf.Log10(Mathf.Max(reynolds, 1f))));
            }
            else
            {
                this.Strength = Mathf.Min(this.Strength, setting);
            }
        }

        /// <summary>The noise can start afresh for a new burn: none of the older gas is left.</summary>
        public void Reset()
        {
            this._tile = 0f;
        }

        /// <summary>The game's frame moved (floating origin).</summary>
        public void Shift(Vector3 position)
        {
            this._first += position;
            this._second += position;
        }

        public void Set(MaterialPropertyBlock block)
        {
            block.SetFloat(SizeId, Mathf.Max(this._tile, 1f));
            block.SetVector(FirstId, this._first);
            block.SetVector(SecondId, this._second);
            block.SetMatrix(TurnId, Matrix4x4.Rotate(this._turn));
        }

        /// <summary>The same place in the repeating noise, within a tile of the engine: a tile that changes size then stretches the noise around it.</summary>
        private Vector3 Near(Vector3 at, Vector3 nozzle)
        {
            var off = this._turn * (nozzle - at) / this._tile;
            return at + (Quaternion.Inverse(this._turn) * new Vector3(Mathf.Round(off.x), Mathf.Round(off.y), Mathf.Round(off.z)) * this._tile);
        }
    }
}
