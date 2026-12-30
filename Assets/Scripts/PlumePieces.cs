namespace VacuumPlumes
{
    using System.Collections.Generic;
    using UnityEngine;

    /// <summary>
    /// Draws one plume's ring chain as a few pieces (Preview/march_preview.py is the reference):
    /// the chain is split where it bends (a turn during a burn, a fold when flying into its own
    /// exhaust), and each piece becomes one box in the mesh and six rows in a small float texture:
    /// its rings (centre, radius, direction, light, age, release time, roughness, how fast it widens),
    /// a table from distance along the piece to ring index (log grid, fine at the nozzle), and its
    /// constants, the rings' lobes, and their wisps and softness. The shader marches each pixel once per piece, in steps sized to the plume's local
    /// width: a few tens of samples per pixel however many rings there are.
    /// </summary>
    public class PlumePieces
    {
        public const int MaxPieces = 12;
        public const int Width = 256;
        public const int RowsPerPiece = 8;
        public const int IndexSize = 64;
        private const float CloudFine = 0.5f;

        /// <summary>A new piece where the chain turns more than ~25° from the piece's chord.</summary>
        private const float SplitCos = 0.9f;
        private const float CloudCos = 0.93f;

        /// <summary>The gas reaches at most this many radii from the axis (shell, lumps, and the shell widened to a sample step); PlumeVolume.shader's REACH.</summary>
        private const float Reach = 2.2f;

        public static readonly int TableId = Shader.PropertyToID("_Table");

        /// <summary>Fewer samples than this lose the start of the plume.</summary>
        private const float MinSteps = 16f;

        private static readonly int SmokeColourId = Shader.PropertyToID("_SmokeColour");

        /// <summary>Close View: where the engines are (w: how far around it they sit), and how far the plume no longer has any.</summary>
        public static readonly int EngineId = Shader.PropertyToID("_Engine");
        public static readonly int EngineGoneId = Shader.PropertyToID("_EngineGone");

        private readonly Texture2D _texture;
        private readonly Color[] _pixels = new Color[Width * MaxPieces * RowsPerPiece];
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
        private readonly List<int> _starts = new List<int>();
        private readonly List<int> _ends = new List<int>();
        private readonly List<Vector3> _vertices = new List<Vector3>();
        private readonly List<Vector4> _uv = new List<Vector4>();
        private readonly List<int> _triangles = new List<int>();
        private readonly float[] _s = new float[Width];
        private readonly Vector3[] _tangents = new Vector3[Width];
        private readonly float[] _slopes = new float[Width];
        private float _phase;

        /// <summary>Where the turbulence of exhaust blown back is.</summary>
        public readonly PlumeEddies Eddies = new PlumeEddies();

        /// <summary>How long a wisp is (s of exhaust, PlumeVolume.shader's WISP_RATE), and the age by which the wisps are weakest.</summary>
        private const float WispSeconds = 0.4f;
        private const float WispFade = 4f;

        public PlumePieces()
        {
            this._texture = new Texture2D(Width, MaxPieces * RowsPerPiece, TextureFormat.RGBAFloat, false, true)
            {
                name = "VacuumPlumes.Table",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
        }

        public int PieceCount { get; private set; }

        /// <summary>The rings and constants the shader reads.</summary>
        public Texture2D Table => this._texture;

        /// <summary>The corners of every piece's box, as last built.</summary>
        public List<Vector3> Corners => this._vertices;

        public void Destroy()
        {
            if (this._texture != null)
            {
                Object.Destroy(this._texture);
            }
        }

        /// <summary>Fills the mesh and the table from the chain (rings with DrawRadius and DrawLight set); false if nothing to draw.</summary>
        public bool Build(List<PlumeRing> chain, Mesh mesh, Renderer renderer, float domeCurve, float totalSteps, Vector4 smokeColour = default, Vector4 engine = default, float engineGone = 1f)
        {
            this.Split(chain);
            this.PieceCount = this._starts.Count;
            this._vertices.Clear();
            this._uv.Clear();
            this._triangles.Clear();
            if (this.PieceCount == 0)
            {
                return false;
            }

            // Every piece gets the full number: a pixel stops once it is through the gas, so it costs
            // little, while dividing it (each earlier burn is a piece too) left too few for the way in
            // from the camera and the small bright start: a blunt tip, bubbles and false glow there,
            // changing with the zoom.
            var steps = Mathf.Max(MinSteps, Mathf.Round(totalSteps));
            Vector3 previousEndTangent = Vector3.zero;
            Vector3 previousD = Vector3.zero;
            for (var p = 0; p < this.PieceCount; p++)
            {
                var start = this._starts[p];
                var end = this._ends[p];
                var row = p * RowsPerPiece;
                var startTangent = this.WritePiece(chain, start, end, row, domeCurve, steps, p, out var lo, out var hi, out var origin, out var d, out var e1, out var e2);

                // The joints: the plane through the shared ring halfway between the two pieces'
                // directions, written into both pieces, so space is divided between them exactly.
                // At a fold (more than 90°: retrograde, the gas swept back around the craft) there
                // is no plane between them: each keeps its own gas, cut by its gas coordinate.
                // (Both the pieces' own directions and the directions at the shared ring: at a fold
                // that ring can still be on its way out, so its direction alone doesn't show it.)
                if (p > 0 && this._ends[p - 1] == start && Vector3.Dot(previousEndTangent, startTangent) > 0f && Vector3.Dot(previousD, d) > 0f)
                {
                    var plane = (previousEndTangent + startTangent).normalized;
                    var previousRow = (p - 1) * RowsPerPiece;
                    this.SetPlane(row, IndexSize + 6, IndexSize + 4, plane);
                    this.SetPlane(previousRow, IndexSize + 7, IndexSize + 5, plane);
                }

                previousEndTangent = this._tangents[Mathf.Min(end - start, Width - 1)];
                previousD = d;
                AddBox(this._vertices, this._uv, this._triangles, origin, d, e1, e2, lo, hi, row);
            }

            this._texture.SetPixels(this._pixels);
            this._texture.Apply(false, false);

            mesh.Clear();
            mesh.SetVertices(this._vertices);
            mesh.SetUVs(0, this._uv);
            mesh.SetTriangles(this._triangles, 0, true);
            this._block.Clear();
            this._block.SetTexture(TableId, this._texture);
            this._block.SetVector(SmokeColourId, smokeColour);
            this._block.SetVector(EngineId, engine);
            this._block.SetFloat(EngineGoneId, engineGone);
            renderer.SetPropertyBlock(this._block);
            return true;
        }

        /// <summary>
        /// Splits where the chain turns away from the piece's chord. The turn is measured over
        /// stretches at least a tenth of the plume's radius long: jitter much smaller than the plume's
        /// width is no bend, but a gradual turn over many closely spaced rings still is. The split
        /// ring is shared. A piece also ends where the table is full.
        /// </summary>
        private void Split(List<PlumeRing> chain)
        {
            this._starts.Clear();
            this._ends.Clear();
            if (chain.Count < 2)
            {
                return;
            }

            var start = 0;
            var anchor = 0;
            var ahead = Vector3.zero;
            for (var i = 1; i < chain.Count && this._starts.Count < MaxPieces - 1; i++)
            {
                // Another burn: a plume of its own, no ring shared, no joint.
                if (chain[i].Burn != chain[i - 1].Burn)
                {
                    this.AddPiece(start, i - 1);
                    start = i;
                    anchor = i;
                    continue;
                }

                if (i - start >= Width - 1)
                {
                    this.AddPiece(start, i - 1);
                    start = i - 1;
                    anchor = i - 1;
                    continue;
                }

                if (chain[i].Joint > 0)
                {
                    if (chain[i].Joint == 2)
                    {
                        this.AddPiece(start, i);
                        start = i;
                    }

                    anchor = i;
                    continue;
                }

                var stretch = chain[i].Position - chain[anchor].Position;
                if (stretch.magnitude < Mathf.Max(0.1f * chain[anchor].DrawRadius, 1f))
                {
                    continue;
                }

                var chord = chain[anchor].Position - chain[start].Position;
                var bent = anchor - start >= 1 && chord.sqrMagnitude > 1e-6f && Vector3.Dot(chord.normalized, stretch.normalized) < SplitCos;

                // A wide cloud that bends slowly takes its chord along: against its first direction too, or it stays one piece whose front
                // lies far off its own line, which showed as a hard cone there.
                if (anchor == start)
                {
                    ahead = stretch.normalized;
                }
                else if (chain[start].Blown > 0f && Vector3.Dot(ahead, stretch.normalized) < CloudCos)
                {
                    bent = true;
                }

                if (bent)
                {
                    this.AddPiece(start, anchor);
                    start = anchor;
                    ahead = stretch.normalized;
                }

                anchor = i;
            }

            this.AddPiece(start, Mathf.Min(chain.Count - 1, start + Width - 1));
        }

        private void AddPiece(int start, int end)
        {
            if (end > start)
            {
                this._starts.Add(start);
                this._ends.Add(end);
            }
        }

        /// <summary>Writes one piece's six rows; returns the direction at its first ring.</summary>
        private Vector3 WritePiece(List<PlumeRing> chain, int start, int end, int row, float domeCurve, float steps, int number,
            out Vector3 lo, out Vector3 hi, out Vector3 origin, out Vector3 d, out Vector3 e1, out Vector3 e2)
        {
            var n = end - start + 1;
            origin = chain[start].Position;
            d = (chain[end].Position - origin).normalized;
            if (d.sqrMagnitude < 0.5f)
            {
                d = Vector3.forward;
            }

            // Direction at each ring, distance along the piece (forced increasing), how fast it widens.
            for (var i = 0; i < n; i++)
            {
                var a = chain[start + Mathf.Max(i - 1, 0)].Position;
                var b = chain[start + Mathf.Min(i + 1, n - 1)].Position;
                var t = (b - a).normalized;
                this._tangents[i] = t.sqrMagnitude > 0.5f ? t : d;
                this._s[i] = Vector3.Dot(chain[start + i].Position - origin, d);
                if (i > 0)
                {
                    this._s[i] = Mathf.Max(this._s[i], this._s[i - 1] + 1e-3f);
                }
            }

            for (var i = 0; i < n; i++)
            {
                var a = Mathf.Max(i - 1, 0);
                var b = Mathf.Min(i + 1, n - 1);
                this._slopes[i] = Mathf.Max((chain[start + b].DrawRadius - chain[start + a].DrawRadius) / Mathf.Max(this._s[b] - this._s[a], 1e-3f), 0f);
            }

            // At least as fast as within the next few rings, so the empty-space skip never overshoots.
            var side = chain[start].Side;
            e1 = Vector3.Cross(d, Mathf.Abs(Vector3.Dot(d, side)) < 0.95f ? side : Vector3.up).normalized;
            e2 = Vector3.Cross(d, e1);
            var sagMax = 0f;
            var min1 = float.MaxValue;
            var max1 = float.MinValue;
            var min2 = float.MaxValue;
            var max2 = float.MinValue;
            for (var i = 0; i < n; i++)
            {
                var ring = chain[start + i];
                var radius = Mathf.Max(ring.DrawRadius, 0.3f);
                var slope = this._slopes[i];
                for (var k = i + 1; k < Mathf.Min(i + 4, n); k++)
                {
                    slope = Mathf.Max(slope, this._slopes[k]);
                }

                var tangent = this._tangents[i];
                this.Set(i, row, new Color(ring.Position.x, ring.Position.y, ring.Position.z, radius));
                this.Set(i, row + 1, new Color(tangent.x, tangent.y, tangent.z, Mathf.Max(ring.DrawLight, 0f)));
                this.Set(i, row + 2, new Color(ring.Age, ring.ReleaseTime, ring.Mixed > 0f ? -ring.Mixed : ring.Roughness, slope));

                // How far the craft has rolled since this gas left, from the piece's own side direction.
                var turned = Mathf.Deg2Rad * Vector3.SignedAngle(Vector3.ProjectOnPlane(side, tangent), Vector3.ProjectOnPlane(ring.Side, tangent), tangent);
                this.Set(i, row + 7, new Color(ring.Churn.x, ring.Churn.y, ring.Churn.z, ring.SunShare));
                this.Set(i, row + 6, new Color(ring.CoreRadius, ring.Jelly, ring.Beam * (1f - ring.Soft), Mathf.Max(ring.Fading, ring.Soft)));
                this.Set(i, row + 5, new Color(Mathf.Cos(turned), Mathf.Sin(turned), this.WispsAt(chain, start, i, n, radius), ring.Softness));

                // The lobes' angle × number, without jumps of a whole turn between neighbouring rings.
                var phase = -((ring.LobeCount * turned) + ring.LobePhase);
                if (i > 0 && chain[start + i - 1].LobeCount == ring.LobeCount)
                {
                    phase += 2f * Mathf.PI * Mathf.Round((this._phase - phase) / (2f * Mathf.PI));
                }

                this._phase = phase;
                this.Set(i, row + 4, new Color(ring.Bulge, ring.Contrast, ring.LobeCount, phase));

                sagMax = Mathf.Max(sagMax, Sag(radius, radius, domeCurve));
                var offset = ring.Position - origin;
                var x = Vector3.Dot(offset, e1);
                var y = Vector3.Dot(offset, e2);
                var reach = (Reach * radius) + 1f;
                min1 = Mathf.Min(min1, x - reach);
                max1 = Mathf.Max(max1, x + reach);
                min2 = Mathf.Min(min2, y - reach);
                max2 = Mathf.Max(max2, y + reach);
            }

            // Index table: distance along the piece -> ring index and smoke there, on a log grid (fine at the nozzle).
            var span = this._s[n - 1];
            // Finest at the nozzle, which has rings ahead of it with the jellyfish shape.
            var first = 0;
            while (first < n - 2 && chain[start + first].Ahead)
            {
                first++;
            }

            var from = this._s[first];

            // Finer at a blown-back cloud's front: at 4, two or three entries for all of its rounded nose, which showed as a dent in it.
            var fine = first > 0 && chain[start].Blown > 0f ? CloudFine : 4f;
            var s0 = Mathf.Max((first > 0 ? chain[start + first].CoreRadius : chain[start].DrawRadius) * fine, 2f);
            var low = -Mathf.Log(1f + (from / s0));
            var high = Mathf.Log(1f + ((span - from) / s0));
            var ringIndex = 0;
            for (var g = 0; g < IndexSize; g++)
            {
                var x = (float)g / (IndexSize - 1);
                var place = Mathf.Lerp(low, high, x);
                var s = from + (Mathf.Sign(place) * s0 * (Mathf.Exp(Mathf.Abs(place)) - 1f));
                while (ringIndex < n - 2 && this._s[ringIndex + 1] < s)
                {
                    ringIndex++;
                }

                var f = Mathf.Clamp01((s - this._s[ringIndex]) / Mathf.Max(this._s[ringIndex + 1] - this._s[ringIndex], 1e-6f));
                var smoke = Mathf.Lerp(chain[start + ringIndex].DrawSmoke, chain[start + ringIndex + 1].DrawSmoke, f);

                // For the lobes: how fast the radius and the dents change here, from one ring interval to the next without steps.
                var middle = ringIndex + (f < 0.5f ? 0 : 1);
                var share = f < 0.5f ? 0.5f + f : f - 0.5f;
                var wider = Mathf.Lerp(this.Rate(chain, start, middle - 1, n, false), this.Rate(chain, start, middle, n, false), share);
                var deeper = Mathf.Lerp(this.Rate(chain, start, middle - 1, n, true), this.Rate(chain, start, middle, n, true), share);
                this.Set(g, row + 3, new Color(ringIndex + f, Mathf.Max(smoke, 0f), wider, deeper));
            }

            // Ahead of the first ring the table gives the first ring, so gas reaches at most its
            // own dome lag ahead of it (the shader skips the space before that).
            var firstRadius = Mathf.Max(chain[start].DrawRadius, 0.3f);
            var sagFirst = Sag(firstRadius, firstRadius, domeCurve) / Mathf.Max(Vector3.Dot(this._tangents[0], d), 0.3f);
            var lastRadius = Mathf.Max(chain[end].DrawRadius, 0.3f);
            lo = new Vector3(-Mathf.Max(sagMax, sagFirst), min1, min2);
            hi = new Vector3(span + (0.6f * lastRadius), max1, max2);

            // Constants after the index table (PlumeVolume.shader reads the same texels).
            var c = IndexSize;
            this.Set(c + 0, row + 3, new Color(origin.x, origin.y, origin.z, span));
            this.Set(c + 1, row + 3, new Color(d.x, d.y, d.z, s0));
            this.Set(c + 2, row + 3, new Color(e1.x, e1.y, e1.z, sagFirst));
            this.Set(c + 3, row + 3, new Color(e2.x, e2.y, e2.z, n));
            this.Set(c + 4, row + 3, new Color(lo.x, lo.y, lo.z, 0f));          // a: has a joint plane at its start
            this.Set(c + 5, row + 3, new Color(hi.x, hi.y, hi.z, 0f));          // a: has a joint plane at its end
            this.Set(c + 6, row + 3, new Color(0f, 0f, 0f, steps));             // start plane, steps
            this.Set(c + 7, row + 3, new Color(0f, 0f, 0f, steps));             // end plane, steps
            this.Set(c + 9, row + 3, new Color(from, low, 1f / Mathf.Max(high - low, 1e-6f), 0f));
            this.Set(c + 8, row + 3, new Color(side.x, side.y, side.z, Fraction((number + 1) * 0.6180339887f)));

            return this._tangents[0];
        }

        /// <summary>Change per metre of the radius, or of the dents' depth, between ring i and the next.</summary>
        private float Rate(List<PlumeRing> chain, int start, int i, int n, bool dents)
        {
            i = Mathf.Clamp(i, 0, n - 2);
            var a = chain[start + i];
            var b = chain[start + i + 1];
            var change = dents ? b.Bulge - a.Bulge : b.DrawRadius - a.DrawRadius;
            return change / Mathf.Max(this._s[i + 1] - this._s[i], 1e-3f);
        }

        /// <summary>
        /// How strong the wisps are at a ring: less as the gas ages, and none where it has slowed so
        /// much that the strands, a fixed time long, would lie across the plume like slices.
        /// </summary>
        private float WispsAt(List<PlumeRing> chain, int start, int i, int n, float radius)
        {
            var a = Mathf.Max(i - 1, 0);
            var b = Mathf.Min(i + 1, n - 1);
            var between = Mathf.Abs(chain[start + a].ReleaseTime - chain[start + b].ReleaseTime);
            var length = WispSeconds * (this._s[b] - this._s[a]) / Mathf.Max(between, 1e-3f);
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.2f * radius, 2.6f * radius, length))
                * Mathf.Lerp(1f, 0.4f, Mathf.SmoothStep(0f, 1f, chain[start + i].Age / WispFade));
        }

        private static float Fraction(float x) => x - Mathf.Floor(x);

        /// <summary>How far gas at distance r from the axis lags behind its ring (the shader's Sag).</summary>
        private static float Sag(float r, float radius, float domeCurve)
        {
            if (domeCurve <= 0f)
            {
                return 0f;
            }

            var dome = domeCurve * radius;
            var rr = Mathf.Min(r, radius);
            return dome - Mathf.Sqrt(Mathf.Max((dome * dome) - (rr * rr), 0f));
        }

        private void Set(int x, int y, Color colour)
        {
            this._pixels[x + (y * Width)] = colour;
        }

        /// <summary>Writes a joint plane into a piece's constants (keeping the texel's alpha) and flags it.</summary>
        private void SetPlane(int row, int planeTexel, int flagTexel, Vector3 plane)
        {
            var at = planeTexel + ((row + 3) * Width);
            this._pixels[at] = new Color(plane.x, plane.y, plane.z, this._pixels[at].a);
            this._pixels[flagTexel + ((row + 3) * Width)].a = 1f;
        }

        /// <summary>Adds a box (two outward triangles per face) to a mesh's lists; row: the piece's first table row.</summary>
        public static void AddBox(List<Vector3> vertices, List<Vector4> uv, List<int> triangles, Vector3 origin, Vector3 d, Vector3 e1, Vector3 e2, Vector3 lo, Vector3 hi, int row)
        {
            var first = vertices.Count;
            var centre = origin + (d * ((lo.x + hi.x) * 0.5f)) + (e1 * ((lo.y + hi.y) * 0.5f)) + (e2 * ((lo.z + hi.z) * 0.5f));
            for (var corner = 0; corner < 8; corner++)
            {
                var x = (corner & 4) == 0 ? lo.x : hi.x;
                var y = (corner & 1) == 0 ? lo.y : hi.y;
                var z = (corner & 2) == 0 ? lo.z : hi.z;
                vertices.Add(origin + (d * x) + (e1 * y) + (e2 * z));
                uv.Add(new Vector4(row, 0f, 0f, 0f));
            }

            AddFace(vertices, triangles, first, 0, 1, 3, 2, centre);
            AddFace(vertices, triangles, first, 4, 5, 7, 6, centre);
            AddFace(vertices, triangles, first, 0, 1, 5, 4, centre);
            AddFace(vertices, triangles, first, 2, 3, 7, 6, centre);
            AddFace(vertices, triangles, first, 0, 2, 6, 4, centre);
            AddFace(vertices, triangles, first, 1, 3, 7, 5, centre);
        }

        private static void AddFace(List<Vector3> vertices, List<int> triangles, int first, int c0, int c1, int c2, int c3, Vector3 centre)
        {
            int v0 = first + c0, v1 = first + c1, v2 = first + c2, v3 = first + c3;
            var p0 = vertices[v0];
            var normal = Vector3.Cross(vertices[v1] - p0, vertices[v2] - p0);
            var faceCentre = (p0 + vertices[v2]) * 0.5f;
            if (Vector3.Dot(normal, faceCentre - centre) < 0f)
            {
                (v1, v3) = (v3, v1);
            }

            triangles.Add(v0);
            triangles.Add(v1);
            triangles.Add(v2);
            triangles.Add(v0);
            triangles.Add(v2);
            triangles.Add(v3);
        }
    }
}
