namespace VacuumPlumes
{
    using System.Collections.Generic;
    using UnityEngine;
    using UnityEngine.Rendering;

    /// <summary>Which part of a view a camera draws: Juno splits it between a near and a far camera.</summary>
    public enum PlumeCamera
    {
        Whole,
        Near,
        Far,
    }

    /// <summary>
    /// Draws one plume at low resolution. Just before a camera draws, the plume's pieces are marched
    /// into a small texture (Fill); in the scene the plume's renderer then draws one box around all
    /// pieces that only shows this texture (PlumeVolume.shader's Show). The texture also holds how
    /// far away the light comes from, for the scene's own depth test at full resolution: whatever is
    /// in front of the middle of the gas hides it, with a sharp edge. One texture per
    /// plume, reused by each camera in turn: the GPU fills and shows it in order.
    /// </summary>
    public class PlumeLowRes
    {
        private static readonly int FillId = Shader.PropertyToID("_PlumeFill");
        private static readonly int EyeId = Shader.PropertyToID("_PlumeEye");
        private static readonly int ShowId = Shader.PropertyToID("_PlumeShow");
        private static readonly int EvenId = Shader.PropertyToID("_LowEven");
        private static readonly int LowId = Shader.PropertyToID("_Low");
        private static readonly int FarLowId = Shader.PropertyToID("_FarLow");
        private static readonly int SmokeColourId = Shader.PropertyToID("_SmokeColour");
        private const string EddiesKeyword = "PLUME_EDDIES";
        private const string WallKeyword = "PLUME_WALL";
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int HullOriginId = Shader.PropertyToID("_HullOrigin");
        private static readonly int HullDId = Shader.PropertyToID("_HullD");
        private static readonly int HullE1Id = Shader.PropertyToID("_HullE1");
        private static readonly int HullE2Id = Shader.PropertyToID("_HullE2");
        private static readonly int HullLoId = Shader.PropertyToID("_HullLo");
        private static readonly int HullHiId = Shader.PropertyToID("_HullHi");

        private static readonly int FrontId = Shader.PropertyToID("_Front");
        private static readonly int CraftsId = Shader.PropertyToID("_Crafts");
        private static readonly int CraftBoxId = Shader.PropertyToID("_CraftBox");
        private static readonly int CraftMidId = Shader.PropertyToID("_CraftMid");
        private static readonly int CraftAxisId = Shader.PropertyToID("_CraftAxis");

        // The shader's passes that fill both textures (light, and light in front of each craft).
        internal const int FillBothNear = 2;
        internal const int FillBothInside = 3;
        internal const int FillNear = 4;
        internal const int FillInside = 5;

        // The plume's material with the code for craft in the plume compiled in: for one craft, and for
        // more. Not the usual one, which would get slower by it. Two, as plumes with one and with more can be drawn in one frame.
        private static Material _withOne;
        private static Material _withMore;

        private readonly Vector4[] _middles = new Vector4[PlumeCraft.Most];
        private readonly Vector4[] _halves = new Vector4[PlumeCraft.Most];
        private readonly RenderTargetIdentifier[] _both = new RenderTargetIdentifier[2];
        private readonly Mesh _hull;
        private readonly CommandBuffer _commands = new CommandBuffer { name = "VacuumPlumes.LowRes" };
        private readonly MaterialPropertyBlock _show = new MaterialPropertyBlock();
        private readonly MaterialPropertyBlock _fill = new MaterialPropertyBlock();
        private readonly List<Vector3> _corners = new List<Vector3>();
        private readonly List<Vector4> _uv = new List<Vector4>();
        private readonly List<int> _triangles = new List<int>();
        private RenderTexture _low;
        private Vector3 _origin;   // distances in the texture count from here (the shader's DepthFrom)

        // Craft in the plume (Design-craft-in-plume.md): how many, the cube around them, and how much of
        // the gas is in front of the middle of each.
        private int _crafts;
        private Vector4 _craftBox;
        private RenderTexture _front;

