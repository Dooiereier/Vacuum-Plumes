namespace VacuumPlumes
{
    using System.Collections.Generic;
    using ModApi.Craft;
    using ModApi.Flight.Sim;
    using UnityEngine;

    /// <summary>
    /// The place and size of every loaded craft (not only the player's), for those inside a plume.
    /// Sizes come from the parts' own colliders: the game's CalculateBounds also counts a burning engine's
    /// exhaust, which made a craft far too long. Measured relative to the craft's root part, from the
    /// colliders' shapes and transforms, so neither turning nor the game moving its origin matters.
    /// </summary>
    public class CraftShapes
    {
        // A craft is measured whole when it is new or gains or loses parts; after that a few parts per
        // frame, over and over, for parts that move.
        private const int PartsPerFrame = 5;

        // Half the craft's length on screen: smaller ones aren't worth splitting the gas for.
        private const float FewestPixels = 2f;

        private readonly Dictionary<ICraftScript, Shape> _shapes = new Dictionary<ICraftScript, Shape>();
        private readonly List<ICraftScript> _gone = new List<ICraftScript>();
        private readonly List<PlumeCraft> _found = new List<PlumeCraft>();

        /// <summary>The craft large enough on screen in one of the cameras (the first count of them) that draw this layer.</summary>
        public List<PlumeCraft> Find(IEnumerable<ICraftNode> nodes, Camera[] cameras, int count, int layer)
        {
            this._found.Clear();
            foreach (var shape in this._shapes.Values)
            {
                shape.Seen = false;
            }

            if (nodes != null)
            {
                foreach (var node in nodes)
                {
                    var craft = node?.CraftScript;
                    if (craft == null || (craft is Object script && script == null))
                    {
                        continue;
                    }

                    var root = craft.RootPart;
                    if (root == null || (root is Object part && part == null) || root.Transform == null)
                    {
                        continue;
                    }

                    if (!this._shapes.TryGetValue(craft, out var shape))
                    {
                        this._shapes.Add(craft, shape = new Shape());
                    }

                    shape.Seen = true;
                    shape.Measure(craft, root.Transform);
                    if (!shape.Known)
                    {
                        continue;
                    }

                    var found = shape.Place(craft, root.Transform);
                    found.Pixels = Pixels(found, cameras, count, layer);
                    if (found.Pixels >= FewestPixels)
                    {
                        this._found.Add(found);
                    }
                }
            }

            this._gone.Clear();
            foreach (var pair in this._shapes)
            {
                if (!pair.Value.Seen)
                {
                    this._gone.Add(pair.Key);
                }
            }

            foreach (var craft in this._gone)
            {
                this._shapes.Remove(craft);
            }

            return this._found;
        }

        /// <summary>For the log: the size of each craft last found, and how large it is on screen.</summary>
        public string Describe()
        {
            var text = new System.Text.StringBuilder();
            foreach (var craft in this._found)
            {
                text.Append(text.Length > 0 ? ", " : string.Empty).Append($"{2f * craft.Half.magnitude:0.#} m long, {1.414f * craft.Width:0.#} m wide ({craft.Pixels:0} px)");
            }

            return text.Length > 0 ? text.ToString() : "none";
        }

        private static float Pixels(PlumeCraft craft, Camera[] cameras, int count, int layer)
        {
            var most = 0f;
            for (var i = 0; i < count; i++)
            {
                var camera = cameras[i];
                if (camera != null && (camera.cullingMask & layer) != 0 && camera.name != PlumeManager.ReflectionCamera)
                {
                    var away = Mathf.Max((craft.Middle - camera.transform.position).magnitude, 1f);
                    most = Mathf.Max(most, craft.Reach / away * camera.projectionMatrix.m11 * 0.5f * camera.pixelHeight);
                }
            }

            return most;
        }

        /// <summary>One craft's box, along its root part's axes.</summary>
        private class Shape
        {
            private Transform _root;
            private int _parts = -1;
            private int _next;
            private Vector3 _lo;
            private Vector3 _hi;
            private Vector3 _nextLo;
            private Vector3 _nextHi;

            public bool Seen { get; set; }

            public bool Known => this._hi.x >= this._lo.x;

            public void Measure(ICraftScript craft, Transform root)
            {
                var parts = craft.Data.Assembly.Parts;
                var count = PartsPerFrame;
                if (parts.Count != this._parts || root != this._root)
                {
                    this._parts = parts.Count;
                    this._root = root;
                    this.Restart();
                    count = int.MaxValue;
                }

                for (; count > 0 && this._next < parts.Count; count--, this._next++)
                {
                    var part = parts[this._next].PartScript;
                    if (part == null || (part is Object script && script == null) || part.Disconnected)
                    {
                        continue;
                    }

                    foreach (var one in part.Colliders)
                    {
                        var collider = one?.Collider;
                        if (collider != null && collider.enabled && !collider.isTrigger && collider.gameObject.activeInHierarchy)
                        {
                            this.Add(collider);
                        }
                    }
                }

                if (this._next >= parts.Count)
                {
                    this._lo = this._nextLo;
                    this._hi = this._nextHi;
                    this.Restart();
                }
            }

            public PlumeCraft Place(ICraftScript craft, Transform root)
            {
                var half = Vector3.Scale(0.5f * (this._hi - this._lo), Absolute(root.lossyScale));
                var axis = half.x >= half.y && half.x >= half.z ? 0 : (half.y >= half.z ? 1 : 2);
                var way = Vector3.zero;
                way[axis] = half[axis];
                half[axis] = 0f;
                return new PlumeCraft
                {
                    Craft = craft,
                    Middle = root.TransformPoint(0.5f * (this._lo + this._hi)),
                    Half = root.rotation * way,
                    Width = half.magnitude,
                };
            }

            private static Vector3 Absolute(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

            private void Restart()
            {
                this._next = 0;
                this._nextLo = Vector3.positiveInfinity;
                this._nextHi = Vector3.negativeInfinity;
            }

            private void Add(Collider collider)
            {
                Vector3 middle;
                Vector3 half;
                var place = collider.transform.localToWorldMatrix;
                switch (collider)
                {
                    case BoxCollider box:
                        middle = box.center;
                        half = 0.5f * box.size;
                        break;
                    case SphereCollider sphere:
                        middle = sphere.center;
                        half = Vector3.one * sphere.radius;
                        break;
                    case CapsuleCollider capsule:
                        middle = capsule.center;
                        half = Vector3.one * capsule.radius;
                        half[capsule.direction] = Mathf.Max(0.5f * capsule.height, capsule.radius);
                        break;
                    case MeshCollider mesh when mesh.sharedMesh != null:
                        middle = mesh.sharedMesh.bounds.center;
                        half = mesh.sharedMesh.bounds.extents;
                        break;
                    default:
                        // Others give only their box in the game's frame.
                        middle = collider.bounds.center;
                        half = collider.bounds.extents;
                        place = Matrix4x4.identity;
                        break;
                }

                // The box's corners as the root part sees them.
                var to = this._root.worldToLocalMatrix * place;
                for (var i = 0; i < 8; i++)
                {
                    var corner = to.MultiplyPoint3x4(middle + Vector3.Scale(half, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, ((i & 4) / 2) - 1)));
                    this._nextLo = Vector3.Min(this._nextLo, corner);
                    this._nextHi = Vector3.Max(this._nextHi, corner);
                }
            }
        }
    }
}
