namespace VacuumPlumes
{
    using UnityEngine;
    using UnityEngine.Rendering;

    /// <summary>
    /// Draws one burning ball, or the ring where two exhausts meet (PlumeFire.shader). As PlumeLowRes does
    /// for a plume: just before a camera draws it is marched into a small texture, which a box in the
    /// scene then shows, at the distance the light comes from, so craft and ground in front hide it.
    /// </summary>
    public class PlumeFire
    {
        /// <summary>The box, in radii: as far as the shader's ball reaches (REACH).</summary>
        private const float BallReach = 1.75f;

        /// <summary>The screen's width and height divided by this.</summary>
        private const int BallDivide = 2;
        private const int RingDivide = 3;

        private static readonly int LowId = Shader.PropertyToID("_FireLow");
        private static readonly int AwayId = Shader.PropertyToID("_FireAway");
        private static readonly int EyeId = Shader.PropertyToID("_FireEye");
        private static readonly int MidId = Shader.PropertyToID("_Mid");
        private static readonly int AxisId = Shader.PropertyToID("_Axis");
        private static readonly int E1Id = Shader.PropertyToID("_E1");
        private static readonly int E2Id = Shader.PropertyToID("_E2");
        private static readonly int FlowId = Shader.PropertyToID("_Flow");
        private static readonly int BumpsId = Shader.PropertyToID("_Bumps");
        private static readonly int GrowId = Shader.PropertyToID("_Grow");
        private static readonly int GlowId = Shader.PropertyToID("_Glow");
        private static readonly int OutId = Shader.PropertyToID("_Out");
        private static readonly int GreenId = Shader.PropertyToID("_Green");
        private static readonly int SeedId = Shader.PropertyToID("_Seed");
        private static readonly int BendId = Shader.PropertyToID("_Bend");
        private static readonly int ArcId = Shader.PropertyToID("_Arc");
        private const string RingKeyword = "FIRE_RING";

        private static Material _ballMaterial;
        private static Material _ringMaterial;
        private static Mesh _box;

        private readonly bool _ring;
        private readonly MeshRenderer _renderer;
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
        private readonly CommandBuffer _commands = new CommandBuffer { name = "VacuumPlumes.Fire" };
        private readonly RenderTargetIdentifier[] _both = new RenderTargetIdentifier[2];
        private RenderTexture _low;
        private RenderTexture _away;

        public PlumeFire(bool ring, Transform parent, int layer)
        {
            this._ring = ring;
            var go = new GameObject(ring ? "VacuumPlumes.Ring" : "VacuumPlumes.Ball");
            go.transform.SetParent(parent, false);
            go.layer = layer;
            go.AddComponent<MeshFilter>().sharedMesh = Box();
            this._renderer = go.AddComponent<MeshRenderer>();
            this._renderer.sharedMaterial = SharedMaterial(ring);
            this._renderer.shadowCastingMode = ShadowCastingMode.Off;
            this._renderer.receiveShadows = false;
            this._renderer.lightProbeUsage = LightProbeUsage.Off;
            this._renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            this._renderer.enabled = false;
        }

        /// <summary>Whether it can be drawn at all: the shader is there.</summary>
        public static bool Available => PlumeShader.FireMaterial != null;

        public bool Shown => this._renderer.enabled;

        public void Hide()
        {
            this._renderer.enabled = false;
        }

        public void Destroy()
        {
            this._commands.Release();
            Drop(ref this._low);
            Drop(ref this._away);
            if (this._renderer != null)
            {
                Object.Destroy(this._renderer.gameObject);
            }
        }

        /// <summary>The ball as it is this frame: axis the way the wind blows, side a direction fixed to the craft.</summary>
        public void ShowBall(Vector3 middle, float radius, Vector3 axis, Vector3 side, float flow, float bumps, float grow, float amount, float torn, float green)
        {
            this.Place(middle, radius, axis, side, BallReach);
            this._block.SetFloat(FlowId, flow);
            this._block.SetFloat(BumpsId, bumps);
            this._block.SetFloat(GrowId, Mathf.Max(grow, 0.02f));
            this._block.SetFloat(GlowId, amount);
            this._block.SetFloat(OutId, torn);
            this._block.SetFloat(GreenId, green);
            this._renderer.SetPropertyBlock(this._block);
            this._renderer.enabled = true;
        }

        /// <summary>The ring as it is this frame: bend how far the wind bends it back, arc 1 for only the side towards `side`.</summary>
        public void ShowRing(Vector3 middle, float radius, Vector3 axis, Vector3 side, float flow, float light, float torn, float bend, float arc)
        {
            this.Place(middle, radius, axis, side, Mathf.Sqrt(5.7f + (24f * bend * bend)));
            this._block.SetFloat(FlowId, flow);
            this._block.SetFloat(GlowId, light);
            this._block.SetFloat(OutId, torn);
            this._block.SetFloat(BendId, bend);
            this._block.SetFloat(ArcId, arc);
            this._renderer.SetPropertyBlock(this._block);
            this._renderer.enabled = true;
        }