        // What the far camera drew of this plume, for the near camera's light limit, and that camera's
        // frame, place and view: another view's light would leave its shape in the near camera's.
        private RenderTexture _farLow;
        private int _farFrame = -1;
        private Matrix4x4 _farView;
        private Vector2 _farScale;
        private bool _farEmpty;

        public PlumeLowRes()
        {
            this._hull = new Mesh { name = "VacuumPlumes.Hull" };
            this._hull.MarkDynamic();
        }

        /// <summary>Where another craft's exhaust stops the gas (PlumeMeetings), and on which side of it this plume is; null: nowhere.</summary>
        public PlumeWall Wall;
        public float WallSide;

        /// <summary>How far the light takes on the reddish colour of gas behind a burning ball, 0 to 1.</summary>
        public float Reddish;
        private static readonly Color Red = new Color(1.1f, 0.78f, 0.78f);

        /// <summary>The box around the whole plume, for its renderer.</summary>
        public Mesh Hull => this._hull;

        public void Destroy()
        {
            this._commands.Release();
            Drop(ref this._low);
            Drop(ref this._farLow);
            Drop(ref this._front);
            Object.Destroy(this._hull);
        }

        /// <summary>
        /// Once per frame, after the pieces are built: the box around them, and the renderer set to show the texture.
        /// crafts: those in the plume (at most PlumeCraft.Most). For each one more box, around the craft only,
        /// shows the gas in front of it; the last one shows the rest.
        /// </summary>
        public void BuildHull(PlumePieces pieces, Vector3 origin, Vector3 end, Renderer renderer, List<PlumeCraft> crafts, Vector4 smokeColour = default, Vector4 engine = default, float engineGone = 1f)
        {
            var d = (end - origin).normalized;
            if (d.sqrMagnitude < 0.5f)
            {
                d = Vector3.forward;
            }

            var e1 = Vector3.Cross(d, Mathf.Abs(d.y) < 0.95f ? Vector3.up : Vector3.right).normalized;
            var e2 = Vector3.Cross(d, e1);
            var lo = Vector3.positiveInfinity;
            var hi = Vector3.negativeInfinity;
            foreach (var corner in pieces.Corners)
            {
                var offset = corner - origin;
                var x = new Vector3(Vector3.Dot(offset, d), Vector3.Dot(offset, e1), Vector3.Dot(offset, e2));
                lo = Vector3.Min(lo, x);
                hi = Vector3.Max(hi, x);
            }

            this._corners.Clear();
            this._uv.Clear();
            this._triangles.Clear();
            this.SetCrafts(crafts);
            renderer.sharedMaterial = this._crafts > 0 ? WithCraft(PlumeShader.Material, this._crafts > 1) : PlumeShader.Material;

            // Furthest first: smoke hides what is behind it.
            PlumePieces.AddBox(this._corners, this._uv, this._triangles, origin, d, e1, e2, lo, hi, this._crafts);
            var side = Vector3.one * this._craftBox.w;
            for (var layer = this._crafts - 1; layer >= 0; layer--)
            {
                PlumePieces.AddBox(this._corners, this._uv, this._triangles, this._craftBox, Vector3.right, Vector3.up, Vector3.forward, -side, side, layer);
            }

            this._hull.Clear();
            this._hull.SetVertices(this._corners);
            this._hull.SetUVs(0, this._uv);
            this._hull.SetTriangles(this._triangles, 0, true);

            this._show.Clear();
            this._show.SetTexture(PlumePieces.TableId, pieces.Table);
            this._show.SetFloat(ShowId, 1f);
            this._show.SetFloat(EvenId, pieces.Eddies.Drawn ? 1f : 0f);
            this._show.SetVector(SmokeColourId, smokeColour);
            if (this.Reddish > 0f)
            {
                this._show.SetColor(ColorId, renderer.sharedMaterial.GetColor(ColorId) * Color.Lerp(Color.white, Red, this.Reddish));
            }

            this._show.SetVector(PlumePieces.EngineId, engine);
            this._show.SetFloat(PlumePieces.EngineGoneId, engineGone);
            this._origin = origin;
            this._show.SetVector(HullOriginId, origin);
            this._show.SetVector(HullDId, d);
            this._show.SetVector(HullE1Id, e1);
            this._show.SetVector(HullE2Id, e2);
            this._show.SetVector(HullLoId, lo);
            this._show.SetVector(HullHiId, hi);
            if (this._low != null)
            {
                this._show.SetTexture(LowId, this._low);
                this._show.SetTexture(FarLowId, this._farLow);
            }

            this.Pass(this._show);
            if (this._front != null)
            {
                this._show.SetTexture(FrontId, this._front);
            }

            renderer.SetPropertyBlock(this._show);
        }

