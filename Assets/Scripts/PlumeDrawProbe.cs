namespace VacuumPlumes
{
    using UnityEngine;

    /// <summary>
    /// Debug: logs which cameras draw a plume (Unity calls OnWillRenderObject once per camera that
    /// draws the renderer, after culling), every few seconds, with the renderer's world bounds.
    /// </summary>
    public class PlumeDrawProbe : MonoBehaviour
    {
        private const float Interval = 5f;
        private readonly System.Collections.Generic.HashSet<string> _cameras = new System.Collections.Generic.HashSet<string>();
        private float _next;
        private Renderer _renderer;

        private void Awake()
        {
            this._renderer = this.GetComponent<Renderer>();
        }

        private void OnWillRenderObject()
        {
            if (!PlumeLog.DebugEnabled || Camera.current == null)
            {
                return;
            }

            this._cameras.Add(Camera.current.name);
            if (Time.unscaledTime < this._next)
            {
                return;
            }

            this._next = Time.unscaledTime + Interval;
            var bounds = this._renderer.bounds;
            var distance = Camera.current.transform.InverseTransformPoint(bounds.center).z;
            PlumeLog.Info($"Plume drawn by {string.Join(", ", this._cameras)} in the last {Interval:0} s; bounds {bounds.size.magnitude:0} m across, centre {distance:0} m in front of {Camera.current.name}.");
            this._cameras.Clear();
        }
    }
}