        /// <summary>Right before a camera draws (its stretch of view depth is already set): into the small texture, as this camera sees it.</summary>
        public void Fill(Camera camera)
        {
            if (!this._renderer.enabled)
            {
                return;
            }

            var divide = this._ring ? RingDivide : BallDivide;
            var width = Mathf.Max(1, (camera.pixelWidth + divide - 1) / divide);
            var height = Mathf.Max(1, (camera.pixelHeight + divide - 1) / divide);
            if (this._low == null || this._low.width != width || this._low.height != height || !this._low.IsCreated() || !this._away.IsCreated())
            {
                Drop(ref this._low);
                Drop(ref this._away);
                this._low = Make("VacuumPlumes.FireLow", width, height);
                this._away = Make("VacuumPlumes.FireAway", width, height);
                this._block.SetTexture(LowId, this._low);
                this._block.SetTexture(AwayId, this._away);
                this._renderer.SetPropertyBlock(this._block);
            }

            var commands = this._commands;
            commands.Clear();
            this._both[0] = this._low;
            this._both[1] = this._away;
            commands.SetRenderTarget(this._both, this._low);
            commands.ClearRenderTarget(true, true, Color.clear);
            commands.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
            commands.SetGlobalVector(EyeId, camera.transform.position);
            commands.DrawMesh(Box(), this._renderer.localToWorldMatrix, this._renderer.sharedMaterial, 0, 0, this._block);

            // The game sets this camera's own targets around now: leave the active one as it was.
            var active = RenderTexture.active;
            Graphics.ExecuteCommandBuffer(commands);
            RenderTexture.active = active;
        }

        private void Place(Vector3 middle, float radius, Vector3 axis, Vector3 side, float reach)
        {
            var e1 = Vector3.ProjectOnPlane(side, axis);
            if (e1.sqrMagnitude < 1e-4f)
            {
                e1 = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.95f ? Vector3.up : Vector3.right);
            }

            // The side the ring's arc is on is its second direction.
            var e2 = this._ring ? e1.normalized : Vector3.Cross(axis, e1.normalized);
            e1 = this._ring ? Vector3.Cross(e2, axis) : e1.normalized;
            var box = this._renderer.transform;
            box.position = middle;
            box.rotation = Quaternion.LookRotation(axis, e1);
            box.localScale = Vector3.one * (2f * reach * radius);
            this._block.SetVector(MidId, new Vector4(middle.x, middle.y, middle.z, radius));
            this._block.SetVector(AxisId, axis);
            this._block.SetVector(E1Id, e1);
            this._block.SetVector(E2Id, e2);
            this._block.SetFloat(SeedId, 0.37f);
        }

        internal static Material SharedMaterial(bool ring)
        {
            ref var material = ref ring ? ref _ringMaterial : ref _ballMaterial;
            if (material == null)
            {
                material = new Material(PlumeShader.FireMaterial) { name = ring ? "VacuumPlumes.Ring" : "VacuumPlumes.Ball" };
                if (ring)
                {
                    material.EnableKeyword(RingKeyword);
                }
            }

            return material;
        }

        /// <summary>The settings the ring shares with the plumes: colour and Light Limit.</summary>
        public static void Match(Material plume)
        {
            if (Available)
            {
                var ring = SharedMaterial(true);
                ring.SetColor("_Color", plume.GetColor("_Color"));
                ring.SetFloat("_LightLimit", plume.GetFloat("_LightLimit"));
            }
        }

        /// <summary>A cube one metre across, round its middle.</summary>
        private static Mesh Box()
        {
            if (_box == null)
            {
                _box = new Mesh { name = "VacuumPlumes.FireBox" };
                var corners = new Vector3[8];
                for (var i = 0; i < 8; i++)
                {
                    corners[i] = new Vector3((i & 1) - 0.5f, ((i >> 1) & 1) - 0.5f, ((i >> 2) & 1) - 0.5f);
                }

                _box.vertices = corners;
                _box.triangles = new[] { 0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5 };
                _box.RecalculateBounds();
            }

            return _box;
        }

        private static RenderTexture Make(string name, int width, int height)
        {
            var texture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
            };
            texture.Create();
            return texture;
        }

        private static void Drop(ref RenderTexture texture)
        {
            if (texture != null)
            {
                texture.Release();
                Object.Destroy(texture);
                texture = null;
            }
        }
    }
}
