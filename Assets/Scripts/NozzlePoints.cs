namespace VacuumPlumes
{
    using System.Collections.Generic;
    using UnityEngine;

    /// <summary>
    /// The bright point at every nozzle of a plume (every upper-stage photo has it): one flat square
    /// each, turned to the camera and sized by the shader (PlumeVolume.shader's Spot), at full
    /// resolution and with the scene's own depth test, so the craft hides each one by itself. Far
    /// away, where the points of a cluster fall together, they share the light of one engine as
    /// strong as all of them.
    /// </summary>
    public class NozzlePoints
    {
        /// <summary>The points fade over this time after the engines stop (s).</summary>
        private const float FadeTime = 0.5f;

        private static readonly int ShowId = Shader.PropertyToID("_PlumeShow");
        private static readonly Vector2[] Corners = { new Vector2(-1f, -1f), new Vector2(-1f, 1f), new Vector2(1f, 1f), new Vector2(1f, -1f) };

        private readonly Mesh _mesh = new Mesh { name = "VacuumPlumes.Points" };
        private readonly MeshRenderer _renderer;
        private readonly List<Vector3> _centres = new List<Vector3>();
        private readonly List<Vector4> _shapes = new List<Vector4>();
        private readonly List<Vector4> _lights = new List<Vector4>();
        private readonly List<int> _triangles = new List<int>();
        private float _light;

        public NozzlePoints(Transform parent, int layer, Material material)
        {
            this._mesh.MarkDynamic();
            var go = new GameObject("VacuumPlumes.Points") { layer = layer };
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = this._mesh;
            this._renderer = go.AddComponent<MeshRenderer>();
            this._renderer.sharedMaterial = material;
            this._renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            this._renderer.receiveShadows = false;
            this._renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            this._renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            this._renderer.enabled = false;
            var block = new MaterialPropertyBlock();
            block.SetFloat(ShowId, 2f);
            this._renderer.SetPropertyBlock(block);
        }

        public void Destroy()
        {
            if (this._renderer != null)
            {
                Object.Destroy(this._renderer.gameObject);
            }

            Object.Destroy(this._mesh);
        }

        /// <summary>Once per game step: after the engines stop, the points fade.</summary>
        public void Step(float dt, bool burning)
        {
            if (!burning)
            {
                this._light *= Mathf.Exp(-dt / FadeTime);
            }
        }

        /// <summary>Rebuilds the squares; light: the newest gas's, while burning.</summary>
        public void Build(NozzleGroup group, float light, bool visible)
        {
            this._light = group.Burning ? light : this._light;
            if (!visible || this._light < 1e-4f || group.Nozzles.Count == 0)
            {
                this._renderer.enabled = false;
                return;
            }

            this._centres.Clear();
            this._shapes.Clear();
            this._lights.Clear();
            this._triangles.Clear();
            foreach (var nozzle in group.Nozzles)
            {
                var share = group.Share(nozzle);
                if (share <= 0f)
                {
                    continue;
                }

                // Seen apart, each has the light of its own flow (EnginePlume.FlowLight, so not
                // simply a part of the plume's, which is limited); seen as one, its share of the whole.
                var apart = this._light * EnginePlume.FlowLight(nozzle.Weight) / Mathf.Max(EnginePlume.FlowLight(nozzle.Weight / share), 1e-4f);
                var first = this._centres.Count;
                foreach (var corner in Corners)
                {
                    this._centres.Add(nozzle.Position);
                    this._shapes.Add(new Vector4(corner.x, corner.y, nozzle.Radius, group.Spread));
                    this._lights.Add(new Vector4(apart, this._light * share, 0f, 0f));
                }

                this._triangles.Add(first);
                this._triangles.Add(first + 1);
                this._triangles.Add(first + 2);
                this._triangles.Add(first);
                this._triangles.Add(first + 2);
                this._triangles.Add(first + 3);
            }

            this._mesh.Clear();
            this._mesh.SetVertices(this._centres);
            this._mesh.SetUVs(0, this._shapes);
            this._mesh.SetUVs(1, this._lights);
            this._mesh.SetTriangles(this._triangles, 0, false);

            // The shader sizes them (at least a few pixels, however far away): never culled.
            this._mesh.bounds = new Bounds(group.Position, Vector3.one * 1e7f);
            this._renderer.enabled = this._centres.Count > 0;
        }
    }
}
