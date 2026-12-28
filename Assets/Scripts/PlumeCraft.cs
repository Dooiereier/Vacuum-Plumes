namespace VacuumPlumes
{
    using System.Collections.Generic;
    using UnityEngine;

    /// <summary>
    /// Where a craft is and how large, for drawing it half in a plume's gas (Design-craft-in-plume.md):
    /// a rod with a thickness, in the game's frame.
    /// </summary>
    public struct PlumeCraft
    {
        /// <summary>The most craft one plume is split at.</summary>
        public const int Most = 3;

        // The gas ends softly: how far out it still counts, in the drawn radius.
        private const float GasReach = 1.5f;

        // A plume whose exhaust is blown back over its own craft (a braking burn): from this share on.
        private const float BlownOver = 0.01f;

        /// <summary>Which craft (the game's own object), to know a plume's own.</summary>
        public object Craft;

        public Vector3 Middle;

        /// <summary>From the middle to one end, along its longest side.</summary>
        public Vector3 Half;

        /// <summary>Half its size across.</summary>
        public float Width;

        /// <summary>Its size on screen, in pixels: the largest go first when there are more than <see cref="Most"/>.</summary>
        public float Pixels;

        /// <summary>From the middle to its furthest point.</summary>
        public float Reach => this.Half.magnitude + this.Width;

        /// <summary>
        /// Those of the craft that are in a plume's gas (its rings as drawn), into result. The craft that
        /// makes the plume sits at the very start of it, where one distance per pixel is already right: it only
        /// counts in gas that is blown back over it.
        /// </summary>
        public static void Pick(List<PlumeRing> chain, List<PlumeCraft> crafts, object own, List<PlumeCraft> result)
        {
            result.Clear();
            if (crafts == null)
            {
                return;
            }

            foreach (var craft in crafts)
            {
                if (!craft.In(chain, own != null && ReferenceEquals(craft.Craft, own)))
                {
                    continue;
                }

                var at = result.Count;
                while (at > 0 && result[at - 1].Pixels < craft.Pixels)
                {
                    at--;
                }

                result.Insert(at, craft);
                if (result.Count > Most)
                {
                    result.RemoveAt(Most);
                }
            }
        }

        private bool In(List<PlumeRing> chain, bool onlyBlown)
        {
            var reach = this.Reach;
            for (var i = 1; i < chain.Count; i++)
            {
                var a = chain[i - 1];
                var b = chain[i];
                if (a.Burn != b.Burn || (onlyBlown && a.Blown < BlownOver && b.Blown < BlownOver))
                {
                    continue;
                }

                var along = b.Position - a.Position;
                var part = Mathf.Clamp01(Vector3.Dot(this.Middle - a.Position, along) / Mathf.Max(along.sqrMagnitude, 1e-6f));
                var near = reach + (GasReach * Mathf.Lerp(a.DrawRadius, b.DrawRadius, part));
                if ((this.Middle - a.Position - (along * part)).sqrMagnitude < near * near)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
