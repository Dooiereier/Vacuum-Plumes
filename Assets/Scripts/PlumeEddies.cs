namespace VacuumPlumes
{
    using UnityEngine;

    /// <summary>
    /// The turbulence in exhaust blown back by the wind (Design-colliding-plumes.md): noise that stands
    /// still in the air, so its billows drift off with the gas. Two layers slide past each other,
    /// fast in fresh gas and ever slower as it is left behind (PlumeRing.Churn), so they change shape on the way. Only with Low Resolution on.
    /// </summary>
    public class PlumeEddies
    {
        private static readonly int SizeId = Shader.PropertyToID("_EddySize");
        private static readonly int StepId = Shader.PropertyToID("_EddyStep");
        private const float CloudStep = 0.25f;
        private const float TrailStep = 0.5f;
        private static readonly int FoldsId = Shader.PropertyToID("_EddyFolds");
        private const float TrailFolds = 0.15f;
        private static readonly int FirstId = Shader.PropertyToID("_EddyFirst");
        private static readonly int SecondId = Shader.PropertyToID("_EddySecond");
        private static readonly int TurnId = Shader.PropertyToID("_EddyTurn");

        /// <summary>The wind's way through the noise: along none of its sides or diagonals, so its repeats never lie behind each other.</summary>
        private static readonly Vector3 Across = new Vector3(1f, 0.618f, 0.273f);

        /// <summary>One tile of the noise is this many times as large as the widest the cloud swells: lumps of half its radius.</summary>
        private const float TileShare = 3f;

        /// <summary>
        /// The tile follows a changing width within about TileTime (s), by at most this share a second, so the billows don't visibly
        /// swell; more than TileOff times too large or small (an engine cut, fast warp) it starts afresh.
        /// </summary>
        private const float TileRate = 0.3f;
        private const float TileTime = 1f;
        private const float TileShrink = 0.08f;
        private const float TileOff = 3f;

        /// <summary>The air's thickness (Pa·s, high up). Below the first Reynolds number the flow stays smooth, from the second on it is turbulent.</summary>
        private const float Viscosity = 2e-5f;
        private const float SmoothBelow = 1e3f;
        private const float TurbulentFrom = 1e4f;

        private float _tile;
        private Vector3 _first;
        private Quaternion _turn = Quaternion.identity;

        /// <summary>The player's setting: how much the air tears at a climbing plume (PlumeRing.Mixing). A cloud blown back always billows.</summary>
        public float Setting { get; private set; }

        /// <summary>Whether any gas drawn now is turbulent: the shader version with it takes longer.</summary>
        public bool Drawn;

        /// <summary>...and any of that blown back by the wind: a cloud, whose billows are large enough to draw coarser.</summary>
        public bool Cloud;

        /// <summary>How turbulent gas gets (0..1) that a wind this fast holds to this radius: not where the air is too thin.</summary>
        public static float TurbulentAt(float density, float wind, float limit)
        {
            var reynolds = density * wind * limit / Viscosity;
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Mathf.Log10(SmoothBelow), Mathf.Log10(TurbulentFrom), Mathf.Log10(Mathf.Max(reynolds, 1f))));
        }

        /// <summary>How much the air tears at a trailing plume's edge (0..1): as TurbulentAt, and gone where the air hardly holds together any more (80 to 100 km on Earth).</summary>
        public static float MixingAt(float density, float wind, float limit)
        {
            var thin = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Mathf.Log10(ThinFull), Mathf.Log10(ThinFrom), Mathf.Log10(Mathf.Max(density, 1e-12f))));
            return TurbulentAt(density, wind, limit) * thin;
        }

        private const float ThinFrom = 1.8e-5f;
        private const float ThinFull = 5.6e-7f;

        /// <summary>One frame: blowing whether any gas is blown back now, against whether all of it is, widest how wide that gets, nozzle where the engine is, wind the air's velocity past it.</summary>
        public void Step(float dt, float setting, bool blowing, bool against, float widest, Vector3 nozzle, Vector3 airVelocity, Vector3 wind)
        {
            this.Setting = setting;
            var target = Mathf.Max(TileShare * widest, 1f);
            var off = target / Mathf.Max(this._tile, 1e-3f);
            if (this._tile <= 0f || (blowing && off > TileOff) || (blowing && against && off < 1f / TileOff))
            {
                if (this._tile <= 0f && wind.sqrMagnitude > 1f)
                {
                    this._turn = Quaternion.FromToRotation(wind, Across);
                }

                this._tile = target;
                this._first = nozzle;
            }
            else if (blowing)
            {
                // Around the engine: around _first, which now and then moves by a whole tile (Near), all billows near the engine went
                // some way by the tile's growth, at 200 to 400 m/s, and another way from the next such move on.
                // Smaller only for a burn against the flight, and slowly (coming down into thicker air). When one turns prograde the
                // new gas stays narrower, but the smoke already there doesn't: its billows shrinking looked as if the cloud did.
                var grown = Mathf.Exp(Mathf.Clamp(Mathf.Log(off) / TileTime, against ? -TileShrink : 0f, TileRate) * dt);
                this._tile *= grown;
                this._first = nozzle + ((this._first - nozzle) * grown);
            }

            this._first = this.Near(this._first + (airVelocity * dt), nozzle);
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
        }

        public void Set(MaterialPropertyBlock block)
        {
            block.SetFloat(SizeId, Mathf.Max(this._tile, 1f));
            block.SetFloat(StepId, this.Cloud ? CloudStep : TrailStep);
            block.SetFloat(FoldsId, this.Cloud ? 1f : TrailFolds);
            block.SetVector(FirstId, this._first);
            block.SetVector(SecondId, this._first + (0.37f * this._tile * Vector3.one));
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
