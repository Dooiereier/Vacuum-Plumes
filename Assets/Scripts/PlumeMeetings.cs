namespace VacuumPlumes
{
    using System.Collections.Generic;
    using UnityEngine;

    /// <summary>
    /// Two craft whose exhausts point at each other, as a booster turning back just under the stage it dropped
    /// (Design-colliding-plumes.md): both plumes stop where their pushes balance, and from there the gas runs out sideways
    /// as a ring. The further the craft are apart, the wider and fainter the ring, until it is gone.
    /// </summary>
    public class PlumeMeetings
    {
        /// <summary>Craft closer than the first two distances (m) don't have a ring yet; further than the last, no longer.</summary>
        private const float NearFrom = 10f;
        private const float NearFull = 40f;
        private const float Farthest = 5000f;

        /// <summary>How well each exhaust must point at the other craft's engines (cosine): from nothing to all of it.</summary>
        private const float FacingFrom = 0.42f;
        private const float FacingFull = 0.82f;

        /// <summary>Less than this share stopped by the other exhaust (the rest by the wind) is not seen.</summary>
        private const float LeastShare = 0.03f;

        /// <summary>
        /// The ring's radius: this part of the one where the wind balances both exhausts, plus this many times the distance
        /// between the engines. Fitted to a daylight video of a Falcon 9 (0.5 to 3 s after the booster lights).
        /// </summary>
        private const float RadiusByWind = 0.85f;
        private const float RadiusByGap = 0.35f;
        private const float WindBalance = 1.5f;
        private const float MostByGap = 2.5f;
        private const float SpreadTime = 0.3f;

        /// <summary>Its light, times the engine's own light over the radius squared: half a second of the booster's gas.</summary>
        private const float LightScale = 21500f;

        /// <summary>The part of the light that goes from the booster's own cloud into the ring.</summary>
        private const float FromCloud = 0.6f;

        /// <summary>How far it is torn: whole, and once nearly nothing is stopped by the other exhaust any more.</summary>
        private const float TornLeast = -0.1f;
        private const float TornMost = 0.3f;

        /// <summary>Its billows go by at this part of the wind's speed (at least MinSpeed): a new pattern every quarter second, as in the videos.</summary>
        private const float FlowShare = 0.35f;
        private const float MinSpeed = 1000f;

        /// <summary>The noise repeats after this many radii of flow, as in EntryFire.</summary>
        private const float FlowWrap = 100f / 21f;

        /// <summary>Bent back by the wind: at first, and how much more every second up to the most.</summary>
        private const float BendFirst = 0.28f;
        private const float BendRate = 0.05f;
        private const float BendMost = 0.5f;

        /// <summary>Seconds in which it comes in and goes out, and in which its size and place follow a sudden change.</summary>
        private const float ComeTime = 0.15f;
        private const float GoTime = 0.4f;
        private const float EaseTime = 0.2f;

        private readonly List<Meeting> _meetings = new List<Meeting>();
        private readonly Transform _parent;
        private bool _reported;

        public PlumeMeetings(Transform parent)
        {
            this._parent = parent;
        }

        private class Meeting
        {
            public EnginePlume Ahead;   // its exhaust goes with the wind
            public EnginePlume Into;    // blown back: the booster's
            public PlumeFire Ring;
            public readonly PlumeWall Wall = new PlumeWall();
            public float Share;
            public float Whole;         // how much of a ring that share still makes
            public Vector3 Offset;      // of the wall from the engines of Ahead
            public float Light;
            public float Come;
            public float Radius;
            public float Flow;
            public float Arc;
            public bool On;
        }

        public void Clear()
        {
            foreach (var meeting in this._meetings)
            {
                Release(meeting);
            }

            this._meetings.Clear();
        }

        /// <summary>One frame of game time, after the plumes' own step.</summary>
        public void Step(float dt, List<EnginePlume> plumes, float strength)
        {
            foreach (var meeting in this._meetings)
            {
                meeting.On = false;
            }

            if (dt <= 0f)
            {
                return;
            }

            if (strength > 0f && PlumeFire.Available)
            {
                for (var i = 0; i < plumes.Count; i++)
                {
                    for (var j = i + 1; j < plumes.Count; j++)
                    {
                        this.Meet(dt, plumes[i], plumes[j], strength);
                    }
                }
            }

            for (var i = this._meetings.Count - 1; i >= 0; i--)
            {
                var meeting = this._meetings[i];
                var wall = meeting.Wall;
                wall.Since += dt;
                if (!meeting.On)
                {
                    // One engine is off, or they point elsewhere: new gas flies on, what was stopped stays stopped.
                    meeting.Share = 0f;
                    meeting.Into.Given = 0f;
                    meeting.Come = Mathf.MoveTowards(meeting.Come, 0f, dt / GoTime);
                    if (!plumes.Contains(meeting.Ahead) || !plumes.Contains(meeting.Into) || (meeting.Ahead.RingCount == 0 && meeting.Into.RingCount == 0))
                    {
                        Release(meeting);
                        this._meetings.RemoveAt(i);
                        continue;
                    }
                }

                // This share for all gas from now on.
                for (var k = Mathf.Min(Mathf.CeilToInt(wall.Since / PlumeWall.Interval), PlumeWall.Count - 1); k < PlumeWall.Count; k++)
                {
                    wall.Shares[k] = meeting.Share;
                }
            }
        }

        /// <summary>Once per frame before the cameras draw: at the engines as they are now.</summary>
        public void Build(bool visible)
        {
            foreach (var meeting in this._meetings)
            {
                this.Place(meeting);

                if (!visible || meeting.Come <= 0f || meeting.Light <= 1e-4f)
                {
                    meeting.Ring?.Hide();
                    continue;
                }

                meeting.Ring ??= new PlumeFire(true, this._parent, meeting.Into.Renderer.gameObject.layer);
                var wall = meeting.Wall;
                var side = Vector3.ProjectOnPlane(meeting.Into.Group.Back, wall.Axis);
                side = side.sqrMagnitude > 1e-4f ? side : meeting.Into.Group.Side;
                meeting.Ring.ShowRing(wall.Mid, meeting.Radius, wall.Axis, side, meeting.Flow, meeting.Light * meeting.Come, Mathf.Lerp(TornMost, TornLeast, meeting.Whole), wall.Axis.w, meeting.Arc);
            }
        }

        public void Fill(Camera camera)
        {
            foreach (var meeting in this._meetings)
            {
                meeting.Ring?.Fill(camera);
            }
        }

        private void Meet(float dt, EnginePlume one, EnginePlume two, float strength)
        {
            if (!one.Burning || !two.Burning || one.Orphaned || two.Orphaned || ReferenceEquals(one.Group.Nozzles[0].Craft, two.Group.Nozzles[0].Craft))
            {
                return;
            }

            var gap = (one.Group.Position - two.Group.Position).magnitude;
            if (gap < NearFrom || gap > Farthest)
            {
                return;
            }

            // The one whose exhaust goes into the wind more.
            var air = one.Air;
            var wind = one.Group.Velocity - air.AirVelocity;
            var into = Vector3.Dot(one.Group.Back - two.Group.Back, wind) > 0f ? one : two;
            var ahead = into == one ? two : one;
            var meeting = this._meetings.Find(m => m.Ahead == ahead && m.Into == into);
            if (meeting == null && this._meetings.Exists(m => m.On && (m.Ahead == ahead || m.Into == into || m.Ahead == into || m.Into == ahead)))
            {
                // A plume stops at one other at a time.
                return;
            }

            var push = (float)(air.Density * wind.sqrMagnitude);
            var share = Balance(ahead, into, push, out _, out _) * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(NearFrom, NearFull, gap));
            if (share < LeastShare)
            {
                return;
            }

            var fresh = meeting == null || meeting.Share <= 0f;
            if (meeting != null && fresh && meeting.Come <= 0f)
            {
                // They meet again: afresh.
                Release(meeting);
                this._meetings.Remove(meeting);
                meeting = null;
            }

            if (meeting == null)
            {
                meeting = new Meeting { Ahead = ahead, Into = into };
                this._meetings.Add(meeting);
                if (!this._reported)
                {
                    this._reported = true;
                    PlumeLog.Info($"The exhausts of {ahead.Group.Name} and {into.Group.Name} meet: {gap:0} m apart, {share * 100f:0}% stopped by each other, the rest by the wind.");
                }
            }

            meeting.On = true;
            meeting.Share = strength * share;

            // The gas already pushed sideways keeps the ring together: it fades more slowly than the share itself, to nothing at the least.
            meeting.Whole = Mathf.Sqrt((share - LeastShare) / (1f - LeastShare));
            meeting.Come = Mathf.MoveTowards(meeting.Come, 1f, dt / ComeTime);
            into.Given = FromCloud * meeting.Share;

            var since = meeting.Wall.Since;
            var balance = MostByGap * gap;
            if (push > 0f)
            {
                balance = Mathf.Min(balance, Mathf.Sqrt(WindBalance * (ahead.Group.Thrust + into.Group.Thrust) / (Mathf.PI * push)));
            }

            var radius = ((RadiusByWind * balance) + (RadiusByGap * gap)) * (1f - Mathf.Exp(-(since + dt) / SpreadTime));
            meeting.Radius = meeting.Radius <= 0f || since < 4f * SpreadTime ? radius : Mathf.Lerp(meeting.Radius, radius, 1f - Mathf.Exp(-dt / EaseTime));
            meeting.Radius = Mathf.Max(meeting.Radius, 1f);
            meeting.Flow = (meeting.Flow + (dt * FlowShare * Mathf.Max(wind.magnitude, MinSpeed) / Mathf.Max(meeting.Radius, 30f))) % FlowWrap;

            // Turned away from the other craft, the exhaust only gives the side it points to.
            var off = Vector3.Angle(into.Group.Back, ahead.Group.Position - into.Group.Position);
            meeting.Arc = Mathf.Clamp01(off / 30f);

            var middle = 0.5f * (ahead.Group.Position + into.Group.Position);
            var lit = Mathf.Max(EnginePlume.Sunlit(middle, meeting.Radius, air), 0.5f);
            meeting.Light = LightScale * air.Brightness * EnginePlume.FlowLight(into.Group.Flow) * strength * meeting.Whole * lit / (meeting.Radius * meeting.Radius);
        }

        /// <summary>Where they meet, seen from the engines as they are now.</summary>
        private void Place(Meeting meeting)
        {
            var wall = meeting.Wall;
            if (!meeting.On)
            {
                // Over: it goes along with the engines, for the gas it stopped.
                var last = meeting.Ahead.Group.Position + meeting.Offset;
                wall.Mid = new Vector4(last.x, last.y, last.z, wall.Mid.w);
                return;
            }

            var air = meeting.Into.Air;
            var push = (float)(air.Density * (meeting.Into.Group.Velocity - air.AirVelocity).sqrMagnitude);
            Balance(meeting.Ahead, meeting.Into, push, out var middle, out var axis);
            meeting.Offset = middle - meeting.Ahead.Group.Position;
            wall.Mid = new Vector4(middle.x, middle.y, middle.z, Mathf.Max(meeting.Radius, 1f));
            wall.Axis = new Vector4(axis.x, axis.y, axis.z, Mathf.Min(BendFirst + (BendRate * wall.Since), BendMost));
            meeting.Ahead.StopAt(wall, 1f);
            meeting.Into.StopAt(wall, -1f);
        }

        /// <summary>
        /// The place along `into`'s exhaust where its push equals that of the other exhaust and the wind (each thins out with the
        /// square of the distance), the way the wall faces, and which share of the push against it is the other exhaust's.
        /// </summary>
        private static float Balance(EnginePlume ahead, EnginePlume into, float push, out Vector3 middle, out Vector3 axis)
        {
            var other = ahead.Group.Position;
            var from = into.Group.Position;
            var back = into.Group.Back;
            var way = other - from;
            var gap = way.magnitude;
            way /= Mathf.Max(gap, 1e-3f);
            var near = 0f;
            var far = gap;
            var theirs = 0f;
            for (var i = 0; i < 30; i++)
            {
                var at = 0.5f * (near + far);
                theirs = 2f * ahead.Group.Thrust / (Mathf.PI * Mathf.Max((from + (back * at) - other).sqrMagnitude, 1f));
                if (2f * into.Group.Thrust / (Mathf.PI * Mathf.Max(at * at, 1f)) > theirs + push)
                {
                    near = at;
                }
                else
                {
                    far = at;
                }
            }

            middle = from + (back * near);
            axis = ((middle - other).normalized - back).normalized;
            axis = axis.sqrMagnitude > 0.5f ? axis : -way;
            var facing = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(FacingFrom, FacingFull, Vector3.Dot(ahead.Group.Back, -way)))
                * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(FacingFrom, FacingFull, Vector3.Dot(back, way)));
            return facing * theirs / Mathf.Max(theirs + push, 1e-6f);
        }

        private static void Release(Meeting meeting)
        {
            meeting.Ring?.Destroy();
            meeting.Ahead.StopAt(null, 0f);
            meeting.Into.StopAt(null, 0f);
            meeting.Into.Given = 0f;
        }
    }
}
