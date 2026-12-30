namespace VacuumPlumes
{
    using System.Collections.Generic;
    using UnityEngine;

    /// <summary>
    /// Where one burn's cloud blown back by the wind is this frame, as slices down the wind (EnginePlume.FindClouds), so
    /// another craft's plume can dissolve in it (EnginePlume.Dissolve).
    /// </summary>
    public class PlumeCloud
    {
        /// <summary>The cloud takes gas up from this many of its radii ahead of its first slice (its rounded front), fully this many behind it.</summary>
        private const float Front = 0.6f;
        private const float Full = 0.4f;

        /// <summary>...and within these shares of its radius from its middle line: fully, and at all.</summary>
        private const float Inside = 0.6f;
        private const float Outside = 1.1f;

        private readonly List<float> _along = new List<float>();
        private readonly List<Vector4> _middle = new List<Vector4>();
        private readonly List<float> _light = new List<float>();
        private Vector3 _axis;
        private Vector3 _origin;

        public int Count => this._along.Count;

        public void Clear()
        {
            this._along.Clear();
            this._middle.Clear();
            this._light.Clear();
        }

        /// <summary>The next older slice. They lie ever further down the wind; one that doesn't is left out.</summary>
        public void Add(Vector3 downwind, Vector3 position, float radius, float light)
        {
            if (this.Count == 0)
            {
                this._axis = downwind;
                this._origin = position;
            }

            var along = Vector3.Dot(position - this._origin, this._axis);
            if (this.Count > 0 && along <= this._along[this.Count - 1])
            {
                return;
            }

            this._along.Add(along);
            this._middle.Add(new Vector4(position.x, position.y, position.z, radius));
            this._light.Add(light);
        }

        /// <summary>How much of another plume's gas at this place is part of the cloud (0 to 1); gas brighter than the cloud is there still shows.</summary>
        public float Holds(Vector3 position, float light)
        {
            var last = this.Count - 1;
            if (last < 1)
            {
                return 0f;
            }

            var along = Vector3.Dot(position - this._origin, this._axis);
            var first = this._middle[0].w;
            if (along < -Front * first || along > this._along[last])
            {
                return 0f;
            }

            var next = this._along.BinarySearch(along);
            next = Mathf.Clamp(next < 0 ? ~next : next, 1, last);
            var f = Mathf.Clamp01(Mathf.InverseLerp(this._along[next - 1], this._along[next], along));
            var middle = Vector4.Lerp(this._middle[next - 1], this._middle[next], f);
            var off = Vector3.ProjectOnPlane(position - (Vector3)middle, this._axis).magnitude / Mathf.Max(middle.w, 1f);
            var within = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Inside, Outside, off));
            var behind = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-Front * first, Full * first, along));

            // Its oldest end is as wide as the rest but only just there: it takes up gas over a radius.
            var end = Mathf.Clamp01((this._along[last] - along) / Mathf.Max(this._middle[last].w, 1f));
            return within * behind * end * Mathf.Clamp01(2f * Mathf.Lerp(this._light[next - 1], this._light[next], f) / Mathf.Max(light, 1e-6f));
        }
    }
}
