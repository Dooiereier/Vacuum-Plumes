namespace VacuumPlumes
{
    using System.Collections.Generic;
    using UnityEngine;

    /// <summary>
    /// Which nozzles share a plume (Design-merged-engines.md): close together and pointing the same
    /// way. By then their gas has long run into each other: a plume only starts to show once it can
    /// grow to 30 m. Leaving takes more than joining, so steering doesn't switch a nozzle back and
    /// forth. Only positions and directions, burning or not, so throttling changes no group.
    /// </summary>
    public static class PlumeGrouping
    {
        public const float JoinDistance = 20f;
        public const float JoinAngle = 15f;
        public const float LeaveDistance = 25f;
        public const float LeaveAngle = 25f;

        /// <summary>The nozzles that no longer belong with the rest are taken out of the group, the farthest first.</summary>
        public static List<Nozzle> Leavers(List<Nozzle> group)
        {
            var leavers = SplitCrafts(group);
            while (group.Count > 1)
            {
                Mean(group, out var centre, out var back);
                var worst = -1;
                var worstBy = 1f;
                for (var i = 0; i < group.Count; i++)
                {
                    var by = Misfit(group[i], centre, back, LeaveDistance, LeaveAngle);
                    if (by > worstBy)
                    {
                        worst = i;
                        worstBy = by;
                    }
                }

                if (worst < 0)
                {
                    break;
                }

                leavers.Add(group[worst]);
                group.RemoveAt(worst);
            }

            return leavers;
        }

        /// <summary>
        /// After a stage has come off, a group can hold nozzles of two crafts: the craft whose engines
        /// made the plume (the most flow when they last burned) keeps it, the others are taken out.
        /// </summary>
        private static List<Nozzle> SplitCrafts(List<Nozzle> group)
        {
            var leavers = new List<Nozzle>();
            if (group.TrueForAll(nozzle => nozzle.Craft == group[0].Craft))
            {
                return leavers;
            }

            object keeper = null;
            var most = -1f;
            foreach (var nozzle in group)
            {
                var flow = 0f;
                foreach (var other in group)
                {
                    flow += other.Craft == nozzle.Craft ? other.LastFlow : 0f;
                }

                if (flow > most)
                {
                    keeper = nozzle.Craft;
                    most = flow;
                }
            }

            leavers.AddRange(group.FindAll(nozzle => nozzle.Craft != keeper));
            group.RemoveAll(nozzle => nozzle.Craft != keeper);
            return leavers;
        }

        /// <summary>
        /// Places nozzles without a plume: each joins the best fitting existing group; the rest form
        /// new groups (added to the list), each around the nozzle with the most others in reach, so
        /// the result doesn't depend on the order the engines were found in.
        /// </summary>
        public static void Place(List<Nozzle> loose, List<List<Nozzle>> groups, bool merge)
        {
            var left = new List<Nozzle>(loose);
            if (!merge)
            {
                foreach (var nozzle in left)
                {
                    groups.Add(new List<Nozzle> { nozzle });
                }

                return;
            }

            for (var i = left.Count - 1; i >= 0; i--)
            {
                List<Nozzle> best = null;
                var bestBy = 1f;
                foreach (var group in groups)
                {
                    if (group.Count == 0 || group[0].Craft != left[i].Craft)
                    {
                        continue;
                    }

                    Mean(group, out var centre, out var back);
                    var by = Misfit(left[i], centre, back, JoinDistance, JoinAngle);
                    if (by <= bestBy)
                    {
                        best = group;
                        bestBy = by;
                    }
                }

                if (best != null)
                {
                    best.Add(left[i]);
                    left.RemoveAt(i);
                }
            }

            while (left.Count > 0)
            {
                var seed = 0;
                var most = -1;
                var nearest = float.MaxValue;
                for (var i = 0; i < left.Count; i++)
                {
                    var inReach = 0;
                    var sum = 0f;
                    foreach (var other in left)
                    {
                        if (other.Craft == left[i].Craft && Misfit(other, left[i].Position, left[i].Back, JoinDistance, JoinAngle) <= 1f)
                        {
                            inReach++;
                            sum += (other.Position - left[i].Position).magnitude;
                        }
                    }

                    if (inReach > most || (inReach == most && sum < nearest))
                    {
                        seed = i;
                        most = inReach;
                        nearest = sum;
                    }
                }

                var group = new List<Nozzle> { left[seed] };
                var start = left[seed].Position;
                left.RemoveAt(seed);
                left.Sort((a, b) => (a.Position - start).sqrMagnitude.CompareTo((b.Position - start).sqrMagnitude));
                for (var i = 0; i < left.Count;)
                {
                    // In reach of the first one, not of the middle so far: that moves to one side while
                    // the group fills (a centre stage and one booster, before the other booster).
                    if (left[i].Craft == group[0].Craft && Misfit(left[i], group[0].Position, group[0].Back, JoinDistance, JoinAngle) <= 1f)
                    {
                        group.Add(left[i]);
                        left.RemoveAt(i);
                    }
                    else
                    {
                        i++;
                    }
                }

                // What doesn't fit the finished group makes another (at least one stays: this ends).
                left.AddRange(Leavers(group));
                groups.Add(group);
            }
        }

        /// <summary>How far out of a group a nozzle is: up to 1 it is within both limits.</summary>
        private static float Misfit(Nozzle nozzle, Vector3 centre, Vector3 back, float distance, float angle)
        {
            return Mathf.Max((nozzle.Position - centre).magnitude / distance, Vector3.Angle(nozzle.Back, back) / angle);
        }

        private static void Mean(List<Nozzle> group, out Vector3 centre, out Vector3 back)
        {
            var offset = Vector3.zero;
            back = Vector3.zero;
            foreach (var nozzle in group)
            {
                offset += nozzle.Position - group[0].Position;
                back += nozzle.Back;
            }

            centre = group[0].Position + (offset / group.Count);
            back = back.sqrMagnitude > 1e-6f ? back.normalized : group[0].Back;
        }
    }
}
