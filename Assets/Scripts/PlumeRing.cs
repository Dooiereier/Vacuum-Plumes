namespace VacuumPlumes
{
    using UnityEngine;

    /// <summary>One puff of exhaust, released at the nozzle and moved by the mod itself.</summary>
    public class PlumeRing
    {
        /// <summary>Centre, in the game's frame (moved on every recentre).</summary>
        public Vector3 Position;

        public Vector3 Velocity;

        public float Radius;

        /// <summary>How fast the ring widens while far from <see cref="Limit"/>.</summary>
        public float RadialSpeed;

        /// <summary>The thrust (N) it was released with: how hard it pushes the air aside.</summary>
        public float Thrust;

        /// <summary>Where the exhaust's push meets still air's pressure at release (PlumeAir.MaxRadius): how thin the air is, for what appears when.</summary>
        public float MaxRadius;

        /// <summary>The way the air blew past the craft at release, and how far the exhaust pointed against it (-1 with it, as in a climb, to 1 straight into it).</summary>
        public Vector3 Downwind;
        public float Toward = -1f;

        /// <summary>How much of it is drawn as a cloud the wind blows back, by Toward: fixed at release, so gas keeps its look whatever the craft does later.</summary>
        public float Cloudy;

        /// <summary>How turbulent the air makes it (0..1), at release (PlumeEddies.TurbulentAt).</summary>
        public float Turbulent;

        /// <summary>How turbulent the air rushing past makes the edge of a trailing plume (0..1), at release; and how much of that shows here now (EnginePlume.Mix).</summary>
        public float Mixing;
        public float Mixed;

        /// <summary>How far (m) the two layers of its billows have slid from where they were at release, each its own way: they change shape by it (EnginePlume.Churned).</summary>
        public Vector3 Churn;

        /// <summary>1: drawn as a cloud the wind blows back (EnginePlume.BlownBack), 0: as a trailing plume.</summary>
        public float Blown;

        /// <summary>How wide it really gets: as MaxRadius, with the wind the craft flies into pressing as well.</summary>
        public float Limit;

        /// <summary>
        /// How wide gas blown back by the wind gets once the wind has stopped it (EnginePlume.Swelling): from then on only still
        /// air holds it. The wind's speed at release, and how much harder than its thrust the gas then pushes the air aside.
        /// </summary>
        public float Swollen;
        public float Headwind;
        public float Swell = 1f;

        /// <summary>The exhaust speed at release, for deciding when the ring has settled.</summary>
        public float ExhaustSpeed;

        /// <summary>Light at release: mass flow, the ring's own variation, and how thin the air was.</summary>
        public float BaseLight;

        /// <summary>What the shader gets this frame (<see cref="BaseLight"/> with size and fading).</summary>
        public float Light;

        /// <summary>Light before sunlight (EnginePlume.Shine): the faint cutoff, so gas in the planet's shadow isn't dropped.</summary>
        public float Unlit = 1f;

        /// <summary>Radius and light as drawn this frame: smoothed with the neighbouring rings, so the outline has no steps.</summary>
        public float DrawRadius;

        /// <summary>The light one ring has at release: merged rings can't get brighter than three times this.</summary>
        public float SingleLight;
        public float DrawLight;

        /// <summary>When it was released, on the manager's clock: the lumps in the shader are keyed to it, so they travel with the gas.</summary>
        public float ReleaseTime;

        public float Age;

        /// <summary>
        /// Engine smoke (Low Trail): how much of what is behind it the gas hides, looking across the
        /// middle; at release, now, and as drawn (smoothed like the light).
        /// </summary>
        public float BaseSmoke;
        public float Smoke;
        public float DrawSmoke;

        /// <summary>
        /// Lobes, one per engine on the cluster's outside (NozzleGroup.Lobes): how many (0: none), the
        /// angle of the first from Side times that number, how deep the dents between them are
        /// (share of the radius) and how much of the light is in them; at release, and now (they
        /// smooth out further back).
        /// </summary>
        public int LobeCount;
        public float LobePhase;
        public float BaseBulge;
        public float BaseContrast;
        public float Bulge;
        public float Contrast;

        /// <summary>Exhaust in the ring (mass flow × release interval) and the air it has swept up since (EnginePlume.Brake).</summary>
        public float Mass;

        /// <summary>How much of the plume's length it stands for (m): the air it meets.</summary>
        public float Length;

        /// <summary>1: blown ahead of the craft into the wind (a braking burn); 0: behind or beside it.</summary>
        public float Facing;

        /// <summary>A direction across the plume, fixed at release: the lumps' frame, so they don't turn when the craft rolls.</summary>
        public Vector3 Side;

        /// <summary>
        /// How lumpy its gas is (0..1): released in thicker air, the exhaust bunches into waves
        /// running backwards; in near-vacuum it stays smooth. Below 0, only as drawn: turbulent, this much (EnginePlume.BlowBurn).
        /// </summary>
        public float Roughness;

        /// <summary>Soft Edge: how soft its edge is (0..1), by how thin the air was at release (EnginePlume.Softness).</summary>
        public float Softness;

        /// <summary>Released behind a burning ball (EntryFire): how much of one, and how wide the gas is then, as a share of its width without.</summary>
        public float Fire;
        public float Wake = 1f;

        /// <summary>1 where there is hardly any air to hold the gas: no shell, it thins from the middle outwards (EnginePlume.Fading).</summary>
        public float Fading;

        /// <summary>How strong the beam along its middle is: 1 behind a single engine, 0 behind several.</summary>
        public float Beam = 1f;

        /// <summary>Jellyfish: the plume's own radius (its core's), when the drawn one is wider; 0 ahead of the nozzle; and how strong the jellyfish shape is here.</summary>
        public float CoreRadius;
        public float Jelly;
        public bool Ahead;

        /// <summary>The caps at a plume's far end: their share of the full width.</summary>
        public float Share = 1f;

        /// <summary>Seconds since it stopped growing and slowed to the air's speed (−1: not yet).</summary>
        public float SettledFor = -1f;

        /// <summary>Path length flown relative to the nozzle since release (which ring has overtaken which).</summary>
        public float Travelled;

        /// <summary>How much of its light is the sun's (0..1); the rest is the flame's (PlumeDusk).</summary>
        public float SunShare = 1f;

        /// <summary>In a cloud's bent front: 2 where its pieces meet, 1 in between (PlumePieces.Split leaves those together).</summary>
        public int Joint;

        /// <summary>1: drawn as soft as a cloud's jet, no shell or beam (Soften).</summary>
        public float Soft;

        /// <summary>
        /// Trailing gas of a burn that is also a cloud: as soft as the cloud's jet until it trails nearly straight. Shell and beam
        /// coming in along with the plume made it seem to open up at once.
        /// </summary>
        public void Soften()
        {
            this.Soft = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.98f, -0.8f, this.Toward));
        }

        /// <summary>For rings that stand in for others: what the wind did to that gas at its release.</summary>
        public void BlownAs(PlumeRing like)
        {
            this.Toward = like.Toward;
            this.Downwind = like.Downwind;
            this.Headwind = like.Headwind;
            this.Swollen = like.Swollen;
            this.Turbulent = like.Turbulent;
            this.Mixing = like.Mixing;
        }

        /// <summary>Which burn released it (counts ignitions): gas of separate burns is drawn as separate plumes, never joined.</summary>
        public int Burn;
    }
}
