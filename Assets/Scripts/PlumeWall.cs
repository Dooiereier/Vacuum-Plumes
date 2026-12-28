namespace VacuumPlumes
{
    using UnityEngine;

    /// <summary>
    /// Where another craft's exhaust stops a plume's gas (PlumeMeetings), for the plume's shader: a bent sheet, and by when the
    /// gas was released which share of it stops there. Gas released before the exhausts met flies on.
    /// </summary>
    public class PlumeWall
    {
        /// <summary>The shares are kept every so many seconds, for this many times that long (the shader's _WallShare).</summary>
        public const float Interval = 0.5f;
        public const int Count = 32;

        private static readonly int MidId = Shader.PropertyToID("_WallMid");
        private static readonly int AxisId = Shader.PropertyToID("_WallAxis");
        private static readonly int TimeId = Shader.PropertyToID("_WallTime");
        private static readonly int ShareId = Shader.PropertyToID("_WallShare");

        public Vector4 Mid;
        public Vector4 Axis;
        public float Since;
        public readonly float[] Shares = new float[Count];

        /// <summary>side: 1 for the plume that comes from behind the wall's axis, -1 for the other.</summary>
        public void Set(MaterialPropertyBlock block, float side)
        {
            block.SetVector(MidId, this.Mid);
            block.SetVector(AxisId, this.Axis);
            block.SetVector(TimeId, new Vector4(this.Since, Interval, side, 1f));
            block.SetFloatArray(ShareId, this.Shares);
        }
    }
}
