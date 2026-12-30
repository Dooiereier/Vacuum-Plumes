namespace VacuumPlumes
{
    using System.Collections.Generic;
    using UnityEngine;

    /// <summary>What every plume needs from the frame: the air, gravity and the settings, read once.</summary>
    public struct PlumeFrame
    {
        public float DeltaTime;
        public float Now;
        public Vector3 Gravity;
        public Vector3 AirVelocity;
        public double Pressure;
        public double Density;
        public float MaxSize;
        public float FadeTime;
        public float Brightness;
        public float BellOpening;
        public float EggWidth;
        public float TrailTime;
        public float SpreadDimming;
        public float Lumpiness;
        public float Turbulence;

        /// <summary>The burning ball of a braking burn, and the ring between two craft (0 none to 1).</summary>
        public float EntryFire;
        public float StageRing;
        public int MaxRings;

        /// <summary>How dense our own engine smoke is (0 none), and the game's own air density (kg/m³), at which its smoke stops.</summary>
        public float LowTrail;

        /// <summary>How strong the lobes are: 0 none, 0.5 as in the pictures they were made from.</summary>
        public float Lobes;
        public float GameDensity;
        public bool Release;

        /// <summary>Towards the sun, and the planet that can shadow the gas (in the game's frame).</summary>
        public bool HasSun;
        public Vector3 ToSun;
        public Vector3 PlanetCentre;
        public float PlanetRadius;

        /// <summary>Colours of low sunlight (0..2), and the planet's air for them: scale height (m), density at the ground (PlumeDusk).</summary>
        public float DuskColours;
        public float AirHeight;
        public float AirGround;
    }

    /// <summary>
    /// The plume of one nozzle, or of several close together (<see cref="NozzleGroup"/>): the rings it released
    /// and the mesh the shader draws them with. Rings are only released while the engine burns, so
    /// after a shutdown the existing rings fly on, widen and fade, and the plume detaches.
    /// </summary>
    public class EnginePlume
    {
        /// <summary>A ring every 0.05 s of game time while the engine burns.</summary>
        private const float ReleaseInterval = 0.05f;

        /// <summary>
        /// The part of the wind's push (air density x speed squared) that holds the plume in, on top of
        /// still air's pressure. Fitted to a Falcon 9 at 66 km, about 170 m wide at most by its own length.
        /// </summary>
        private const float WindShare = 0.33f;

        /// <summary>The dome radius as a multiple of a ring's radius (0: flat rings), set by the manager with the shader's _DomeCurve.</summary>
        public static float DomeCurve;

        /// <summary>The most samples per pixel for each piece of a plume (Quality); set by the manager.</summary>
        public static float TotalSteps = 20f;

        /// <summary>Low resolution: the screen's width and height divided by this (0: drawn at full resolution), and times as many samples.</summary>
        public static int LowResDivide;
        public static float LowResFine = 1f;

        /// <summary>The coarseness of a plume that covers much of the screen: soft there, and paid for per pixel.</summary>
        public static int WideDivide = 4;

        /// <summary>The same for gas the air blows back into a cloud (Quality): softer still, and the most work per pixel.</summary>
        public static int CloudDivide = 4;

        /// <summary>The same once its engines are off: only old, wide gas is left.</summary>
        public static int LeftoverDivide = 8;

        /// <summary>Share of the screen above which a plume counts as covering much of it, and below which no longer.</summary>
        private const float WideFrom = 0.3f;
        private const float WideUntil = 0.2f;

        /// <summary>A blown-back cloud costs the most, and its billows are large: coarser from this part of WideFrom on.</summary>
        private const float CloudShare = 0.15f;

        /// <summary>An eighth of the screen only suits gas at least this wide in view (share of the screen's height), and until it is this narrow: otherwise its billows blur.</summary>
        private const float BroadFrom = 0.2f;
        private const float BroadUntil = 0.15f;

        /// <summary>From this long (s) after its engines stopped, a plume counts as covering much of the screen at this part of WideFrom, and is a little coarse from SmallShare of the screen.</summary>
        private const float LeftoverAge = 5f;
        private const float SmallShare = 0.03f;
        private const float LeftoverShare = 0.33f;

        /// <summary>
        /// The gas only shows by the sunlight it scatters; just behind the nozzle it is hot enough
        /// to glow itself (this share, fading over about a second), so the plume joins the flame.
        /// </summary>
        private const float EngineGlow = 0.5f;
        private const float EngineGlowTime = 1f;

        /// <summary>
        /// In the planet's shadow the flame also lights the smoke around it: half as bright this far (m) from the engine, and falling
        /// with the square of the distance; gone this long (s) after shutdown. Gas the wind holds near the craft stays in sight by it.
        /// </summary>
        private const float FlameReach = 3000f;
        private const float FlameGone = 0.5f;
        private float _flame;

        /// <summary>Gas fainter than this (before sunlight) is dropped from the old end of the plume.</summary>
        private const float FaintLight = 0.003f;

        /// <summary>A plume with no gas brighter than this isn't drawn: well under one step of the screen's 255.</summary>
        private const float DarkLight = 0.0001f;

        /// <summary>Radius up to which spreading gas dims gently whatever Spread Dimming is (m).</summary>
        private const float SpreadPivot = 20000f;

        /// <summary>SpaceByAge: a ring is dropped when its neighbours are closer in release time than this share of its age...</summary>
        private const float SpacingShare = 0.05f;

        /// <summary>...but never rings younger than this (s)...</summary>
        private const float SpacingMinAge = 1f;

        /// <summary>...and only if it lies within this share of its radius of the line between them...</summary>
        private const float SpacingOffset = 0.25f;

        /// <summary>...and its width is within this share of theirs.</summary>
        private const float SpacingWidth = 0.1f;

        /// <summary>Longest motion step for rings under a second old, and for older ones (Advance).</summary>
        private const float SubstepYoung = 0.004f;
        private const float SubstepOld = 0.05f;


        /// <summary>Below this maximum radius the air is too thick for a plume (the game's flame and smoke are what shows there).</summary>
        private const float VisibleFrom = 30f;
        private const float VisibleFull = 300f;

        /// <summary>Without smoke of our own the plume is fully there from here (m); the power makes it brighten evenly to the eye.</summary>
        private const float GradualFull = 500f;
        private const float GradualPower = 3f;

        /// <summary>Smoke hiding at least this much leads into the plume by itself.</summary>
        private const float EnoughSmoke = 0.03f;

        /// <summary>With Low Trail the smoke turns into the plume from here (m): about where a Falcon 9's plume starts to show, 31 km up.</summary>
        private const float SmokeUntil = 50f;

        /// <summary>
        /// The game's smoke thins as the exhaust expands and stops at an expansion ratio of 5, or in air
        /// thinner than 0.01 kg/m³ (SmokeTrailScript.LateUpdate). Ours comes in over these ranges.
        /// </summary>
        private const float SmokeFromExpansion = 2.5f;
        private const float SmokeFullExpansion = 5f;
        private const float SmokeFromDensity = 0.03f;
        private const float SmokeFullDensity = 0.01f;

        /// <summary>The smoke starts behind the flame, over about this long (s).</summary>
        private const float SmokeStart = 0.02f;

        /// <summary>
        /// Lobes by the widest the air lets the plume get (m), from pictures of one climb: none, fully
        /// apart, and grown together into one plume with a lobed edge. How deep the dents are (share
        /// of the radius) and how much of the light is in the lobes, at the last two.
        /// </summary>
        private const float LobesFrom = 10f;
        private const float LobesApart = 25f;
        private const float LobesJoined = 60f;
        private const float BulgeApart = 0.35f;
        private const float BulgeJoined = 0.12f;
        private const float ContrastApart = 0.9f;
        private const float ContrastJoined = 0.25f;

        /// <summary>Over this many of its widest radii behind the engines the lobes have joined into one smooth trail.</summary>
        private const float LobeReach = 6f;

        /// <summary>More lobes than the first number are too fine to tell apart; at the second none are left.</summary>
        private const float ManyLobes = 12f;
        private const float TooManyLobes = 24f;

        /// <summary>How much light counts against smoke while one turns into the other (LIGHT_SHARE in PlumeVolume.shader).</summary>
        private const float LightShare = 0.3f;

        /// <summary>Smoke hiding less than this isn't drawn: under one step of the screen's 255.</summary>
        private const float ThinSmoke = 0.002f;

        /// <summary>The flow (kg/s) that gives light 1, and how far above 1 the light can get (FlowLight).</summary>
        private const float FullFlow = 250f;
        private const float LightAbove = 0.3f;

        private readonly List<PlumeRing> _rings = new List<PlumeRing>();
        private readonly System.Random _random;
        private readonly PlumeRing _nozzle = new PlumeRing();
        private readonly List<PlumeRing> _caps = new List<PlumeRing>();

        /// <summary>How far the fixed rings reach: the plume's outline curves most here, and rings moving through would make it wobble.</summary>
        private const float NearIntervals = 5f;

        /// <summary>Fixed rings just behind the nozzle (as shares of the near zone), so the cone's tip looks the same every frame.</summary>
        private static readonly float[] NearSteps = { 0.01f, 0.03f, 0.08f, 0.15f, 0.25f, 0.4f, 0.6f, 0.8f, 1f };
        /// <summary>Seconds in which Close View goes away after the last engine is gone.</summary>
        private const float EngineGoneTime = 2f;
        private float _engineGone;

        private readonly List<PlumeRing> _near = new List<PlumeRing>();
        private int _nearCount;

        private readonly List<PlumeRing> _chain = new List<PlumeRing>();
        private readonly PlumePieces _pieces = new PlumePieces();
        private readonly Mesh _mesh;
        private readonly PlumeLowRes _lowRes = new PlumeLowRes();
        private readonly List<PlumeCraft> _inside = new List<PlumeCraft>();
        private readonly MeshFilter _filter;
        private readonly NozzlePoints _points;
        private readonly EntryFire _entry;
        private float _releaseClock;
        private bool _reportedFirst;
        private bool _wasBurning;
        private bool _burnOn;
        private int _burn;
        private float _releaseMass = 1f;
        private float _density;
        private Vector3 _airVelocity;
        private float _lowTrail;
        private float _smokeLit = 1f;
        private float _traceUntil = -1f;
        private float _nextTrace;

        public EnginePlume(NozzleGroup group, int layer, Transform parent, int seed)
        {
            this.Group = group;
            this._random = new System.Random(seed);

            var go = new GameObject("VacuumPlumes.Plume");
            go.transform.SetParent(parent, false);

            // Drawn by whichever cameras draw the game's own flame.
            go.layer = layer;
            this._mesh = new Mesh { name = "VacuumPlumes.Pieces" };
            this._mesh.MarkDynamic();
            this._filter = go.AddComponent<MeshFilter>();
            this._filter.sharedMesh = this._mesh;
            this.Renderer = go.AddComponent<MeshRenderer>();
            go.AddComponent<PlumeDrawProbe>();
            this.Renderer.sharedMaterial = PlumeShader.Material;
            this.Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            this.Renderer.receiveShadows = false;
            this.Renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            this.Renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            this.Renderer.enabled = false;
            this._points = new NozzlePoints(parent, layer, PlumeShader.Material);
            this._entry = new EntryFire(parent, layer);
        }

        public NozzleGroup Group { get; }

        /// <summary>The air and settings of its last step.</summary>
        public PlumeFrame Air { get; private set; }

        /// <summary>The part of its gas's light that goes into a ring with another craft's exhaust instead (PlumeMeetings).</summary>
        public float Given;

        /// <summary>How much of a burning ball there is round its engines, for the log.</summary>
        public float Fire => this._entry.Amount;

        /// <summary>Where another craft's exhaust stops its gas (null: nowhere), and from which side it comes.</summary>
        public void StopAt(PlumeWall wall, float side)
        {
            this._lowRes.Wall = wall;
            this._lowRes.WallSide = side;
        }

        public MeshRenderer Renderer { get; }

        /// <summary>How many craft its gas is split at (Craft in Plume), for the log.</summary>
        public int CraftInside => this.Renderer.enabled && LowResDivide > 0 ? this._inside.Count : 0;

        /// <summary>
        /// How bright a plume of this mass flow (kg/s) is: its square root, 1 at FullFlow. Above that
        /// it levels off smoothly towards 1 + LightAbove: the screen turns solid white not far above
        /// 1, and a Saturn V's first stage (12700 kg/s) would get 7.
        /// </summary>
        public static float FlowLight(float flow)
        {
            var light = Mathf.Sqrt(Mathf.Max(flow, 0f) / FullFlow);
            return light <= 1f ? light : 1f + (LightAbove * (1f - Mathf.Exp((1f - light) / LightAbove)));
        }

        /// <summary>None of its nozzles is left on the player's craft (staged, destroyed): no new rings, the old ones fade.</summary>
        public bool Orphaned => this.Group.Nozzles.Count == 0;

        /// <summary>Where its air is taken from: its engines, or without any left its newest gas.</summary>
        public Vector3 Place => this.Orphaned && this._rings.Count > 0 ? this._rings[0].Position : this.Group.Position;

        public int RingCount => this._rings.Count;

        public bool Empty => this._rings.Count == 0 && !this.Burning;

        public float LargestRadius
        {
            get
            {
                var largest = 0f;
                foreach (var ring in this._rings)
                {
                    largest = Mathf.Max(largest, ring.Radius);
                }

                return largest;
            }
        }

        public float NewestMaxRadius => this._rings.Count > 0 ? this._rings[0].MaxRadius : 0f;
        public float NewestLimit => this._rings.Count > 0 ? this._rings[0].Limit : 0f;

        /// <summary>Burning right now: at least one of its nozzles.</summary>
        public bool Burning => this.Group.Burning;

        public void Destroy()
        {
            if (this.Renderer != null)
            {
                Object.Destroy(this.Renderer.gameObject);
            }

            if (this._mesh != null)
            {
                Object.Destroy(this._mesh);
            }

            this._pieces.Destroy();
            this._lowRes.Destroy();
            this._points.Destroy();
            this._entry.Destroy();
        }

        public void Clear()
        {
            this._rings.Clear();
            this._releaseClock = 0f;
            this._entry.Clear();
        }

        /// <summary>The game's frame moved (floating origin): move the rings with it.</summary>
        public void Shift(Vector3 position, Vector3 velocity)
        {
            foreach (var ring in this._rings)
            {
                ring.Position += position;
                ring.Velocity += velocity;
            }

            this._airVelocity += velocity;
            this._pieces.Eddies.Shift(position);
            this.Group.Shift(position, velocity);
        }

        /// <summary>Releases, moves, grows and fades the rings by one frame of game time.</summary>
        public void Step(in PlumeFrame frame)
        {
            var dt = frame.DeltaTime;
            if (dt <= 0f)
            {
                return;
            }

            this.Group.Refresh(dt);
            this.Air = frame;
            this._entry.Step(dt, this.Group, frame);

            // Close View counts from the engines; once they no longer exist it goes away gradually.
            this._flame = Mathf.MoveTowards(this._flame, this.Burning ? 1f : 0f, dt / FlameGone);
            this._engineGone = this.Orphaned ? Mathf.MoveTowards(this._engineGone, 1f, dt / EngineGoneTime) : 0f;
            this._lowTrail = frame.LowTrail;

            // At night a little light is left, as the flame and the sky give.
            this._smokeLit = Mathf.Lerp(0.05f, 1f, Sunlit(this.Group.Position, 0f, frame));
            this._points.Step(dt, this.Burning);

            // Each ignition starts a new burn: its gas is a plume of its own, never joined to the
            // gas still drifting from the last one.
            if (this.Burning && !this._burnOn)
            {
                this._burn++;
            }

            if (this._rings.Count == 0)
            {
                this._pieces.Eddies.Reset();
            }

            this._burnOn = this.Burning;

            // Only while burning: after shutdown the gas detaches and drifts off, fading by age.
            var nozzleVelocity = this.Group.Velocity;
            for (var i = this._rings.Count - 1; i >= 0; i--)
            {
                var ring = this._rings[i];
                ring.Age += dt;

                // Gravity pulls the gas like the craft; the air drags it towards the air's own
                // speed (Brake): thick air, a short egg; vacuum, free flight.
                ring.Velocity += frame.Gravity * dt;
                this._density = (float)frame.Density;
                this._airVelocity = frame.AirVelocity;
                Advance(ring, dt, frame.AirVelocity, (float)frame.Density, nozzleVelocity);
                var relative = ring.Velocity - frame.AirVelocity;

                if (ring.SettledFor < 0f && ring.Radius > 0.9f * Widest(ring, relative.magnitude) && relative.magnitude < 0.05f * ring.ExhaustSpeed)
                {
                    ring.SettledFor = 0f;
                }
                else if (ring.SettledFor >= 0f)
                {
                    ring.SettledFor += dt;
                }

                // The bulb follows the engine only for gas of the burn still going: earlier burns' gas has detached.
                if (!Shine(ring, frame))
                {
                    this._rings.RemoveAt(i);
                }
            }

            // The faint cutoff: the oldest gas, once too faint to see even in sunlight, goes, and its
            // box with it, so no pixel marches it for nothing (preview: under 2/255 change, and no
            // more change between frames than without it).
            while (this._rings.Count > 2 && this._rings[this._rings.Count - 1].Age > 1f && this._rings[this._rings.Count - 1].Unlit < FaintLight)
            {
                this._rings.RemoveAt(this._rings.Count - 1);
            }

            this.MergeOvertaken();
            this.Trace(frame);

            // Released after the others moved: a new ring starts this frame at its exact place.
            if (this.Burning && frame.Release)
            {
                this._releaseClock += dt;
                var released = 0;
                while (this._releaseClock >= ReleaseInterval && released < 8)
                {
                    this._releaseClock -= ReleaseInterval;
                    this.ReleaseRing(frame, this._releaseClock);
                    released++;
                }

                this._releaseClock = Mathf.Min(this._releaseClock, ReleaseInterval);
            }
            else
            {
                this._releaseClock = 0f;
            }

            this.SpaceByAge();
            this.Thin(frame.MaxRings);
            if (this._rings.Count > 0)
            {
                this._pieces.Eddies.Step(dt, frame.Turbulence, this.Burning && (this._rings[0].Toward > BlownFrom || this._rings[0].Mixing > 0f), this._rings[0].Toward > BlownFull, Mathf.Max(this._rings[0].Limit * (this._rings[0].Toward > BlownFrom ? 1f : TrailBillows), this._rings[0].Swollen), this.Group.Position, frame.AirVelocity, frame.AirVelocity - this.Group.Velocity);
            }
        }

        /// <summary>Sets the ring's light: thinner as it spreads, in the planet's shadow dark; false once it has faded out (past Trail Time lower down, end of Fade Time, or after settling).</summary>
        private bool Shine(PlumeRing ring, in PlumeFrame frame)
        {
            // Lower down, where the air keeps the plume small, the gas fades by age: from half of
            // Trail Time, gone at Trail Time (in seconds, so the trail's length doesn't depend on
            // how wide the air lets it grow). Blends out as the plume can grow larger: in
            // near-vacuum only Fade Time ends it.
            var trailTime = Mathf.Max(frame.TrailTime, 0.5f);
            var trailFade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.5f * trailTime, trailTime, ring.Age));
            var bulb = Mathf.Lerp(trailFade, 1f, Growth(ring.MaxRadius));

            // The same gas over a wider bell is fainter per area. Up to SpreadPivot gently (keeps the
            // young bell visible); beyond it Spread Dimming: 0.5 the same gentle curve, 2 as in
            // reality (brightness falls with the square of the size, so old wide gas fades from view).
            var size = Mathf.Sqrt(1000f / Mathf.Max(Mathf.Min(ring.Radius, SpreadPivot), 1000f))
                * Mathf.Pow(SpreadPivot / Mathf.Max(ring.Radius, SpreadPivot), frame.SpreadDimming);
            var ageFade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.6f * frame.FadeTime, frame.FadeTime, ring.Age));
            // Gas the air has stopped: low down it fades within Trail Time; in near-vacuum, where the
            // plume grows to kilometres, it hangs there up to Fade Time.
            var settledTime = Mathf.Lerp(trailTime, Mathf.Max(frame.FadeTime, trailTime), Growth(ring.MaxRadius));
            var settledFade = ring.SettledFor < 0f ? 1f : 1f - Mathf.Clamp01(ring.SettledFor / settledTime);
            var sun = Sunlit(ring.Position, ring.Radius, frame);
            if (PlumeDusk.Works(frame))
            {
                sun = Mathf.Lerp(sun, PlumeDusk.Light(ring.Position, frame), Mathf.Min(frame.DuskColours, 1f));
            }

            var flame = EngineGlow * Mathf.Max(Mathf.Exp(-ring.Age / EngineGlowTime), this._flame / (1f + ((ring.Position - this.Group.Position).sqrMagnitude / (FlameReach * FlameReach))));
            var lit = Mathf.Max(sun, flame);
            ring.SunShare = Mathf.Clamp01(sun / Mathf.Max(sun + (flame * flame), 1e-4f));
            // Brightness before sunlight, for the faint cutoff (gas in the planet's shadow stays).
            var fade = ageFade * settledFade * bulb;
            var unlit = ring.BaseLight * frame.Brightness * size * fade;
            ring.Light = unlit * lit;
            ring.Smoke = ring.BaseSmoke * fade * SmokeAt(ring.Age);
            ring.Unlit = Mathf.Max(unlit, ring.BaseSmoke * fade);
            SetLobes(ring, ring.Travelled, ring);
            return ageFade > 0f && settledFade > 0f && bulb > 0f;
        }

        /// <summary>No smoke in the flame itself: it comes in just behind it.</summary>
        private static float SmokeAt(float age) => 1f - Mathf.Exp(-age / SmokeStart);

        /// <summary>
        /// How much gas released now hides of what is behind it: in the smoke's own density, from where
        /// the game's smoke thins out to where the gas can spread enough to be a white plume.
        /// </summary>
        private float ReleaseSmoke(in PlumeFrame frame, float maxRadius)
        {
            var takeOver = Mathf.Max(
                Smooth(SmokeFromExpansion, SmokeFullExpansion, this.Group.Expansion),
                Smooth(SmokeFromDensity, SmokeFullDensity, frame.GameDensity));
            return frame.LowTrail * this.Group.Smoke.a * takeOver * (1f - Smooth(SmokeUntil, VisibleFull, maxRadius));
        }

        /// <summary>
        /// How far the white plume has come in with height (0 to 1). Behind smoke of our own it takes
        /// over from that. An engine without smoke has nothing leading up to the plume: there it
        /// starts lower and comes in evenly with height (the radius doubles every 10 km or so).
        /// </summary>
        private float ComeIn(in PlumeFrame frame, float maxRadius)
        {
            var afterSmoke = Smooth(SmokeUntil, VisibleFull, maxRadius);
            var smoky = Mathf.Clamp01(frame.LowTrail * this.Group.Smoke.a / EnoughSmoke);
            if (smoky >= 1f)
            {
                return afterSmoke;
            }

            var height = Mathf.InverseLerp(Mathf.Log(VisibleFrom), Mathf.Log(GradualFull), Mathf.Log(Mathf.Max(maxRadius, 1f)));
            return Mathf.Lerp(Mathf.Pow(height, GradualPower), afterSmoke, smoky);
        }

        private static float Smooth(float from, float to, float x) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, x));

        /// <summary>
        /// The smoke's colour as lit now (linear), and in w the most it can hide: twice what it hides
        /// from the side, so looking along the trail doesn't turn the screen solid.
        /// </summary>
        private Vector4 SmokeColour()
        {
            var colour = this.Group.Smoke.linear * this._smokeLit;
            return new Vector4(colour.r, colour.g, colour.b, Mathf.Clamp(2f * this._lowTrail * this.Group.Smoke.a, 0.01f, 1f));
        }

        /// <summary>How strong the lobes of gas released now are.</summary>
        private void ReleaseLobes(PlumeRing ring, float maxRadius, float strength)
        {
            var size = ring.LobeCount < 2 ? 0f : this.Group.LobeSize * (1f - Smooth(ManyLobes, TooManyLobes, ring.LobeCount));
            var grown = Smooth(LobesFrom, LobesApart, maxRadius);
            var joined = Smooth(LobesApart, LobesJoined, maxRadius);
            size *= 2f * Mathf.Clamp01(strength);
            ring.BaseBulge = size * grown * Mathf.Lerp(BulgeApart, BulgeJoined, joined);
            ring.BaseContrast = Mathf.Min(size * grown * Mathf.Lerp(ContrastApart, ContrastJoined, joined), 1f);
        }

        /// <summary>The lobes of `from` for a ring this far (m) behind the engines.</summary>
        private static void SetLobes(PlumeRing ring, float travelled, PlumeRing from)
        {
            var left = 1f - Smooth(0f, LobeReach * Mathf.Max(from.Limit, 1f), travelled);
            ring.LobeCount = from.LobeCount;
            ring.LobePhase = from.LobePhase;
            ring.Bulge = left * from.BaseBulge;
            ring.Contrast = left * from.BaseContrast;
        }

        /// <summary>
        /// The air slows wide old rings more than narrow new ones, so newer gas catches up with
        /// older gas and piles up there (the bell's bright front). A ring that has reached the one
        /// ahead of it merges into it: masses and light add up, speed, place and size are averaged
        /// by mass. Keeps the chain of rings in order, so it never doubles back.
        /// </summary>
        private void MergeOvertaken()
        {
            // Overtaken: the newer ring has come as far from the nozzle along its path as the older
            // one. Path length, not distance: retrograde, the gas turns back around the craft, and
            // a newer ring still on its way out is not past an older one already on its way back.
            for (var i = this._rings.Count - 1; i >= 1; i--)
            {
                var older = this._rings[i];
                var newer = this._rings[i - 1];
                if (newer.Travelled < older.Travelled)
                {
                    continue;
                }

                var total = Mathf.Max(older.Mass + newer.Mass, 1e-4f);
                var wo = older.Mass / total;
                var wn = newer.Mass / total;
                older.Position = (older.Position * wo) + (newer.Position * wn);
                older.Velocity = (older.Velocity * wo) + (newer.Velocity * wn);
                older.Radius = (older.Radius * wo) + (newer.Radius * wn);
                older.RadialSpeed = (older.RadialSpeed * wo) + (newer.RadialSpeed * wn);
                older.Thrust = (older.Thrust * wo) + (newer.Thrust * wn);
                older.Softness = (older.Softness * wo) + (newer.Softness * wn);
                older.Fading = (older.Fading * wo) + (newer.Fading * wn);
                older.Facing = (older.Facing * wo) + (newer.Facing * wn);
                older.Length += newer.Length;
                older.Beam = (older.Beam * wo) + (newer.Beam * wn);
                older.BaseSmoke = Mathf.Max(older.BaseSmoke, newer.BaseSmoke);
                older.Smoke = Mathf.Max(older.Smoke, newer.Smoke);
                older.MaxRadius = Mathf.Max(older.MaxRadius, newer.MaxRadius);
                older.Limit = Mathf.Max(older.Limit, newer.Limit);
                older.Swollen = Mathf.Max(older.Swollen, newer.Swollen);
                older.Travelled = Mathf.Max(older.Travelled, newer.Travelled);
                // Brighter where gas piles up, but spread through a thick front in reality: at most
                // three times a single fresh ring (each ring remembers its light at release, so
                // repeated merges don't compound).
                var single = Mathf.Max(older.SingleLight, newer.SingleLight);
                var gain = Mathf.Min(older.BaseLight + newer.BaseLight, 3f * single) / Mathf.Max(older.BaseLight, 1e-6f);
                older.BaseLight *= gain;
                older.Light *= gain;
                older.SingleLight = single;
                older.Mass = total;
                this._rings.RemoveAt(i - 1);
            }
        }

        /// <summary>For the first 2 s after each ignition, what the plume holds every 0.25 s (debug log).</summary>
        private void Trace(in PlumeFrame frame)
        {
            var burning = this.Burning;
            if (burning && !this._wasBurning)
            {
                this._traceUntil = frame.Now + 2f;
                this._nextTrace = frame.Now;
                PlumeLog.Debug($"{this.Group.Name}: ignition, {this._rings.Count} ring(s) still flying from before (widest {this.LargestRadius:0} m).");
            }

            this._wasBurning = burning;
            if (frame.Now > this._traceUntil || frame.Now < this._nextTrace || !PlumeLog.DebugEnabled)
            {
                return;
            }

            this._nextTrace = frame.Now + 0.25f;
            var nozzle = this.Group.Position;
            var nozzleVelocity = this.Group.Velocity;
            var farthest = 0f;
            var fastest = 0f;
            foreach (var ring in this._rings)
            {
                farthest = Mathf.Max(farthest, (ring.Position - nozzle).magnitude);
                fastest = Mathf.Max(fastest, (ring.Velocity - nozzleVelocity).magnitude);
            }

            PlumeLog.Debug($"{this.Group.Name}: {this._traceUntil - frame.Now:0.00} s left of the ignition trace: {this._rings.Count} ring(s), widest {this.LargestRadius:0} m, farthest {farthest:0} m from the nozzle, fastest {fastest:0} m/s relative to it.");
        }

        /// <summary>While an engine shuts down, its last gas keeps the speed and the push of the gas before it for about this long (s).</summary>
        private const float SpeedHeld = 2f;
        private const float PushHeld = 0.5f;

        /// <summary>Gas of an engine still starting up, up to this old (s), is pushed on by the stronger gas behind it.</summary>
        private const float StartTime = 1f;
        private float _heldSpeed;
        private float _heldPush;
        private int _heldBurn = -1;

        private void ReleaseRing(in PlumeFrame frame, float late)
        {
            var flow = this.Group.Flow;
            var speed = Mathf.Clamp(this.Group.Thrust / Mathf.Max(flow, 1e-4f), 300f, 6000f);

            // An engine shutting down gives weak, slow gas for a moment: on its own that would stay a
            // thin spike sticking out of the plume's end. An engine starting up: a thin point ahead of it.
            var going = this._heldBurn == this._burn;
            speed = going ? Mathf.Max(speed, this._heldSpeed * Mathf.Exp(-ReleaseInterval / SpeedHeld)) : speed;
            var thrust = going ? Mathf.Max(this.Group.Thrust, this._heldPush * Mathf.Exp(-ReleaseInterval / PushHeld)) : this.Group.Thrust;
            this._heldSpeed = speed;
            this._heldPush = thrust;
            this._heldBurn = this._burn;
            foreach (var older in this._rings)
            {
                if (older.Burn != this._burn || older.Age > StartTime)
                {
                    break;
                }

                if (thrust > older.Thrust)
                {
                    var wider = Mathf.Sqrt(thrust / Mathf.Max(older.Thrust, 1f));
                    older.Limit = Mathf.Min(older.Limit * wider, frame.MaxSize);
                    older.Swollen = Mathf.Min(older.Swollen * wider, frame.MaxSize);
                    older.MaxRadius = Mathf.Min(older.MaxRadius * wider, frame.MaxSize);
                    older.Thrust = thrust;
                }
            }

            var back = this.Group.Back;
            var nozzleVelocity = this.Group.Velocity;

            // Each ring a little different: pulses that run out through the plume.
            // Only a tiny sideways push: more makes the rings drift apart over a long flight and the plume zig-zag.
            var sideways = Vector3.Cross(back, Random3(this._random)).normalized * (0.002f * speed * (float)this._random.NextDouble());

            var maxRadius = PlumeAir.MaxRadius(thrust, frame.Pressure, frame.MaxSize);
            var nozzle = this.Group.Radius;
            var wind = nozzleVelocity - frame.AirVelocity;
            var limit = PlumeAir.MaxRadius(thrust, frame.Pressure + (WindShare * frame.Density * wind.sqrMagnitude), frame.MaxSize);
            var ring = new PlumeRing
            {
                // All rings at the same speed: with rings tens of metres apart, any difference
                // lets them overtake each other and the chain zig-zags. The pulses are in the light.
                Velocity = nozzleVelocity + (back * speed) + sideways,
                Radius = nozzle,
                // Wide at the nozzle while the air keeps the plume small (Egg Width: a rounded egg),
                // blending to Bell Opening once it can grow past ~20 km (as the roughness does).
                Thrust = thrust,
                RadialSpeed = speed * Mathf.Lerp(frame.EggWidth, frame.BellOpening, Growth(maxRadius)),
                MaxRadius = Mathf.Max(maxRadius, nozzle * 1.5f),
                Limit = Mathf.Max(limit, nozzle * 1.5f),
                ExhaustSpeed = speed,
                BaseLight = FlowLight(flow) * this.ComeIn(frame, maxRadius) * (1f - this.Given),
                BaseSmoke = this.ReleaseSmoke(frame, maxRadius),
                LobeCount = this.Group.LobeCount,
                LobePhase = this.Group.LobePhase,
                ReleaseTime = frame.Now - late,
                Roughness = frame.Lumpiness * Roughness(maxRadius),
                Softness = Softness(maxRadius),
                Fading = Fading(maxRadius),
                Beam = this.Group.Beam,
                Fire = this._entry.Amount,
                Wake = this._entry.Wake,
                Age = late,
            };
            this.ReleaseLobes(ring, maxRadius, frame.Lobes);
            ring.Mass = flow * ReleaseInterval;
            ring.Length = Mathf.Max(speed, wind.magnitude) * ReleaseInterval;
            ring.Toward = Vector3.Dot(back, wind.normalized);
            ring.Facing = Mathf.Clamp01(ring.Toward);
            ring.Downwind = -wind.normalized;
            Swelling(ring, flow, wind.magnitude, (ring.Velocity - frame.AirVelocity).magnitude, frame.Pressure);
            ring.Turbulent = PlumeEddies.TurbulentAt((float)frame.Density, wind.magnitude, ring.Limit);
            ring.Mixing = PlumeEddies.MixingAt((float)frame.Density, wind.magnitude, ring.Limit);
            this._releaseMass = ring.Mass;
            ring.Side = this.Group.Side;
            ring.SettledFor = -1f;
            ring.SingleLight = ring.BaseLight;
            ring.Burn = this._burn;

            // Released `late` seconds ago where the nozzle was then, and moved and widened since
            // (so where a ring is doesn't depend on how the release falls between frames).
            ring.Position = this.Group.Position - (nozzleVelocity * late);
            if (late > 0f)
            {
                Advance(ring, late, frame.AirVelocity, (float)frame.Density, nozzleVelocity);
            }
            // Lit from the start: a ring without light would darken the nozzle for a frame (flicker).
            Shine(ring, frame);
            this._rings.Insert(0, ring);

            if (!this._reportedFirst)
            {
                this._reportedFirst = true;
                PlumeLog.Debug($"{this.Group.Name}: first ring. Thrust {thrust / 1000f:0} kN, mass flow {flow:0.#} kg/s, exhaust speed {speed:0} m/s, air density {frame.Density:0.###E+0} kg/m3, pressure {frame.Pressure:0.###E+0} Pa, maximum radius {ring.Limit:0} m ({ring.MaxRadius:0} m in still air), light {ring.BaseLight:0.##}.");
            }
        }

        /// <summary>
        /// Over the limit: one ring at a time leaves the older half, where its neighbours are
        /// closest in release time, so old parts of the plume get coarser gradually.
        /// </summary>
        /// <summary>
        /// Old gas changes slowly, so it needs fewer rings: a ring is dropped once its neighbours
        /// are closer in release time than SpacingShare of its age, as long as they still describe
        /// it (it lies near the line between them, at about their mean width), so the shader's
        /// blend between them draws what it drew. Young rings stay 20 per second; a straight old
        /// trail thins to a ring per few seconds (a 60 s trail: about 140 rings instead of 1200);
        /// a curved one keeps its shape. Alternate rings only, so a stretch thins evenly.
        /// </summary>
        private void SpaceByAge()
        {
            var i = 1;
            while (i < this._rings.Count - 1)
            {
                var newer = this._rings[i - 1];
                var ring = this._rings[i];
                var older = this._rings[i + 1];
                var span = newer.ReleaseTime - older.ReleaseTime;
                if (newer.Burn == ring.Burn && older.Burn == ring.Burn && ring.Age > SpacingMinAge && span < SpacingShare * ring.Age)
                {
                    var f = (newer.ReleaseTime - ring.ReleaseTime) / Mathf.Max(span, 1e-6f);
                    var middle = Vector3.LerpUnclamped(newer.Position, older.Position, f);
                    var middleRadius = Mathf.LerpUnclamped(newer.Radius, older.Radius, f);
                    if ((ring.Position - middle).magnitude < SpacingOffset * ring.Radius && Mathf.Abs(ring.Radius - middleRadius) < SpacingWidth * ring.Radius)
                    {
                        this._rings.RemoveAt(i);
                    }
                }

                i += i + 1 < this._rings.Count ? 2 : 1;
            }
        }

        private void Thin(int maxRings)
        {
            while (this._rings.Count > maxRings && this._rings.Count > 3)
            {
                var best = -1;
                var bestGap = float.MaxValue;
                for (var i = this._rings.Count / 2; i < this._rings.Count - 1; i++)
                {
                    var gap = this._rings[i - 1].ReleaseTime - this._rings[i + 1].ReleaseTime;
                    if (gap < bestGap)
                    {
                        bestGap = gap;
                        best = i;
                    }
                }

                this._rings.RemoveAt(best < 1 ? this._rings.Count - 2 : best);
            }
        }

        /// <summary>
        /// How much sunlight reaches the ring: 0 in the planet's shadow, 1 in sunlight, with a soft
        /// edge about as wide as the ring (it stands for gas spread over that width).
        /// </summary>
        public static float Sunlit(Vector3 position, float radius, in PlumeFrame frame)
        {
            if (!frame.HasSun || frame.PlanetRadius <= 0f)
            {
                return 1f;
            }

            var toCentre = frame.PlanetCentre - position;
            var along = Vector3.Dot(toCentre, frame.ToSun);
            if (along <= 0f)
            {
                // The planet is behind the ring, seen from the sun.
                return 1f;
            }

            var miss = (toCentre - (frame.ToSun * along)).magnitude;
            var edge = Mathf.Max(radius, 0.01f * frame.PlanetRadius);
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(frame.PlanetRadius - edge, frame.PlanetRadius + edge, miss));
        }

        /// <summary>Lumpy while the air only lets the plume reach a few hundred metres, smooth once it can grow past ~20 km.</summary>
        private static float Roughness(float maxRadius)
        {
            return 1f - Growth(maxRadius);
        }

        /// <summary>
        /// Soft Edge: 0 while the air only lets the plume reach 2 km (pictures at 70 to 80 km: a clear,
        /// bright edge), 1 once it can reach 10 km (100 to 130 km: a soft one). Design-soft-edge.md.
        /// </summary>
        private static float Softness(float maxRadius)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3.3f, 4f, Mathf.Log10(Mathf.Max(maxRadius, 1f))));
        }

        /// <summary>0 while the air can still hold the gas together in a shell (up to 5 km wide), 1 where it hardly does (from 30 km). Design-real-air.md.</summary>
        private static float Fading(float maxRadius)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3.7f, 4.48f, Mathf.Log10(Mathf.Max(maxRadius, 1f))));
        }

        /// <summary>0 while the air only lets the plume reach a few hundred metres, 1 once it can grow past ~20 km.</summary>
        private static float Growth(float maxRadius)
        {
            var size = Mathf.Log10(Mathf.Max(maxRadius, 1f));
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2.5f, 4.3f, size));
        }

        private static Vector3 Random3(System.Random random)
        {
            return new Vector3((float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f);
        }

        /// <summary>
        /// Rebuilds the mesh: one box per pair of neighbouring rings (plus the nozzle while burning),
        /// each carrying both rings and the planes halfway to its neighbours for the shader.
        /// crafts: every craft around, of which those in this plume are drawn half in its gas; own: the
        /// craft whose engines make it; clouds: the blown-back clouds around (FindClouds), which take up a trailing plume inside them.
        /// </summary>
        public void BuildMesh(bool visible, float now, List<PlumeCraft> crafts = null, object own = null, List<PlumeCloud> clouds = null)
        {
            this._chain.Clear();
            this.Group.Refresh(0f);
            if (this.Burning)
            {
                this._nozzle.Position = this.Group.Position;
                this._nozzle.Radius = this.Group.Radius;
                this._nozzle.Light = this._rings.Count > 0 ? this._rings[0].Light : 0f;
                this._nozzle.Smoke = 0f;
                this._nozzle.Age = 0f;
                this._nozzle.ReleaseTime = now;
                this._nozzle.Roughness = this._rings.Count > 0 ? this._rings[0].Roughness : 0f;
                this._nozzle.Softness = this._rings.Count > 0 ? this._rings[0].Softness : 0f;
                this._nozzle.Beam = this.Group.Beam;
                this._nozzle.Fire = this._entry.Amount;
                this._nozzle.Wake = this._entry.Wake;
                this._nozzle.Fading = this._rings.Count > 0 ? this._rings[0].Fading : 0f;
                this._nozzle.SunShare = this._rings.Count > 0 ? this._rings[0].SunShare : 1f;
                this._nozzle.Facing = this._rings.Count > 0 ? this._rings[0].Facing : 0f;
                if (this._rings.Count > 0)
                {
                    this._nozzle.BlownAs(this._rings[0]);
                }
                else
                {
                    this._nozzle.Toward = -1f;
                }

                this.EaseWidest(now);
                this._nozzle.Travelled = 0f;
                this._nozzle.Side = this.Group.Side;
                this._nozzle.Burn = this._burn;
                if (this._rings.Count > 0)
                {
                    SetLobes(this._nozzle, 0f, this._rings[0]);
                }
                this._chain.Add(this._nozzle);
            }

            // Near the nozzle the real rings are few and their places change with each release, so
            // the cone's tip would pulse 20 times a second. Instead, the path of a ring released
            // right now, worked out with Step's own drag and growth, stands in for them up to NearIntervals
            // release intervals old (right after ignition: as old as the first gas). It meets the
            // real rings without a kink (JoinNearPath), whether the gas flies straight back or (retrograde) is stopped by the air and swept back around the craft.
            var nearAge = 0f;
            if (this.Burning && this._rings.Count > 0)
            {
                var oldest = 0f;
                foreach (var ring in this._rings)
                {
                    if (ring.Burn == this._burn)
                    {
                        oldest = ring.Age;
                    }
                }

                this._burnAge = oldest;
                nearAge = Mathf.Clamp(oldest, 1.5f * ReleaseInterval, NearIntervals * ReleaseInterval);
                this.NearPath(this._rings[0], nearAge, now);
                this.JoinNearPath(nearAge);
            }

            // Bends are fine: PlumePieces splits the chain there, and between burns.
            var groupStart = 0;
            var caps = 0;
            foreach (var ring in this._rings)
            {
                var kept = this._chain.Count;

                // Rings inside the near zone are stood in for by the fixed rings. A ring just
                // released sits on the nozzle: its direction from there is noise.
                if (nearAge > 0f && ring.Age < nearAge * 1.05f)
                {
                    continue;
                }

                if (kept >= 1 && ring.Burn != this._chain[kept - 1].Burn)
                {
                    // Another burn: close this one's plume, start a new one.
                    caps = this.AddCaps(groupStart, caps);
                    groupStart = this._chain.Count;
                }
                else if (kept >= 1 && (ring.Position - this._chain[kept - 1].Position).sqrMagnitude < 1f)
                {
                    continue;
                }

                this._chain.Add(ring);
            }

            this.AddCaps(groupStart, caps);

            // Smoothed radius and light, so neighbouring rings that differ a little don't give steps.
            var brightest = 0f;
            var smokiest = 0f;
            for (var i = 0; i < this._chain.Count; i++)
            {
                var ring = this._chain[i];
                brightest = Mathf.Max(brightest, ring.Light);
                smokiest = Mathf.Max(smokiest, ring.Smoke);
                if (i == 0 || i == this._chain.Count - 1 || this._chain[i - 1].Burn != ring.Burn || this._chain[i + 1].Burn != ring.Burn)
                {
                    ring.DrawRadius = ring.Radius;
                    ring.DrawLight = ring.Light;
                    ring.DrawSmoke = ring.Smoke;
                    continue;
                }

                var previous = this._chain[i - 1];
                var next = this._chain[i + 1];

                // Halfway to what its neighbours give at its place between them. Not their plain
                // average: next to the nozzle the rings are unevenly spaced, and the spacing changes
                // with every release, so that made the cone bulge there and wobble 20 times a second.
                var before = (ring.Position - previous.Position).magnitude;
                var after = (next.Position - ring.Position).magnitude;
                var f = before / Mathf.Max(before + after, 1e-3f);
                ring.DrawRadius = 0.5f * (ring.Radius + Mathf.Lerp(previous.Radius, next.Radius, f));
                ring.DrawLight = 0.5f * (ring.Light + Mathf.Lerp(previous.Light, next.Light, f));
                ring.DrawSmoke = 0.5f * (ring.Smoke + Mathf.Lerp(previous.Smoke, next.Smoke, f));
            }

            this.Dissolve(clouds);
            this.BlownBack();
            this.Jellyfish();
            this._entry.Build(this.Group, visible);
            this._lowRes.Reddish = this.Burning ? this._entry.Amount : (this._rings.Count > 0 ? this._rings[0].Fire : 0f);

            // Low in the atmosphere (VisibleFrom) or wholly in the planet's shadow the gas gives no
            // light: drawing it would cost as much as a bright plume. Its rings go on as always.
            var smokeColour = this.SmokeColour();
            var at = this.Group.Position;
            var engine = new Vector4(at.x, at.y, at.z, this.Group.Radius);
            if (!visible || (brightest < DarkLight && smokiest < ThinSmoke) || this._chain.Count < 2 || !this._pieces.Build(this._chain, this._mesh, this.Renderer, DomeCurve, TotalSteps, smokeColour, engine, this._engineGone))
            {
                this._mesh.Clear();
                this.Renderer.enabled = false;
                this._points.Build(this.Group, 0f, false);
                return;
            }

            if (LowResDivide > 0)
            {
                PlumeCraft.Pick(this._chain, crafts, own, this._inside);
                this._lowRes.BuildHull(this._pieces, this._chain[0].Position, this._chain[this._chain.Count - 1].Position, this.Renderer, this._inside, smokeColour, engine, this._engineGone);
                this._filter.sharedMesh = this._lowRes.Hull;
            }
            else
            {
                this._filter.sharedMesh = this._mesh;
                this.Renderer.sharedMaterial = PlumeShader.Material;
            }

            this.Renderer.enabled = true;

            // The points at the nozzles come in as the smoke goes out, like the plume's shell and core.
            var light = this._nozzle.Light;
            var smoke = this._rings.Count > 0 ? this._rings[0].BaseSmoke : 0f;
            this._points.Build(this.Group, smoke > 0f ? light * (LightShare * light / ((LightShare * light) + smoke)) : light, true);
        }

        /// <summary>Low resolution: right before a camera draws, the plume into its small texture.</summary>
        public void FillLowRes(Camera camera, PlumeCamera part = PlumeCamera.Whole)
        {
            this._entry.Fill(camera);

            // The mesh last built decides, not the setting: it can change between building and drawing.
            if (this.Renderer.enabled && this._filter.sharedMesh == this._lowRes.Hull)
            {
                this._lowRes.Fill(camera, this._mesh, this._pieces, this.Renderer.sharedMaterial, this.Renderer, this.Divide(camera, part), Mathf.Max(LowResFine, this._divide > LowResDivide ? 2f : 1f), part);
            }
        }

        /// <summary>
        /// Jellyfish shape (Design-jellyfish.md), by pictures from 70 to 80 km: how strong (0 to 1, the setting), and as shares of
        /// the widest radius how far ahead of the nozzle the gas reaches and how wide it is beside it.
        /// </summary>
        public static float JellyShape;
        private const float JellyAhead = 0.12f;
        private const float JellyBeside = 0.28f;
        private const int AheadRings = 14;

        /// <summary>The rounded end of gas that has come loose, in its own radii.</summary>
        private const float LooseNose = 0.6f;

        /// <summary>The gas thins out towards both ends of a burn, over this many of the plume's radii there.</summary>
        private const float EndFade = 1.6f;

        /// <summary>After an ignition the shape swells up over this long (s).</summary>
        private const float JellySwell = 0.4f;
        private float _burnAge;

        /// <summary>When the thrust changes, the jellyfish shape beside the engine follows over about this long (s).</summary>
        private const float JellyEase = 0.25f;
        private float _widest;
        private float _limit;
        private float _widestAt;
        private int _widestBurn = -1;

        /// <summary>
        /// The widest the newest gas may get, following jumps (engines cut off) smoothly: the shape
        /// beside and ahead of the engine hangs on it, and would jump in one frame.
        /// </summary>
        private void EaseWidest(float now)
        {
            var target = this.NewestMaxRadius;
            var limit = this.NewestLimit;
            var passed = now - this._widestAt;
            if (this._widest <= 0f || target <= 0f || this._widestBurn != this._burn || passed < 0f || passed > 1f)
            {
                this._widest = target;
                this._limit = limit;
            }
            else
            {
                var part = 1f - Mathf.Exp(-passed / JellyEase);
                this._widest *= Mathf.Pow(target / this._widest, part);
                this._limit *= Mathf.Pow(limit / this._limit, part);
            }

            this._widestAt = now;
            this._widestBurn = this._burn;
            this._nozzle.MaxRadius = this._widest;
            this._nozzle.Limit = this._limit;
        }
        private readonly List<PlumeRing> _ahead = new List<PlumeRing>();
        private readonly List<PlumeRing> _shaped = new List<PlumeRing>();

        /// <summary>Adds this plume's clouds blown back by the wind, one per burn, for the others (Dissolve). Once per frame, before any plume is built.</summary>
        public void FindClouds(List<PlumeCloud> clouds)
        {
            var used = 0;
            var burn = 0;
            for (var i = 0; i < this._rings.Count; i++)
            {
                var ring = this._rings[i];
                var share = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(BlownFrom, BlownFull, ring.Toward));
                if (share > 0f && Drifting(ring, (ring.Velocity - this._airVelocity).magnitude) > 0f)
                {
                    if (used == 0 || ring.Burn != burn)
                    {
                        burn = ring.Burn;
                        if (used == this._blown.Count)
                        {
                            this._blown.Add(new PlumeCloud());
                        }

                        this._blown[used].Clear();
                        clouds.Add(this._blown[used]);
                        used++;
                    }

                    this._blown[used - 1].Add(ring.Downwind, ring.Position, ring.Radius, share * ring.Light);
                }
            }
        }

        private readonly List<PlumeCloud> _blown = new List<PlumeCloud>();

        /// <summary>How far from its engine (in widths the wind allows it) a plume can be taken up: beside the engine it always shows.</summary>
        private const float DissolveFrom = 0.3f;
        private const float DissolveFull = 1.2f;

        /// <summary>A trailing plume that runs into another craft's blown-back cloud is torn apart there: its gas is part of that cloud from then on.</summary>
        private void Dissolve(List<PlumeCloud> clouds)
        {
            if (clouds == null)
            {
                return;
            }

            foreach (var cloud in clouds)
            {
                if (this._blown.Contains(cloud))
                {
                    continue;
                }

                foreach (var ring in this._chain)
                {
                    var trailing = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(BlownFrom, BlownFull, ring.Toward));
                    var away = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(DissolveFrom, DissolveFull, ring.Travelled / Mathf.Max(ring.Limit, 1f)));
                    if (trailing * away > 0f)
                    {
                        var left = 1f - (trailing * away * cloud.Holds(ring.Position, ring.DrawLight));
                        ring.DrawLight *= left;
                        ring.DrawSmoke *= left;
                    }
                }
            }
        }

        /// <summary>The rounded front of a cloud blown back by the wind reaches this many of its radii ahead of where the jet turns.</summary>
        private const float CloudNose = 0.6f;

        /// <summary>The turbulence starts at this share at the cloud's front, where the wind keeps it smooth, and is full this many of its radii on.</summary>
        private const float EddyFront = 0.2f;
        private const float EddyGrow = 1.1f;
        private const int CloudNoseRings = 10;

        /// <summary>The front's light comes in from its tip to this share of its width.</summary>
        private const float CloudTip = 0.4f;

        /// <summary>Behind a burning ball: how wide the gas is as it lights, and over how many of its radii behind the engines its light comes in.</summary>
        private const float WakeAtFirst = 0.35f;
        private const float WakeFrom = 1.2f;

        /// <summary>Slices at the cloud's front, in its radii down the wind, and over how many radii each way its middle line and width are averaged.</summary>
        private static readonly float[] CloudSteps = { 0f, 0.15f, 0.3f, 0.45f, 0.65f, 0.9f, 1.2f, 1.6f, 2f };
        private const float CloudSmooth = 1.2f;

        /// <summary>Where the pieces of a bent front meet (which of CloudSteps), and the cosine of the bend from which on.</summary>
        private static readonly int[] CloudJoints = { 2, 5, 8 };
        private const float CloudBent = 0.99f;
        private readonly List<PlumeRing> _cloud = new List<PlumeRing>();
        private int _cloudUsed;

        /// <summary>
        /// Exhaust blown sideways or into the wind (a boostback, a braking burn) turns round within less
        /// than its own width: slices across its path would cut through each other. Such a burn is
        /// drawn as what it is: a jet from the engine that ends in a rounded cloud, and that cloud
        /// carried off by the wind, its middle line smoothed over about its own radius. As the
        /// exhaust turns from trailing to sideways, the trailing plume fades out while this fades in.
        /// </summary>
        private void BlownBack()
        {
            this._cloudUsed = 0;
            this._runs = 0;
            this._pieces.Eddies.Drawn = false;
            this._pieces.Eddies.Cloud = false;
            var any = false;
            foreach (var ring in this._chain)
            {
                ring.Blown = 0f;
                ring.Soft = 0f;
                ring.Joint = 0;
                ring.Ahead = false;
                ring.Cloudy = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(BlownFrom, BlownFull, ring.Toward));
                ring.Mixed = Mix(ring) * this._pieces.Eddies.Setting;
                this._pieces.Eddies.Drawn |= ring.Mixed > 0.02f;
                if (ring.Mixed > 0f)
                {
                    ring.DrawRadius *= Wider(ring);
                }

                ring.Churn = ring.Cloudy > 0f || ring.Mixed > 0f ? Churned(ring) : Vector3.zero;
                any |= ring.Cloudy > 0f;
            }

            if (!any)
            {
                return;
            }

            // By the gas's own release, not by what the craft does now: when a boostback turns into flying back, the cloud stays
            // a cloud and only the gas released from then on trails. Gas released in between is partly in both.
            this._shaped.Clear();
            for (var start = 0; start < this._chain.Count;)
            {
                var end = start + 1;
                while (end < this._chain.Count && this._chain[end].Burn == this._chain[start].Burn)
                {
                    end++;
                }

                var cloud = this.NextRun(start, end, true, out var cloudEnd);
                var trail = this.NextRun(start, end, false, out var trailEnd);
                while (cloud < end || trail < end)
                {
                    if (cloud <= trail)
                    {
                        // One ring more each way: its light goes to nothing there.
                        var from = Mathf.Max(cloud - 1, start);
                        var to = Mathf.Min(cloudEnd + 1, end);
                        if (to - from >= 3)
                        {
                            this.BlowBurn(from, to);
                        }
                        else
                        {
                            for (var i = cloud; i < cloudEnd; i++)
                            {
                                this._chain[i].Cloudy = 0f;
                            }
                        }

                        cloud = this.NextRun(cloudEnd, end, true, out cloudEnd);
                    }
                    else
                    {
                        // Gas that trailed before the cloud is a plume apart from the gas that trails now.
                        var apart = trail > start;
                        this._runs += apart ? 1 : 0;
                        for (var i = trail; i < Mathf.Min(trailEnd + 1, end); i++)
                        {
                            var ring = this._chain[i];
                            if (apart)
                            {
                                ring = this.Drawn(ring);
                                ring.Burn = -1 - (2 * this._runs);
                                ring.DrawLight *= 1f - ring.Cloudy;
                                ring.DrawSmoke *= 1f - ring.Cloudy;
                                ring.Soften();
                            }

                            this._shaped.Add(ring);
                        }

                        trail = this.NextRun(trailEnd, end, false, out trailEnd);
                    }
                }

                start = end;
            }

            foreach (var ring in this._chain)
            {
                ring.DrawLight *= 1f - ring.Cloudy;
                ring.DrawSmoke *= 1f - ring.Cloudy;
                ring.Soften();
            }

            this._chain.Clear();
            this._chain.AddRange(this._shaped);
        }

        /// <summary>The next rings (from, until runEnd) with any of their gas in a cloud, or any trailing; end: none.</summary>
        private int NextRun(int from, int end, bool cloud, out int runEnd)
        {
            while (from < end && !In(this._chain[from]))
            {
                from++;
            }

            runEnd = from;
            while (runEnd < end && In(this._chain[runEnd]))
            {
                runEnd++;
            }

            return from;

            bool In(PlumeRing ring) => cloud ? ring.Cloudy > 0f : ring.Cloudy < 1f;
        }

        /// <summary>
        /// Where the plume's edge meets the air rushing past, the two mix, in a layer that starts at the engine and grows downstream
        /// until it has eaten through the whole plume: from this many of its widest radii behind the engine to that many.
        /// </summary>
        private const float MixFrom = 1.5f;
        private const float MixFull = 300f;
        private const float MixMost = 0.8f;

        /// <summary>The billows in a trailing plume are this many times as large for its width as in a cloud: they had the whole way downstream to grow.</summary>
        private const float TrailBillows = 2.8f;

        /// <summary>Mixing with air makes it wider the further downstream, up to this many times (its light is spread over that width: more see-through).</summary>
        private const float WidenMost = 2.6f;
        private const float WidenFull = 700f;

        private static float Wider(PlumeRing ring)
        {
            var far = Mathf.Max(ring.Travelled, 0f) / Mathf.Max(ring.Limit, 1f);
            var part = Mathf.Clamp01(Mathf.InverseLerp(Mathf.Log(0.25f * MixFull), Mathf.Log(WidenFull), Mathf.Log(Mathf.Max(far, 1e-3f))));
            return 1f + ((WidenMost - 1f) * ring.Mixing * part * part * (3f - (2f * part)));
        }

        private static float Mix(PlumeRing ring)
        {
            if (ring.Mixing <= 0f)
            {
                return 0f;
            }

            var far = Mathf.Max(ring.Travelled, 0f) / Mathf.Max(ring.Limit, 1f);
            return MixMost * ring.Mixing * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Mathf.Log(MixFrom), Mathf.Log(MixFull), Mathf.Log(Mathf.Max(far, 1e-3f))));
        }

        /// <summary>How many jets and clouds this frame: each a plume of its own.</summary>
        private int _runs;

        /// <summary>
        /// The billows' two layers slide past each other this fast (share of the wind) right behind the engine, and slower and slower as the gas
        /// is left behind: at half the speed once the wind has carried it this many of its widest radii.
        /// </summary>
        private const float ChurnSpeed = 0.15f;
        private const float ChurnSlows = 2f;

        private static Vector3 Churned(PlumeRing ring)
        {
            var wind = Mathf.Max(ring.Headwind, 1f);
            var time = ChurnSlows * Mathf.Max(ring.Swollen, ring.Limit, 1f) / wind;
            var way = ring.Downwind;
            var aside = Vector3.Cross(way, Mathf.Abs(way.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            return ((0.5f * way) + (0.87f * aside)) * (ChurnSpeed * wind * time * Mathf.Log(1f + (Mathf.Max(ring.Age, 0f) / time)));
        }

        /// <summary>From where to where (Toward) the exhaust counts as blown back: about 37 to 70 degrees off trailing.</summary>
        private const float BlownFrom = -0.8f;
        private const float BlownFull = -0.35f;

        /// <summary>The jet becomes the cloud where it is this share of the full width.</summary>
        private const float CloudFrom = 0.35f;

        /// <summary>One burn's rings (start to end) as a jet and a cloud into _shaped, with the part of their light that is in it.</summary>
        private void BlowBurn(int start, int end)
        {
            this._runs++;
            var first = this._chain[start];
            var axis = this.Along(start, end);

            // Behind a burning ball the gas is as wide as the ball (growing with it as it lights), and nothing of it shows ahead of the fire.
            var fire = first.Fire;
            var wake = Mathf.Lerp(1f, first.Wake * (first == this._nozzle ? Mathf.Lerp(WakeAtFirst, 1f, this._entry.Grown) : 1f), fire);

            // Where the jet ends and the cloud begins: once the gas is wide, and not before the wind
            // has stopped it (its farthest point upwind). Between two rings, so it moves smoothly.
            var at = 0f;
            var wide = CloudFrom * first.Limit;
            for (var i = start + 1; i < end && first.DrawRadius < wide; i++)
            {
                var before = this._chain[i - 1].DrawRadius;
                var here = this._chain[i].DrawRadius;
                at = here >= wide ? i - 1 - start + Mathf.InverseLerp(before, here, wide) : i - start;
                if (here >= wide)
                {
                    break;
                }
            }

            at = Mathf.Min(Mathf.Max(at, this.Turn(start, end, first.Downwind)), end - start - 2);
            var from = this._shaped.Count;
            var whole = Mathf.FloorToInt(at);
            var head = this.Drawn(this._chain[start + whole]);
            Between(head, this._chain[start + whole], this._chain[start + whole + 1], at - whole);
            var next = start + whole + 1;
            if (at > 0f)
            {
                // The jet, a straight plume of its own that fades out into the cloud.
                var way = (this._chain[start + 1].Position - first.Position).normalized;
                var length = Mathf.Max((head.Position - first.Position).magnitude, 1e-3f);
                for (var i = start; i <= next; i++)
                {
                    var jet = this.Drawn(i < next ? this._chain[i] : head);
                    jet.Mixed = 0f;
                    var gone = i < next ? Mathf.Clamp01((jet.Position - first.Position).magnitude / length) : 1f;
                    jet.Position = first.Position + (way * (gone * length));
                    jet.DrawLight *= jet.Cloudy * (1f - fire) * (1f - Mathf.SmoothStep(0f, 1f, gone));

                    // Inside the cloud nothing holds it in a shell: it thins from the middle outwards. With a
                    // shell it showed as a hard cone in the soft cloud, sticking out through its front.
                    jet.Fading = 1f;
                    jet.DrawSmoke *= jet.Cloudy * (1f - Mathf.SmoothStep(0f, 1f, gone));
                    jet.Burn = -1 - (2 * this._runs);
                    jet.Blown = 1f;
                    this._shaped.Add(jet);
                }

                from = this._shaped.Count;
            }

            // The cloud's middle line and width by how far down the wind.
            var origin = head.Position;
            this._line.Clear();
            this._down.Clear();
            this._line.Add(new Vector4(0f, 0f, 0f, head.DrawRadius));
            this._down.Add(0f);
            for (var i = next; i < end; i++)
            {
                var offset = this._chain[i].Position - origin;
                var along = Vector3.Dot(offset, axis);
                var aside = offset - (axis * along);
                this._line.Add(new Vector4(aside.x, aside.y, aside.z, this._chain[i].DrawRadius));
                this._down.Add(Mathf.Max(along, this._down[this._down.Count - 1] + 0.01f));
            }

            // Near its front, gas on its way round lies close together down the wind: slices at fixed
            // places stand in for it there, and the rings themselves go on from where they end.
            var last = this._down[this._down.Count - 1];
            var size = Mathf.Max(head.DrawRadius, 1f);
            var k = 0;
            foreach (var place in CloudSteps)
            {
                var along = place * size;
                if (along > 0.5f * last)
                {
                    break;
                }

                while (k < this._down.Count - 2 && this._down[k + 1] < along)
                {
                    k++;
                }

                var older = this._chain[next + k];
                var ring = this.Drawn(older);
                Between(ring, k == 0 ? head : this._chain[next + k - 1], older, Mathf.InverseLerp(this._down[k], this._down[k + 1], along));
                AddCloud(ring, k, along);
            }

            var fixedUntil = this._shaped.Count > from ? Vector3.Dot(this._shaped[this._shaped.Count - 1].Position - origin, axis) + (0.1f * size) : 0f;
            for (var i = 1; i < this._down.Count; i++)
            {
                if (this._down[i] > fixedUntil || i >= this._down.Count - 2)
                {
                    AddCloud(this.Drawn(this._chain[next + i - 1]), i, this._down[i]);
                }
            }

            if (this._shaped.Count > from)
            {
                head = this._shaped[from];
            }

            void AddCloud(PlumeRing ring, int near, float along)
            {
                ring.Mixed = 0f;
                if (ring.Turbulent > 0f)
                {
                    this._pieces.Eddies.Drawn = true;
                    this._pieces.Eddies.Cloud = true;
                    ring.Roughness = -ring.Turbulent * Mathf.Lerp(EddyFront, 1f, along / (EddyGrow * size));
                }

                var caps = 1f - Mathf.InverseLerp(last - ring.DrawRadius, last, along);
                var mean = this.Mean(near, along, CloudSmooth * ring.DrawRadius * caps);
                ring.Position = origin + (axis * along) + (Vector3)mean;
                ring.DrawRadius = Mathf.Lerp(ring.DrawRadius, mean.w, caps);
                ring.CoreRadius = ring.DrawRadius;
                ring.DrawLight *= ring.Cloudy;
                if (fire > 0f)
                {
                    ring.DrawRadius *= wake;
                    ring.CoreRadius *= wake;
                    var behind = Vector3.Dot(ring.Position - first.Position, axis) / (WakeFrom * Mathf.Max(ring.DrawRadius, 1f));
                    ring.DrawLight *= Mathf.Lerp(1f, Mathf.SmoothStep(0f, 1f, behind), fire);
                }

                ring.DrawSmoke *= ring.Cloudy;
                ring.Burn = -2 - (2 * this._runs);
                ring.Blown = 1f;
                ring.Beam = 0f;
                this._shaped.Add(ring);
            }

            // Bent near its front: its pieces meet at places fixed to the front, which move along smoothly. Found by the angle
            // from ring to ring they hopped from one to the next, and what lies beside the bend with them.
            var steps = Mathf.Min(this._shaped.Count - from, CloudSteps.Length) - 1;
            if (steps >= CloudJoints[CloudJoints.Length - 1])
            {
                var ahead = (this._shaped[from + 1].Position - this._shaped[from].Position).normalized;
                var behind = (this._shaped[from + steps].Position - this._shaped[from + steps - 1].Position).normalized;
                if (Vector3.Dot(ahead, behind) < CloudBent)
                {
                    for (var i = 0; i <= steps; i++)
                    {
                        this._shaped[from + i].Joint = System.Array.IndexOf(CloudJoints, i) >= 0 ? 2 : 1;
                    }
                }
            }

            // Its rounded front, where the wind meets it, in line with the gas behind it (no kink).
            var onward = this._shaped.Count > from + 1 ? (this._shaped[from + 1].Position - head.Position).normalized : axis;
            for (var i = 0; i < CloudNoseRings; i++)
            {
                var part = i == CloudNoseRings - 1 ? 0.999f : Mathf.Max((float)i / CloudNoseRings, 0.02f);
                var ring = this.Drawn(head);
                ring.Joint = Mathf.Min(head.Joint, 1);
                ring.Position = head.Position - (onward * (CloudNose * head.DrawRadius * (1f - (part * part))));
                ring.DrawRadius = head.DrawRadius * part;
                ring.CoreRadius = 0f;
                ring.Ahead = true;

                // The shell is as thin as its ring is small: at the very tip it lit up as a bright spot.
                ring.DrawLight *= (1f - fire) * Mathf.SmoothStep(0f, 1f, part / CloudTip);
                this._shaped.Insert(from + i, ring);
            }
        }

        /// <summary>
        /// The way a cloud lies: down the wind its gas met at release, averaged over its fresher part. In steady flight that is the wind now; a
        /// craft that turns back has its older gas still along its earlier way, and along the wind of now that would lie in a sharp kink.
        /// </summary>
        private Vector3 Along(int start, int end)
        {
            var first = this._chain[start];
            var time = AlongRadii * Mathf.Max(first.Swollen, first.Limit, 1f) / Mathf.Max(first.Headwind, 1f);
            var sum = 1e-3f * time * first.Downwind;
            for (var i = start + 1; i < end; i++)
            {
                var a = this._chain[i - 1];
                var b = this._chain[i];
                sum += Mathf.Max(b.Age - a.Age, 0f) * Mathf.Exp(-(b.Age - first.Age) / time) * (a.Downwind + b.Downwind);
            }

            return sum.sqrMagnitude > 1e-12f ? sum.normalized : first.Downwind;
        }

        /// <summary>...over about as long as the wind takes for this many of its widest radii.</summary>
        private const float AlongRadii = 4f;

        /// <summary>The burn's farthest point upwind, as a place in it (2.5: halfway its third and fourth ring): a parabola through the farthest ring and its neighbours.</summary>
        private float Turn(int start, int end, Vector3 axis)
        {
            var turn = start;
            var least = 0f;
            for (var i = start + 1; i < end; i++)
            {
                var along = Vector3.Dot(this._chain[i].Position - this._chain[start].Position, axis);
                if (along < least)
                {
                    least = along;
                    turn = i;
                }
            }

            if (turn == start || turn == end - 1)
            {
                return turn - start;
            }

            // Uneven spacing: fitted against the distance, then turned into a share of the interval.
            var a = this._chain[turn - 1].Position;
            var b = this._chain[turn].Position;
            var c = this._chain[turn + 1].Position;
            var x0 = -Mathf.Max(this._chain[turn].Age - this._chain[turn - 1].Age, 1e-5f);
            var x1 = Mathf.Max(this._chain[turn + 1].Age - this._chain[turn].Age, 1e-5f);
            var s0 = Vector3.Dot(b - a, axis) / -x0;
            var s1 = Vector3.Dot(c - b, axis) / x1;
            var bend = (s1 - s0) / (0.5f * (x1 - x0));
            var x = bend > 1e-6f ? Mathf.Clamp((0.5f * (x0 + 0f)) - (s0 / bend), x0, x1) : 0f;
            return turn - start + (x < 0f ? -(x / x0) : x / x1);
        }

        /// <summary>What drawing needs of the gas between two rings.</summary>
        private static void Between(PlumeRing ring, PlumeRing a, PlumeRing b, float part)
        {
            ring.Position = Vector3.Lerp(a.Position, b.Position, part);
            ring.DrawRadius = Mathf.Lerp(a.DrawRadius, b.DrawRadius, part);
            ring.CoreRadius = ring.DrawRadius;
            ring.DrawLight = Mathf.Lerp(a.DrawLight, b.DrawLight, part);
            ring.DrawSmoke = Mathf.Lerp(a.DrawSmoke, b.DrawSmoke, part);
            ring.Age = Mathf.Lerp(a.Age, b.Age, part);
            ring.ReleaseTime = Mathf.Lerp(a.ReleaseTime, b.ReleaseTime, part);
            ring.Travelled = Mathf.Lerp(a.Travelled, b.Travelled, part);
            ring.Cloudy = Mathf.Lerp(a.Cloudy, b.Cloudy, part);
            ring.Turbulent = Mathf.Lerp(a.Turbulent, b.Turbulent, part);
            ring.Churn = Vector3.Lerp(a.Churn, b.Churn, part);
            ring.SunShare = Mathf.Lerp(a.SunShare, b.SunShare, part);
        }

        /// <summary>The cloud's middle line: how far aside (xyz) and how wide (w), and how far down the wind that is, increasing.</summary>
        private readonly List<Vector4> _line = new List<Vector4>();
        private readonly List<float> _down = new List<float>();

        /// <summary>The line's mean within `window` (m down the wind) either way of `at`, which lies at or just past point `near`; beyond its ends as at its ends.</summary>
        private Vector4 Mean(int near, float at, float window)
        {
            window = Mathf.Max(window, 0.01f);
            var low = at - window;
            var high = at + window;
            var count = this._line.Count;
            var sum = (this._line[0] * Mathf.Max(-low, 0f)) + (this._line[count - 1] * Mathf.Max(high - this._down[count - 1], 0f));
            for (var j = near; j >= 0; j--)
            {
                if (j < count - 1)
                {
                    sum += Part(j);
                }

                if (this._down[j] < low)
                {
                    break;
                }
            }

            for (var j = near + 1; j < count - 1 && this._down[j] < high; j++)
            {
                sum += Part(j);
            }

            return sum / (2f * window);

            Vector4 Part(int j)
            {
                var from = Mathf.Max(this._down[j], low);
                var to = Mathf.Min(this._down[j + 1], high);
                return to <= from ? Vector4.zero : Vector4.Lerp(this._line[j], this._line[j + 1], Mathf.InverseLerp(this._down[j], this._down[j + 1], 0.5f * (from + to))) * (to - from);
            }
        }

        /// <summary>A ring to draw like another, from the ones kept for this (no garbage every frame).</summary>
        private PlumeRing Drawn(PlumeRing like)
        {
            if (this._cloudUsed == this._cloud.Count)
            {
                this._cloud.Add(new PlumeRing());
            }

            var ring = this._cloud[this._cloudUsed++];
            DrawAs(ring, like);
            return ring;
        }

        /// <summary>Copies all that drawing needs.</summary>
        private static void DrawAs(PlumeRing ring, PlumeRing like)
        {
            ring.Position = like.Position;
            ring.DrawRadius = like.DrawRadius;
            ring.CoreRadius = like.DrawRadius;
            ring.DrawLight = like.DrawLight;
            ring.DrawSmoke = like.DrawSmoke;
            ring.Ahead = false;
            ring.Age = like.Age;
            ring.ReleaseTime = like.ReleaseTime;
            ring.Roughness = like.Roughness;
            ring.Softness = like.Softness;
            ring.Beam = like.Beam;
            ring.Fading = like.Fading;
            ring.SunShare = like.SunShare;
            ring.Facing = like.Facing;
            ring.Blown = like.Blown;
            ring.Toward = like.Toward;
            ring.Soft = like.Soft;
            ring.Joint = like.Joint;
            ring.Cloudy = like.Cloudy;
            ring.Turbulent = like.Turbulent;
            ring.Mixed = like.Mixed;
            ring.Churn = like.Churn;
            ring.MaxRadius = like.MaxRadius;
            ring.Limit = like.Limit;
            ring.Share = like.Share;
            ring.Travelled = like.Travelled;
            ring.Side = like.Side;
            ring.Burn = like.Burn;
            ring.LobeCount = like.LobeCount;
            ring.LobePhase = like.LobePhase;
            ring.Bulge = like.Bulge;
            ring.Contrast = like.Contrast;
        }

        /// <summary>
        /// The jellyfish shape: where the air holds the gas back, wide right behind the engine and the
        /// full width soon after; gas that has come loose gets a rounded nose. The widest radius stays the air's. Worked
        /// out from what each ring carries, so gas keeps its shape after shutdown.
        /// </summary>
        private void Jellyfish()
        {
            var any = false;
            foreach (var ring in this._chain)
            {
                ring.CoreRadius = ring.Ahead ? 0f : ring.DrawRadius;
                ring.Jelly = JellyShape * JellyAt(ring.MaxRadius) * (1f - ring.Facing) * (1f - ring.Blown);
                any |= ring.Jelly > 0f || (ring.Blown <= 0f && ring != this._nozzle);
            }

            if (!any)
            {
                return;
            }

            this._shaped.Clear();
            var used = 0;
            for (var start = 0; start < this._chain.Count;)
            {
                var end = start;
                var front = 0f;
                while (end < this._chain.Count && this._chain[end].Burn == this._chain[start].Burn)
                {
                    front = Mathf.Max(front, this._chain[end].Travelled);
                    end++;
                }

                used = this.ShapeBurn(start, end, front, used);
                start = end;
            }

            this._chain.Clear();
            this._chain.AddRange(this._shaped);
        }

        /// <summary>One burn's rings (start to end) as a jellyfish into _shaped; returns the nose rings used so far.</summary>
        private int ShapeBurn(int start, int end, float front, int used)
        {
            var first = this._chain[start];

            // Right after ignition the shape swells up with the first gas.
            var age = first == this._nozzle ? this._burnAge : this._chain[end - 1].Age;
            var swell = Mathf.SmoothStep(0f, 1f, age / JellySwell);
            var grown = 1f - Mathf.Exp(-front / (0.6f * Mathf.Max(first.Limit, 1f)));

            // Behind a burning engine nothing reaches ahead of it (the user's wish: the plume was
            // seen in front of the stage). Only gas that has come loose gets a nose, as it drifts off.
            var loose = first == this._nozzle ? 0f : Mathf.SmoothStep(0f, 1f, first.Travelled / (0.5f * Mathf.Max(first.Limit, 1f)));
            grown *= loose;
            var rate = -Mathf.Log(1f - (JellyBeside * JellyBeside)) / JellyAhead;
            for (var i = start; i < end; i++)
            {
                var ring = this._chain[i];
                var most = Mathf.Max(ring.Limit, 1f);
                // At the engine it opens no faster than its domes allow without bulging ahead of it.
                var along = ring.Travelled / most;
                var opened = (along * along / (along + (JellyAhead * (1f - loose)) + 1e-6f)) + (JellyAhead * grown);
                var wide = ring.Share * most * Mathf.Sqrt(1f - Mathf.Exp(-rate * opened));
                ring.DrawRadius = Mathf.Lerp(ring.DrawRadius, Mathf.Max(ring.DrawRadius, wide), ring.Jelly * swell);
            }

            // As long as it is wide, in the pictures' proportion: rounder as gas that has come loose widens.
            var size = JellyAhead / JellyBeside * first.DrawRadius * grown * first.Jelly * swell;

            // Gas that has come loose ends round at every height: its slices are domes, so without
            // this its end was hollow like a cup.
            if (first != this._nozzle && first.Blown <= 0f)
            {
                size = Mathf.Max(size, LooseNose * first.DrawRadius);
            }

            if (size >= 1f && end - start >= 2)
            {
                var burning = first == this._nozzle;
                var ahead = burning ? -this.Group.Back : (first.Position - this._chain[start + 1].Position).normalized;
                while (this._ahead.Count < used + AheadRings)
                {
                    this._ahead.Add(new PlumeRing());
                }

                for (var i = 0; i < AheadRings; i++)
                {
                    // Evenly spread over the width: close together at the tip, where it is round.
                    var part = i == AheadRings - 1 ? 0.999f : Mathf.Max((float)i / AheadRings, 0.02f);
                    var ring = this._ahead[used + i];
                    DrawAs(ring, first);
                    ring.Position = first.Position + (ahead * (size * (1f - (part * part))));
                    ring.DrawRadius = first.DrawRadius * part;
                    ring.DrawSmoke = 0f;
                    ring.CoreRadius = 0f;
                    ring.Jelly = first.Jelly;
                    ring.Ahead = true;
                    this._shaped.Add(ring);
                }

                used += AheadRings;
            }

            var from = this._shaped.Count - (size >= 1f && end - start >= 2 ? AheadRings : 0);
            for (var i = start; i < end; i++)
            {
                this._shaped.Add(this._chain[i]);
            }

            if (first.Blown <= 0f)
            {
                this.FadeEnds(from, first != this._nozzle);
            }

            return used;
        }

        /// <summary>
        /// Lets the gas of one burn (the rings from here on in _shaped) thin out towards its oldest
        /// end, and towards its newest once it has come loose: at full light to the last ring, every
        /// slice there showed as an edge. In a burn still short, over part of its length.
        /// </summary>
        private void FadeEnds(int from, bool loose)
        {
            var last = this._shaped.Count - 1;
            var length = 0f;
            for (var i = from; i < last; i++)
            {
                length += (this._shaped[i + 1].Position - this._shaped[i].Position).magnitude;
            }

            var newest = 0f;
            for (var i = from; i <= last && newest <= 0f; i++)
            {
                newest = this._shaped[i].Ahead ? 0f : this._shaped[i].DrawRadius;
            }

            var newer = Mathf.Max(Mathf.Min((EndFade + LooseNose) * newest, 0.5f * length), 1f);
            var older = Mathf.Max(Mathf.Min(EndFade * this._shaped[last].DrawRadius, 0.7f * length), 1f);
            var at = 0f;
            for (var i = from; i <= last; i++)
            {
                var ring = this._shaped[i];
                at += i > from ? (ring.Position - this._shaped[i - 1].Position).magnitude : 0f;
                var share = Mathf.SmoothStep(0f, 1f, (length - at) / older) * (loose ? Mathf.SmoothStep(0f, 1f, at / newer) : 1f);
                ring.DrawLight *= share;
                ring.DrawSmoke *= share;
            }
        }

        /// <summary>In from where the air lets the plume reach 350 m to 1400 m, out again as the edge turns soft.</summary>
        private static float JellyAt(float maxRadius)
        {
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2.55f, 3.15f, Mathf.Log10(Mathf.Max(maxRadius, 1f)))) * (1f - Softness(maxRadius));
        }

        private int _divide;
        private int _divideFrame = -1;

        /// <summary>
        /// How many screen pixels one pixel of the small texture stands for (across). The near camera
        /// takes over what the far camera chose this frame: they share their light by texture.
        /// </summary>
        private int Divide(Camera camera, PlumeCamera part)
        {
            var own = Mathf.Max(LowResDivide, 1);
            if (part == PlumeCamera.Near && this._divideFrame == Time.frameCount)
            {
                return this._divide;
            }

            // Old gas is soft: coarse from a much smaller share of the screen on. Thin on screen it stays
            // sharp, and costs little.
            var share = this.ShareOfScreen(camera);
            var old = !this.Group.Burning && (this._rings.Count == 0 || this._rings[0].Age > LeftoverAge);
            var most = !this.Group.Burning ? LeftoverDivide : (this._pieces.Eddies.Drawn ? CloudDivide : WideDivide);
            if (most > WideDivide && this.WidthInView(camera) < (this._divide >= most ? BroadUntil : BroadFrom))
            {
                most = WideDivide;
            }

            var edge = this._divide >= most ? WideUntil / WideFrom : 1f;
            var cloud = this.Group.Burning && most > WideDivide ? CloudShare : 1f;
            if (share > WideFrom * edge * cloud * (old ? LeftoverShare : 1f))
            {
                this._divide = Mathf.Max(own, most);
            }
            else
            {
                edge = this._divide >= WideDivide ? WideUntil / WideFrom : 1f;
                this._divide = old && share > SmallShare * edge ? Mathf.Max(own, WideDivide) : own;
            }

            this._divideFrame = Time.frameCount;
            return this._divide;
        }

        /// <summary>
        /// The widest gas whose middle is in view, as a share of the screen's height; 1 if there is none (the camera is in or
        /// beside it). Gas right next to the camera makes the box of ShareOfScreen large while all that shows is thin.
        /// </summary>
        private float WidthInView(Camera camera)
        {
            var view = camera.worldToCameraMatrix * this.Renderer.localToWorldMatrix;
            var projection = camera.projectionMatrix;
            var widest = -1f;
            foreach (var ring in this._chain)
            {
                var at = view.MultiplyPoint3x4(ring.Position);
                var radius = ring.DrawRadius;
                if (at.sqrMagnitude < radius * radius)
                {
                    return 1f;
                }

                if (at.z < 0f && Mathf.Abs(at.x * projection.m00) <= -at.z && Mathf.Abs(at.y * projection.m11) <= -at.z)
                {
                    widest = Mathf.Max(widest, projection.m11 * radius / -at.z);
                }
            }

            return widest < 0f ? 1f : widest;
        }

        /// <summary>Roughly how much of the screen the plume covers (0 to 1): the box around its rings.</summary>
        private float ShareOfScreen(Camera camera)
        {
            var view = camera.worldToCameraMatrix * this.Renderer.localToWorldMatrix;
            var projection = camera.projectionMatrix;
            var low = new Vector2(1f, 1f);
            var high = new Vector2(-1f, -1f);
            foreach (var ring in this._chain)
            {
                var at = view.MultiplyPoint3x4(ring.Position);
                var radius = ring.DrawRadius;
                if (at.sqrMagnitude < radius * radius)
                {
                    return 1f;
                }

                if (at.z >= 0f)
                {
                    continue;
                }

                var middle = new Vector2(at.x * projection.m00, at.y * projection.m11) / -at.z;
                var size = new Vector2(projection.m00, projection.m11) * (radius / -at.z);
                low = Vector2.Min(low, middle - size);
                high = Vector2.Max(high, middle + size);
            }

            low = Vector2.Max(low, -Vector2.one);
            high = Vector2.Min(high, Vector2.one);
            return 0.25f * Mathf.Max(high.x - low.x, 0f) * Mathf.Max(high.y - low.y, 0f);
        }

        /// <summary>
        /// Adds the near rings: where a ring released now would be at NearSteps of nearAge
        /// (relative to the nozzle, which keeps its velocity meanwhile) and how wide, by Step's
        /// drag and growth in small steps.
        /// </summary>
        private void NearPath(PlumeRing newest, float nearAge, float now)
        {
            const int Steps = 64;
            var back = this.Group.Back;
            var speed = Mathf.Max(newest.ExhaustSpeed, 1f);
            var air = this._airVelocity - this.Group.Velocity;
            var velocity = back * speed;
            var position = Vector3.zero;
            var radius = this._nozzle.Radius;
            var mass = Mathf.Max(this._releaseMass, 0.01f);
            var dt = nearAge / Steps;
            var t = 0f;
            var k = 0;
            for (var i = 0; i < Steps && k < NearSteps.Length; i++)
            {
                var nextRadius = Widen(newest, radius, (velocity - air).magnitude, this._density, dt);
                var relative = velocity - air;
                relative = Brake(relative, velocity, ref mass, newest.Length, newest.Facing, radius, nextRadius, this._density, dt);
                var nextVelocity = air + relative;
                var nextPosition = position + (nextVelocity * dt);
                var nextT = t + dt;
                while (k < NearSteps.Length && NearSteps[k] * nearAge <= nextT + 1e-6f)
                {
                    var f = ((NearSteps[k] * nearAge) - t) / dt;
                    if (this._near.Count <= k)
                    {
                        this._near.Add(new PlumeRing());
                    }

                    var near = this._near[k];
                    near.Position = this._nozzle.Position + Vector3.Lerp(position, nextPosition, f);
                    near.Radius = Mathf.Lerp(radius, nextRadius, f);
                    near.Light = newest.Light;
                    near.Age = NearSteps[k] * nearAge;
                    near.Smoke = newest.BaseSmoke * SmokeAt(near.Age);
                    near.ReleaseTime = now - near.Age;
                    near.Roughness = newest.Roughness;
                    near.Softness = newest.Softness;
                    near.Beam = newest.Beam;
                    near.Fading = newest.Fading;
                    near.SunShare = newest.SunShare;
                    near.Facing = newest.Facing;
                    near.BlownAs(newest);
                    near.MaxRadius = this._nozzle.MaxRadius;
                    near.Limit = this._nozzle.Limit;
                    near.Travelled = (near.Position - this._nozzle.Position).magnitude;
                    near.Side = this._nozzle.Side;
                    near.Burn = this._burn;
                    SetLobes(near, near.Age * newest.ExhaustSpeed, newest);
                    this._chain.Add(near);
                    k++;
                }

                velocity = nextVelocity;
                position = nextPosition;
                radius = nextRadius;
                t = nextT;
            }

            this._nearCount = k;
        }

        /// <summary>
        /// Bends the near rings to where the real gas of that age is, and to its light: in a turn or
        /// a throttle change the gas just released differs from the gas a little further back.
        /// </summary>
        private void JoinNearPath(float nearAge)
        {
            for (var i = 1; i < this._rings.Count; i++)
            {
                var newer = this._rings[i - 1];
                var older = this._rings[i];
                if (older.Burn != this._burn)
                {
                    return;
                }

                if (older.Age < nearAge)
                {
                    continue;
                }

                var f = Mathf.InverseLerp(newer.Age, older.Age, nearAge);
                var last = this._near[this._nearCount - 1];
                var off = Vector3.Lerp(newer.Position, older.Position, f) - last.Position;
                var light = Mathf.Lerp(newer.Light, older.Light, f) - last.Light;
                var smoke = Mathf.Lerp(newer.Smoke, older.Smoke, f) - last.Smoke;
                for (var k = 0; k < this._nearCount; k++)
                {
                    var near = this._near[k];
                    var share = near.Age / nearAge;
                    near.Position += off * (share * share);
                    near.Light += light * share;
                    near.Smoke += smoke * share;
                }

                return;
            }
        }

        /// <summary>A rounded, fading cap beyond the oldest ring of the plume that starts at groupStart, so its front has no flat, hard end; returns the caps used so far.</summary>
        private int AddCaps(int groupStart, int used)
        {
            var count = this._chain.Count;
            if (count - groupStart < 2)
            {
                return used;
            }

            while (this._caps.Count < used + 2)
            {
                this._caps.Add(new PlumeRing());
            }

            var front = this._chain[count - 1];
            var onward = (front.Position - this._chain[count - 2].Position).normalized;
            var near = this._caps[used];
            var far = this._caps[used + 1];
            this.Cap(near, front, onward, 0.12f, 0.97f, 0.5f);
            this.Cap(far, front, onward, 0.25f, 0.9f, 0f);
            this._chain.Add(near);
            this._chain.Add(far);
            return used + 2;
        }

        /// <summary>
        /// Gas blown back by the wind keeps swelling after the wind has stopped it: along the craft's way through the air it leaves
        /// its energy (seen from the air: its speed there) in every metre, and pushes the air aside as a blast wave around a line
        /// does, until still air's pressure holds it: energy per metre = SwollenHold × π × radius² × pressure (2.5: 1/(γ − 1)).
        /// </summary>
        private static void Swelling(PlumeRing ring, float flow, float wind, float through, double pressure)
        {
            var along = Mathf.Max(wind, 1f);
            var energy = 0.5f * flow * through * through / along;
            var blown = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(BlownFrom, BlownFull, ring.Toward));
            var most = pressure > 0 ? (float)System.Math.Min(System.Math.Sqrt(energy / (SwollenHold * System.Math.PI * pressure)), ring.MaxRadius) : ring.MaxRadius;
            ring.Headwind = along;
            ring.Swell = Mathf.Clamp(energy / Mathf.Max(ring.Thrust, 1f), 1f, 6f);
            ring.Swollen = Mathf.Lerp(ring.Limit, Mathf.Max(most, ring.Limit), blown);
        }

        private const double SwollenHold = 2.5;

        /// <summary>The gas swells from where it stands still beside the craft (its speed through the air is the wind's) and fully once it has slowed to this share of it.</summary>
        private const float SwellFull = 0.4f;

        /// <summary>A blast wave comes to its widest at full speed, not ever slower as in Widen: aimed this much further, and held there.</summary>
        private const float SwellReach = 1.35f;

        /// <summary>0: still pushing into the wind; 1: drifting with the air (relative: its speed through it).</summary>
        private static float Drifting(PlumeRing ring, float relative)
        {
            return ring.Swollen <= ring.Limit ? 0f : 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(SwellFull, 1f, relative / Mathf.Max(ring.Headwind, 1f)));
        }

        private static float Widest(PlumeRing ring, float relative)
        {
            return Mathf.Lerp(ring.Limit, Mathf.Max(ring.Swollen, ring.Limit), Drifting(ring, relative));
        }

        /// <summary>The radius after dt of a ring's gas now this wide, moving at this speed through the air.</summary>
        private static float Widen(PlumeRing ring, float radius, float relative, float density, float dt)
        {
            var drifting = Drifting(ring, relative);
            if (drifting <= 0f)
            {
                return Widen(radius, ring.Limit, ring.RadialSpeed, ring.Thrust, density, dt);
            }

            var widest = Mathf.Lerp(ring.Limit, ring.Swollen, drifting);
            var next = Widen(radius, widest * Mathf.Lerp(1f, SwellReach, drifting), ring.RadialSpeed, ring.Thrust * Mathf.Lerp(1f, ring.Swell, drifting), density, dt);
            return Mathf.Max(radius, Mathf.Min(widest, next));
        }

        /// <summary>
        /// The radius after dt: dr/dt = (1 − r/R) / (1/w + 2r/B). At the nozzle the gas spreads at its
        /// own speed w; the wider it is, the more air it has to push aside (B = √(thrust / air density):
        /// a blast wave around a line); it stops at the radius R the still air allows. In vacuum only
        /// w and R are left.
        /// </summary>
        private static float Widen(float radius, float maxRadius, float speed, float thrust, float density, float dt)
        {
            var largest = Mathf.Max(maxRadius, 1e-3f);
            var push = Mathf.Sqrt(Mathf.Max(density, 0f) / Mathf.Max(thrust, 1f));

            // Exact over the step for the speed at its middle.
            var half = Mathf.Min(largest, Grow(radius, 0.5f * dt, radius));
            return Mathf.Min(largest, Grow(radius, dt, half));

            float Grow(float from, float time, float at)
            {
                var slowed = speed / (1f + (2f * at * speed * push));
                return largest - ((largest - from) * Mathf.Exp(-slowed * time / largest));
            }
        }

        /// <summary>
        /// The ring's speed through the air after dt (relative: before it), as it shares its momentum
        /// with the air it sweeps up; that air's mass is added to the ring. The rings follow each
        /// other through the same air, so each meets only what enters as it widens, some mixed in at
        /// its sides and what blows against its side (flown: its way as seen from the nozzle). Blown
        /// ahead of the craft (facing), it cuts into the wind instead, and the rings within about a radius share the wind on its front.
        /// </summary>
        private static Vector3 Brake(Vector3 relative, Vector3 flown, ref float mass, float length, float facing, float from, float to, float density, float dt)
        {
            const float Mixing = 0.1f;
            var middle = 0.5f * (from + to);
            var along = flown.normalized;
            var speed = relative.magnitude;
            var across = (relative - (along * Vector3.Dot(relative, along))).magnitude;
            var entered = Mathf.PI * Mathf.Max((to * to) - (from * from), 0f);
            var sides = 2f * middle * dt * ((Mixing * Mathf.PI * speed) + across);
            var front = facing * Mathf.PI * middle * middle * speed * dt / (length + middle);
            var before = Mathf.Max(mass, 0.01f);
            var swept = density * length * (((1f - facing) * entered) + sides + front);

            // The wind on the front blows on past the gas: always fresh air, none of it carried along.
            mass = before + ((1f - facing) * swept);
            return relative * (before / (before + swept));
        }

        /// <summary>
        /// Moves and widens a ring over dt: the air it sweeps up slows it towards the air's own
        /// speed (Brake); it widens as Widen says. Young rings change fast (from the
        /// nozzle's size to hundreds of metres in a tenth of a second, and the drag grows with
        /// their width), so they move in small steps: the result doesn't depend on the frame rate.
        /// </summary>
        private static void Advance(PlumeRing ring, float dt, Vector3 air, float density, Vector3 nozzleVelocity)
        {
            var substeps = Mathf.Clamp(Mathf.CeilToInt(dt / (ring.Age < 1f ? SubstepYoung : SubstepOld)), 1, 16);
            var h = dt / substeps;
            for (var i = 0; i < substeps; i++)
            {
                var next = Widen(ring, ring.Radius, (ring.Velocity - air).magnitude, density, h);
                ring.Velocity = air + Brake(ring.Velocity - air, ring.Velocity - nozzleVelocity, ref ring.Mass, ring.Length, ring.Facing, ring.Radius, next, density, h);
                ring.Position += ring.Velocity * h;
                ring.Travelled += (ring.Velocity - nozzleVelocity).magnitude * h;
                ring.Radius = next;
            }
        }

        /// <summary>Debug: the drawn chain as text (one ring per line), to render it in the preview.</summary>
        public void DumpChain(System.Text.StringBuilder text)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var n in this.Group.Nozzles)
            {
                text.AppendLine(string.Format(c, "nozzle {0} {1} {2} {3} {4} {5} {6} {7} {8} {9}",
                    n.Position.x, n.Position.y, n.Position.z, n.Back.x, n.Back.y, n.Back.z, n.Radius, n.Thrust, n.Flow, n.Burning ? 1 : 0));
            }

            foreach (var r in this._chain)
            {
                text.AppendLine(string.Format(c, "ring {0} {1} {2} {3} {4} {5} {6} {7} {8} {9} {10} {11} {12} {13} {14} {15} {16}",
                    r.Position.x, r.Position.y, r.Position.z, r.DrawRadius, r.DrawLight, r.Age, r.ReleaseTime,
                    r.Roughness, r.Burn, r.Side.x, r.Side.y, r.Side.z, r.DrawSmoke, r.LobeCount, r.LobePhase, r.Bulge, r.Contrast));
            }
        }

        private void Cap(PlumeRing cap, PlumeRing front, Vector3 onward, float ahead, float width, float light)
        {
            cap.Position = front.Position + (onward * (ahead * front.Radius));
            cap.Radius = width * front.Radius;
            cap.Light = light * front.Light;
            cap.Smoke = light * front.Smoke;
            cap.Age = front.Age;
            cap.ReleaseTime = front.ReleaseTime;
            cap.Roughness = front.Roughness;
            cap.Softness = front.Softness;
            cap.Beam = front.Beam;
            cap.Fading = front.Fading;
            cap.SunShare = front.SunShare;
            cap.Facing = front.Facing;
            cap.BlownAs(front);
            cap.MaxRadius = front.MaxRadius;
            cap.Limit = front.Limit;
            cap.Share = width;
            cap.Travelled = front.Travelled;
            cap.Side = front.Side;
            cap.Burn = front.Burn;
            cap.LobeCount = front.LobeCount;
            cap.LobePhase = front.LobePhase;
            cap.Bulge = front.Bulge;
            cap.Contrast = front.Contrast;
        }
    }
}