        internal static Material WithCraft(Material material, bool more)
        {
            ref var with = ref more ? ref _withMore : ref _withOne;
            if (with == null || with.shader != material.shader)
            {
                with = new Material(material) { name = more ? "VacuumPlumes.WithCrafts" : "VacuumPlumes.WithCraft" };
            }

            with.CopyPropertiesFromMaterial(material);
            with.EnableKeyword("PLUME_CRAFT");
            if (!more)
            {
                with.EnableKeyword("PLUME_ONE");
            }

            return with;
        }

        private void SetCrafts(List<PlumeCraft> crafts)
        {
            this._crafts = crafts != null ? Mathf.Min(crafts.Count, PlumeCraft.Most) : 0;
            this._craftBox = Vector4.zero;
            for (var i = 0; i < PlumeCraft.Most; i++)
            {
                this._middles[i] = i < this._crafts ? new Vector4(crafts[i].Middle.x, crafts[i].Middle.y, crafts[i].Middle.z, crafts[i].Width) : Vector4.zero;
                this._halves[i] = i < this._crafts ? (Vector4)crafts[i].Half : Vector4.zero;
            }

            if (this._crafts == 0)
            {
                return;
            }

            // A little larger than the shader's own reach around a craft (ByCraft, 1.05).
            var bounds = new Bounds(crafts[0].Middle, Vector3.zero);
            for (var i = 0; i < this._crafts; i++)
            {
                bounds.Encapsulate(new Bounds(crafts[i].Middle, Vector3.one * (2.12f * crafts[i].Reach)));
            }

            var middle = bounds.center;
            this._craftBox = new Vector4(middle.x, middle.y, middle.z, Mathf.Max(bounds.extents.x, bounds.extents.y, bounds.extents.z));
        }

        private void Pass(MaterialPropertyBlock block)
        {
            if (this._crafts > 0)
            {
                block.SetFloat(CraftsId, this._crafts);
                block.SetVector(CraftBoxId, this._craftBox);
                block.SetVectorArray(CraftMidId, this._middles);
                block.SetVectorArray(CraftAxisId, this._halves);
            }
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

        // With a depth buffer although nothing is hidden here: the shader writes depth (for the
        // scene), and Metal draws nothing with such a shader into a target without one.
        private static RenderTexture Make(string name, int width, int height, int depth)
        {
            var texture = new RenderTexture(width, height, depth, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
            };
            texture.Create();
            return texture;
        }

        /// <summary>
        /// Right before a camera draws: marches the plume into the small texture as this camera sees
        /// it (its stretch of view depth is already set). Only its position, direction and field of
        /// view matter: the shader doesn't clip at the near and far planes. part: which of the game's
        /// two cameras it is, as the near one takes the far one's light into account.
        /// </summary>
        public void Fill(Camera camera, Mesh pieces, PlumePieces table, Material material, Renderer renderer, int divide, float fine, PlumeCamera part = PlumeCamera.Whole)
        {
            var width = Mathf.Max(1, (camera.pixelWidth + divide - 1) / divide);
            var height = Mathf.Max(1, (camera.pixelHeight + divide - 1) / divide);
            if (this._low == null || this._low.width != width || this._low.height != height || !this._low.IsCreated() || !this._farLow.IsCreated())
            {
                Drop(ref this._low);
                Drop(ref this._farLow);
                this._low = Make("VacuumPlumes.Low", width, height, 16);
                this._farLow = Make("VacuumPlumes.FarLow", width, height, 0);
                this._farFrame = -1;
                this._farEmpty = false;
                this._show.SetTexture(LowId, this._low);
                this._show.SetTexture(FarLowId, this._farLow);
                renderer.SetPropertyBlock(this._show);
            }

            var both = this._crafts > 0;
            if (both && (this._front == null || this._front.width != width || this._front.height != height || !this._front.IsCreated()))
            {
                Drop(ref this._front);
                this._front = Make("VacuumPlumes.Front", width, height, 0);
                this._show.SetTexture(FrontId, this._front);
                renderer.SetPropertyBlock(this._show);
            }

            this._fill.Clear();
            this.Pass(this._fill);
            this._fill.SetTexture(PlumePieces.TableId, table.Table);
            table.Eddies.Set(this._fill);
            this.Wall?.Set(this._fill, this.WallSide);
            this._fill.SetFloat(ShowId, 0f);
            this._fill.SetVector(HullOriginId, this._origin);

            var projection = camera.projectionMatrix;
            var commands = this._commands;
            commands.Clear();
            if (both)
            {
                this._both[0] = this._low;
                this._both[1] = this._front;
                commands.SetRenderTarget(this._both, this._low);
            }
            else
            {
                commands.SetRenderTarget(this._low);
            }

            commands.ClearRenderTarget(true, true, Color.clear);
            commands.SetViewProjectionMatrices(camera.worldToCameraMatrix, projection);
            commands.SetGlobalVector(FillId, new Vector4(width, height, projection.m11, fine));
            commands.SetGlobalVector(EyeId, camera.transform.position);
            if (table.Eddies.Drawn)
            {
                commands.EnableShaderKeyword(EddiesKeyword);
            }

            if (this.Wall != null)
            {
                commands.EnableShaderKeyword(WallKeyword);
            }

            commands.DrawMesh(pieces, renderer.localToWorldMatrix, material, 0, both ? FillBothNear : FillNear, this._fill);
            commands.DrawMesh(pieces, renderer.localToWorldMatrix, material, 0, both ? FillBothInside : FillInside, this._fill);
            commands.DisableShaderKeyword(EddiesKeyword);
            commands.DisableShaderKeyword(WallKeyword);
            commands.SetGlobalVector(FillId, Vector4.zero);

            // The far camera draws first: keep its light. Without it (from this frame and this view)
            // the near camera counts none.
            var scale = new Vector2(projection.m00, projection.m11);
            if (part == PlumeCamera.Far)
            {
                commands.Blit(this._low, this._farLow);
                this._farFrame = Time.frameCount;
                this._farView = camera.worldToCameraMatrix;
                this._farScale = scale;
                this._farEmpty = false;
            }
            else if (part == PlumeCamera.Near && !this._farEmpty
                && (this._farFrame != Time.frameCount || (scale - this._farScale).sqrMagnitude > 1e-6f || !SameView(this._farView, camera.worldToCameraMatrix)))
            {
                commands.SetRenderTarget(this._farLow);
                commands.ClearRenderTarget(false, true, Color.clear);
                this._farEmpty = true;
            }

            // The game sets this camera's own targets around now: leave the active one as it was.
            var active = RenderTexture.active;
            Graphics.ExecuteCommandBuffer(commands);
            RenderTexture.active = active;
        }

        private static bool SameView(Matrix4x4 a, Matrix4x4 b)
        {
            var turned = (a.GetColumn(0) - b.GetColumn(0)).sqrMagnitude + (a.GetColumn(1) - b.GetColumn(1)).sqrMagnitude;
            return turned < 1e-6f && (a.GetColumn(3) - b.GetColumn(3)).sqrMagnitude < 1f;
        }
    }
}
