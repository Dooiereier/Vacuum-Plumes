namespace VacuumPlumes
{
    using System.Collections.Generic;
    using System.Linq;
    using Assets.Scripts;
    using Assets.Scripts.Craft.Parts.Modifiers.Propulsion;
    using ModApi.Craft;
    using ModApi.Craft.Parts;
    using ModApi.Craft.Parts.Modifiers.Propulsion;
    using ModApi.Flight.GameView;
    using ModApi.Flight.Sim;
    using ModApi.Scenes.Events;
    using UnityEngine;

    /// <summary>
    /// Keeps a plume for every group of engine nozzles of the player's craft (PlumeGrouping). Lives in the flight scene only
    /// (made on its load, destroyed with it). Purely visual: it reads the craft and changes nothing.
    ///
    /// Unity's Update and Camera.onPreCull rather than Juno's game loop on purpose (as the game's
    /// own SmokeTrailScript does): rings move with game time (Time.deltaTime, 0 while paused) in
    /// Update, and the meshes are rebuilt before the first camera draws, after the game has moved
    /// the craft and recentred the frame, in every rendered frame (also while paused, when the
    /// camera still moves), so the plume stays on its nozzle.
    /// </summary>
    public class PlumeManager : MonoBehaviour
    {
        private const float SweepInterval = 0.5f;
        private const float ReportInterval = 5f;

        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int CoreBrightnessId = Shader.PropertyToID("_CoreBrightness");

        private static readonly int CoreTimeId = Shader.PropertyToID("_CoreTime");

        private static readonly int CloseViewId = Shader.PropertyToID("_CloseView");
        private static readonly int LightLimitId = Shader.PropertyToID("_LightLimit");

        private static readonly int NozzlePointId = Shader.PropertyToID("_NozzlePoint");
        private static readonly int CoreWidthId = Shader.PropertyToID("_CoreWidth");
        private static readonly int ShellBrightnessId = Shader.PropertyToID("_ShellBrightness");

        private static readonly int WispsId = Shader.PropertyToID("_Wisps");
        private static readonly int StreakCountId = Shader.PropertyToID("_StreakCount");

        private static readonly int StreakStrengthId = Shader.PropertyToID("_StreakStrength");
        private static readonly int SoftEdgeId = Shader.PropertyToID("_SoftEdge");
        private static readonly int ShellThicknessId = Shader.PropertyToID("_ShellThickness");
        private static readonly int InnerGasId = Shader.PropertyToID("_InnerGas");
        private static readonly int DomeCurveId = Shader.PropertyToID("_DomeCurve");

        private readonly List<EnginePlume> _plumes = new List<EnginePlume>();
        private PlumeMeetings _meetings;
        private IGameView _view;
        /// <summary>Game time since the scene started, wrapped so ring release times stay precise as floats (the noise repeats at the wrap).</summary>
        private double _now;
        private const double NowWrap = 1000.0 / 0.35;
        private int _builtFrame = -1;
        private float _nextSweep;
        private float _nextReport;
        private string _reportedPlanet;
        private bool _reportedCameras;
        private float _frameTimes;
        private int _frames;
        private int _seed = 1;
        private bool _failed;
        private bool _reportedSunFailure;
        private PlumeFrame _lastFrame;

        public static void Initialize()
        {
            Game.Instance.SceneManager.SceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(object sender, SceneEventArgs e)
        {
            if (Game.InFlightScene && PlumeShader.Material != null)
            {
                new GameObject("VacuumPlumes.Manager").AddComponent<PlumeManager>();
            }
        }

        private void OnEnable()
        {
            Camera.onPreCull += this.OnPreCullCamera;
            Camera.onPreRender += this.OnPreRenderCamera;
            Camera.onPostRender += PlumeWarmUp.AfterCamera;
        }

        private void OnDisable()
        {
            Camera.onPreCull -= this.OnPreCullCamera;
            Camera.onPreRender -= this.OnPreRenderCamera;
            Camera.onPostRender -= PlumeWarmUp.AfterCamera;
            PlumeWarmUp.Clear();
        }

        private void OnDestroy()
        {
            if (this._view != null)
            {
                this._view.ReferenceFrameRecentered -= this.OnRecentered;
                this._view = null;
            }

            this.Clear();
        }

        private void Update()
        {
            this._frameTimes += Time.unscaledDeltaTime;
            this._frames++;
            if (this._failed)
            {
                return;
            }

            try
            {
                if (Time.unscaledTime >= this._nextSweep)
                {
                    this._nextSweep = Time.unscaledTime + SweepInterval;
                    this.Sweep();
                }

                this.Step();
                this.DumpWhenPaused();
            }
            catch (System.Exception e)
            {
                PlumeLog.Error($"Plumes failed and are off for this flight: {e}");
                this._failed = true;
                this.Clear();
            }
        }

        /// <summary>
        /// Builds the meshes once per frame, just before the first camera draws: after every
        /// LateUpdate, including the game's own (GameViewScript.LateUpdate can recentre the frame),
        /// so the plume sits on the nozzle where it is drawn.
        /// </summary>
        private void OnPreCullCamera(Camera camera)
        {
            this.ReportCamera(camera);
            if (!this._failed && this._plumes.Count > 0 && camera.name != ReflectionCamera && (camera.cullingMask & (1 << this._plumes[0].Renderer.gameObject.layer)) != 0)
            {
                PlumeWarmUp.BeforeCamera(camera);
            }

            if (this._failed || Time.frameCount == this._builtFrame)
            {
                return;
            }

            this._builtFrame = Time.frameCount;
            this.SetCameraSplit();

            try
            {
                var visible = !ModApi.Flight.MapView.MapViewManagers.IsMapViewActive;
                var crafts = visible ? this.FindCrafts() : null;
                this._clouds.Clear();
                foreach (var plume in this._plumes)
                {
                    plume.FindClouds(this._clouds);
                }

                foreach (var plume in this._plumes)
                {
                    var nozzles = plume.Group.Nozzles;
                    plume.BuildMesh(visible, (float)this._now, crafts, nozzles.Count > 0 ? nozzles[0].Craft : null, this._clouds);
                }

                this._meetings?.Build(visible);
            }
            catch (System.Exception e)
            {
                PlumeLog.Error($"Plumes failed and are off for this flight: {e}");
                this._failed = true;
                this.Clear();
            }
        }

        private readonly List<PlumeCloud> _clouds = new List<PlumeCloud>();
        private readonly CraftShapes _shapes = new CraftShapes();
        private bool _shapesFailed;

        /// <summary>Every craft around, for those inside a plume (Craft in Plume). Without them the plumes are drawn as before.</summary>
        private List<PlumeCraft> FindCrafts()
        {
            var settings = ModSettings.Instance;
            if (this._shapesFailed || this._plumes.Count == 0 || !settings.CraftInPlume.Value || !settings.LowResolution.Value)
            {
                return null;
            }

            try
            {
                return this._shapes.Find(Game.Instance.FlightScene?.FlightState?.CraftNodes, this._cameras, this._cameraCount, 1 << this._plumes[0].Renderer.gameObject.layer);
            }
            catch (System.Exception e)
            {
                this._shapesFailed = true;
                PlumeLog.Warning($"Couldn't read the craft around: those inside a plume are drawn as without Craft in Plume for this flight: {e}");
                return null;
            }
        }

        private static readonly int RangeId = Shader.PropertyToID("_PlumeRange");

        private static readonly int TintId = Shader.PropertyToID("_PlumeTint");

        /// <summary>
        /// Juno draws the plumes' layer with two cameras: NearCamera (6 m to 10 km) and FarCamera
        /// (from a few metres before that; both move with altitude and the ground-clouds setting),
        /// so a box face in the overlap would be drawn twice. Once per frame, before any camera
        /// draws: where the far camera starts (the largest near plane among the cameras drawing
        /// the layer). The shader has the near camera leave everything from there on to the far
        /// one. Not from the near camera's far plane: in game it read 10,000 km at this moment
        /// although the near camera ends at 10 km when it draws.
        /// </summary>
        private void SetCameraSplit()
        {
            var farNear = 0f;
            var drawing = 0;
            if (this._plumes.Count > 0)
            {
                var layer = 1 << this._plumes[0].Renderer.gameObject.layer;
                if (Camera.allCamerasCount > this._cameras.Length)
                {
                    this._cameras = new Camera[Camera.allCamerasCount * 2];
                }

                this._cameraCount = Camera.GetAllCameras(this._cameras);
                for (var i = 0; i < this._cameraCount; i++)
                {
                    if ((this._cameras[i].cullingMask & layer) != 0)
                    {
                        drawing++;
                        farNear = Mathf.Max(farNear, this._cameras[i].nearClipPlane);
                    }
                }
            }

            farNear = drawing > 1 ? farNear : 0f;
            this._farNear = farNear;
            if (PlumeLog.DebugEnabled && Mathf.Abs(farNear - this._reportedFarNear) > 1f)
            {
                this._reportedFarNear = farNear;
                PlumeLog.Info($"Camera split: the far camera starts at {farNear:0.##} m; the near camera leaves everything from there on to it (set per camera just before it draws).");
            }
        }

        public const string ReflectionCamera = "WaterReflectionCamera";

        /// <summary>
        /// Right before each camera draws (after all culling): the stretch of view depth this
        /// camera adds up gas over. Juno draws the craft layer with two cameras whose ranges
        /// overlap by a few metres (NearCamera to 10 km, FarCamera from 9995 m). Both march the
        /// same samples along each line of sight; the near camera counts them up to the far
        /// camera's start, the far camera from there on, so together they count each exactly once,
        /// wherever the box faces lie (the shader keeps those inside every camera's clip range).
        /// Any other camera counts everything. With Camera Colours on: near red, far green.
        /// </summary>
        private void OnPreRenderCamera(Camera camera)
        {
            var split = this._farNear;
            var from = 0f;
            // Large but finite: float.MaxValue / (a cosine below 1) overflows to infinity in the
            // shader, which Metal's fast math does not handle (the far camera then added nothing).
            var to = 1e30f;
            var tint = Color.white;
            var part = PlumeCamera.Whole;
            if (split > 0f && camera.nearClipPlane < split && camera.farClipPlane > split)
            {
                to = split;
                part = PlumeCamera.Near;
                tint = new Color(1f, 0.25f, 0.25f);
            }
            else if (split > 0f && camera.nearClipPlane >= 0.99f * split)
            {
                from = split;
                part = PlumeCamera.Far;
                tint = new Color(0.25f, 1f, 0.25f);
            }

            // Not in the water's reflection: the plume only shows high above the water, and drawing it
            // there costs as much as another camera. An empty stretch: the shader stops at once.
            if (camera.name == ReflectionCamera)
            {
                from = 1e30f;
                to = 0f;
            }

            Shader.SetGlobalVector(RangeId, new Vector4(from, to, 0f, 0f));
            var colours = ModSettings.Instance?.CameraColours?.Value ?? false;
            Shader.SetGlobalColor(TintId, colours ? tint : Color.white);
            this.FillLowRes(camera, to > from, part);
        }

        /// <summary>Low resolution: every plume into its small texture for a camera that is about to show it.</summary>
        private void FillLowRes(Camera camera, bool shows, PlumeCamera part)
        {
            if (this._failed || !shows || this._plumes.Count == 0 || (camera.cullingMask & (1 << this._plumes[0].Renderer.gameObject.layer)) == 0)
            {
                return;
            }

            try
            {
                foreach (var plume in this._plumes)
                {
                    plume.FillLowRes(camera, part);
                }

                this._meetings?.Fill(camera);
            }
            catch (System.Exception e)
            {
                PlumeLog.Error($"Plumes failed and are off for this flight: {e}");
                this._failed = true;
                this.Clear();
            }
        }

        /// <summary>Debug: each camera's planes as it is about to draw, when they change.</summary>
        private void ReportCamera(Camera camera)
        {
            if (!PlumeLog.DebugEnabled || this._plumes.Count == 0 || (camera.cullingMask & (1 << this._plumes[0].Renderer.gameObject.layer)) == 0)
            {
                return;
            }

            var planes = new Vector2(camera.nearClipPlane, camera.farClipPlane);
            if (this._cameraPlanes.TryGetValue(camera.name, out var last) && (last - planes).sqrMagnitude < 1f)
            {
                return;
            }

            this._cameraPlanes[camera.name] = planes;
            var layer = this._plumes[0].Renderer.gameObject.layer;
            var cull = camera.layerCullDistances;
            var cullText = cull != null && cull.Length > layer && cull[layer] > 0f ? $"{cull[layer]:0} m ({(camera.layerCullSpherical ? "spherical" : "planar")})" : "none";
            PlumeLog.Info($"{camera.name} draws with near {planes.x:0.##} m, far {planes.y:0} m, cull distance for the plumes' layer {cullText}, occlusion culling {camera.useOcclusionCulling} (frame {Time.frameCount}).");
        }

        private readonly System.Collections.Generic.Dictionary<string, Vector2> _cameraPlanes = new System.Collections.Generic.Dictionary<string, Vector2>();
        private Camera[] _cameras = new Camera[8];
        private int _cameraCount;
        private float _farNear;
        private float _reportedFarNear = -1f;


        private bool _dumped;

        /// <summary>
        /// Debug (with Debug Logging on): once per pause, writes every plume's drawn rings and the
        /// cameras to a text file, so the same plume can be rendered in the preview.
        /// </summary>
        private void DumpWhenPaused()
        {
            if (Time.deltaTime > 0f || !PlumeLog.DebugEnabled || this._plumes.Count == 0)
            {
                this._dumped = Time.deltaTime > 0f ? false : this._dumped;
                return;
            }

            if (this._dumped || this._builtFrame <= 0)
            {
                return;
            }

            this._dumped = true;
            var c = System.Globalization.CultureInfo.InvariantCulture;
            var text = new System.Text.StringBuilder();
            var layer = 1 << this._plumes[0].Renderer.gameObject.layer;
            foreach (var camera in Camera.allCameras)
            {
                if ((camera.cullingMask & layer) == 0)
                {
                    continue;
                }

                var t = camera.transform;
                text.AppendLine(string.Format(c, "camera {0} {1} {2} {3} {4} {5} {6} {7} {8} {9} {10} {11} {12} {13} {14}",
                    camera.name, t.position.x, t.position.y, t.position.z, t.forward.x, t.forward.y, t.forward.z,
                    t.up.x, t.up.y, t.up.z, camera.fieldOfView, camera.nearClipPlane, camera.farClipPlane,
                    camera.pixelWidth, camera.pixelHeight));
            }

            for (var i = 0; i < this._plumes.Count; i++)
            {
                text.AppendLine($"plume {i}");
                this._plumes[i].DumpChain(text);
            }

            var path = System.IO.Path.Combine(Application.persistentDataPath, "VacuumPlumes-dump.txt");
            System.IO.File.WriteAllText(path, text.ToString());
            PlumeLog.Info($"Paused: wrote the plumes' rings to {path}.");
        }

        /// <summary>Moves every plume by one frame of game time.</summary>
        private void Step()
        {
            var settings = ModSettings.Instance;
            var craft = Game.Instance.FlightScene?.CraftNode?.CraftScript;
            if (craft == null || !craft.IsPhysicsEnabled)
            {
                // On rails (time warp): engines can't burn, and the frame jumps; start afresh.
                foreach (var plume in this._plumes)
                {
                    plume.Clear();
                }

                this._meetings?.Clear();
                return;
            }

            var dt = Time.deltaTime;
            this._now = (this._now + dt) % NowWrap;
            var air = Air(craft);
            var altitude = craft.AtmosphereSample.SampleAltitude;
            var quality = settings.Quality.Value;
            var frame = new PlumeFrame
            {
                DeltaTime = dt,
                Now = (float)this._now,
                Gravity = ToVector3(craft.GravityForce),
                AirVelocity = -craft.ReferenceFrame.FrameSurfaceVelocity,
                Density = PlumeAir.Density(air, altitude),
                Pressure = PlumeAir.Pressure(air, altitude),
                MaxSize = settings.MaximumSize.Value * 1000f,
                FadeTime = settings.FadeTime.Value,
                Brightness = settings.Brightness.Value,
                BellOpening = settings.BellOpening.Value,
                EggWidth = settings.EggWidth.Value,
                TrailTime = settings.TrailTime.Value,
                SpreadDimming = settings.SpreadDimming.Value,
                Lumpiness = settings.Lumpiness.Value,
                Turbulence = settings.Turbulence.Value,
                EntryFire = settings.EntryFire.Value,
                StageRing = settings.StageRing.Value,
                MaxRings = quality == PlumeQuality.Low ? 96 : (quality == PlumeQuality.High ? 256 : 160),
                Release = settings.Enabled.Value,
                LowTrail = settings.LowTrail.Value,
                Lobes = settings.Lobes.Value,
                GameDensity = (float)craft.AtmosphereSample.AirDensity,
            };
            this.ReadSun(craft, ref frame);
            frame.DuskColours = settings.DuskColours.Value;
            if (air != null && air.HasPhysicsAtmosphere)
            {
                frame.AirHeight = (float)air.ScaleHeight;
                frame.AirGround = (float)air.SurfaceAirDensity;
            }

            PlumeDusk.Set(frame);
            this._lastFrame = frame;

            var from = craft.Transform.position;
            foreach (var plume in this._plumes)
            {
                var nozzles = plume.Group.Nozzles;
                plume.Step(nozzles.Count > 0 && ReferenceEquals(nozzles[0].Craft, craft) ? frame : At(frame, plume.Place, from, altitude, air));
            }

            this._meetings ??= new PlumeMeetings(this.transform);
            this._meetings.Step(dt, this._plumes, frame.Release ? frame.StageRing : 0f);
        }

        /// <summary>
        /// The frame for a plume away from the player's craft (another craft's, or gas left behind):
        /// the air and gravity at its own height. The air moves with the planet, so its speed is the same.
        /// </summary>
        private static PlumeFrame At(PlumeFrame frame, Vector3 place, Vector3 from, double altitude, ModApi.Planet.IPlanetAtmosphereData air)
        {
            if (!frame.HasSun || air == null)
            {
                // The planet's place wasn't read.
                return frame;
            }

            var down = frame.PlanetCentre - place;
            var here = (double)(frame.PlanetCentre - from).magnitude;
            var there = (double)down.magnitude;
            var height = altitude + there - here;
            frame.Density = PlumeAir.Density(air, height);
            frame.Pressure = PlumeAir.Pressure(air, height);
            frame.GameDensity = (float)air.SampleAltitude(height).AirDensity;
            frame.Gravity = down.normalized * (float)(frame.Gravity.magnitude * (here * here) / (there * there));
            return frame;
        }

        /// <summary>Finds the engines of every craft that is running, drops plumes that are gone, and sets the material.</summary>
        private void Sweep()
        {
            this.WatchRecentring();
            var settings = ModSettings.Instance;
            var craft = Game.Instance.FlightScene?.CraftNode?.CraftScript;

            var material = PlumeShader.Material;
            var tint = settings.ColourTint.Value;
            var colour = tint < 0f ? Color.Lerp(Color.white, new Color(0.55f, 0.75f, 1f), -tint) : Color.Lerp(Color.white, new Color(1f, 0.8f, 0.55f), tint);
            material.SetColor(ColorId, colour);
            material.SetFloat(CoreBrightnessId, settings.CoreBrightness.Value);
            material.SetFloat(CoreTimeId, settings.CoreTime.Value);
            material.SetFloat(NozzlePointId, settings.NozzlePoint.Value);
            material.SetFloat(CloseViewId, settings.CloseView.Value);
            material.SetFloat(LightLimitId, settings.LightLimit.Value > 0.99f ? 0f : settings.LightLimit.Value);
            material.SetFloat(CoreWidthId, settings.CoreWidth.Value);
            material.SetFloat(ShellBrightnessId, settings.ShellBrightness.Value);
            material.SetFloat(WispsId, settings.Wisps.Value);
            material.SetFloat(StreakCountId, Mathf.Round(settings.StreakCount.Value));
            material.SetFloat(StreakStrengthId, settings.StreakStrength.Value);
            material.SetFloat(ShellThicknessId, settings.ShellThickness.Value);
            material.SetFloat(SoftEdgeId, settings.SoftEdge.Value);
            material.SetFloat(InnerGasId, settings.InnerGas.Value);
            PlumeFire.Match(material);
            var quality = settings.Quality.Value;
            // The most samples per pixel for each piece of a plume.
            EnginePlume.TotalSteps = quality == PlumeQuality.Low ? 12f : (quality == PlumeQuality.High ? 32f : 20f);

            // Low resolution: Low a quarter of the screen's width and height, Medium the same with twice
            // the samples, High half with twice the samples (Design-low-resolution.md). Large on screen: a
            // quarter, a blown-back cloud an eighth except on High.
            var lowRes = settings.LowResolution.Value;
            EnginePlume.LowResDivide = !lowRes ? 0 : (quality == PlumeQuality.High ? 2 : 4);
            EnginePlume.CloudDivide = quality == PlumeQuality.High ? 4 : 8;
            EnginePlume.LowResFine = quality == PlumeQuality.Low ? 1f : 2f;
            if (lowRes)
            {
                EnginePlume.TotalSteps = 32f;
            }

            EnginePlume.JellyShape = settings.Jellyfish.Value;
            EnginePlume.DomeCurve = DomeCurve(settings.BellOpening.Value);
            material.SetFloat(DomeCurveId, EnginePlume.DomeCurve);

            // The nozzles now (also those whose flame object is switched off: they are still on the
            // craft), of the player's craft and of every other one with physics on: within the game's
            // Physics Distance; further away its engines stand still. A plume whose nozzle is gone
            // releases nothing more and goes once its rings have faded.
            var crafts = new Dictionary<ExhaustSystemScript, ICraftScript>();
            if (craft != null)
            {
                foreach (var exhaust in FindObjectsOfType<ExhaustSystemScript>(true))
                {
                    var owner = exhaust.GetComponentInParent<IPartScript>(true)?.CraftScript;
                    if (owner != null && (owner == craft || owner.IsPhysicsEnabled))
                    {
                        crafts[exhaust] = owner;
                    }
                }
            }

            this.GroupNozzles(crafts, settings.MergeEngines.Value);

            if (craft != null)
            {
                this.Report(craft, crafts.Keys.ToList());
            }
        }

        /// <summary>
        /// Gives every nozzle a plume: nozzles that are now on another craft than the rest, or no longer
        /// fit the others of their plume, leave it; new ones join the plume they fit or start one. Plumes that are
        /// flying are never joined to each other.
        /// </summary>
        private void GroupNozzles(Dictionary<ExhaustSystemScript, ICraftScript> crafts, bool merge)
        {
            var exhausts = crafts.Keys.ToList();
            if (merge != this._merging)
            {
                // Switched in flight: start afresh, so the two ways can be compared.
                this._merging = merge;
                this.Clear();
            }

            var placed = new HashSet<ExhaustSystemScript>();
            var loose = new List<Nozzle>();
            foreach (var plume in this._plumes)
            {
                var nozzles = plume.Group.Nozzles;
                nozzles.RemoveAll(nozzle => !nozzle.Read() || !crafts.ContainsKey(((EngineNozzle)nozzle).Exhaust));
                foreach (var nozzle in nozzles.Cast<EngineNozzle>())
                {
                    nozzle.Craft = crafts[nozzle.Exhaust];
                }

                loose.AddRange(PlumeGrouping.Leavers(nozzles));
                foreach (var nozzle in nozzles.Concat(loose).Cast<EngineNozzle>())
                {
                    placed.Add(nozzle.Exhaust);
                }
            }

            var engines = exhausts.ToDictionary(exhaust => exhaust, exhaust => exhaust.GetComponentInParent<IReactionEngine>(true));
            foreach (var exhaust in exhausts)
            {
                if (engines[exhaust] != null && !placed.Contains(exhaust))
                {
                    loose.Add(new EngineNozzle(exhaust, engines[exhaust], 1) { Craft = crafts[exhaust] });
                }
            }

            // Plumes that never burned, or whose gas is gone, are grouped again with the new nozzles.
            for (var i = this._plumes.Count - 1; i >= 0; i--)
            {
                var plume = this._plumes[i];
                plume.Group.Refresh(0f);
                if (plume.Empty && (plume.Orphaned || loose.Count > 0))
                {
                    loose.AddRange(plume.Group.Nozzles);
                    plume.Destroy();
                    this._plumes.RemoveAt(i);
                }
            }

            if (loose.Count > 0)
            {
                foreach (var nozzle in loose)
                {
                    // Into its new group's averages from nothing (NozzleGroup.RampTime).
                    nozzle.Ramp = 0f;
                }

                var groups = this._plumes.Select(plume => plume.Group.Nozzles).ToList();
                var known = groups.Count;
                PlumeGrouping.Place(loose, groups, merge);
                foreach (var nozzles in groups.Skip(known))
                {
                    var layer = ((EngineNozzle)nozzles[0]).Exhaust.gameObject.layer;
                    this._plumes.Add(new EnginePlume(new NozzleGroup(nozzles), layer, this.transform, this._seed++));
                }

                var sizes = this._plumes.Where(plume => !plume.Orphaned).Select(plume => $"{plume.Group.Nozzles.Count} (up to {plume.Group.Spread:0.#} m apart on average, start {plume.Group.Radius:0.#} m)");
                PlumeLog.Info($"{exhausts.Count} nozzle(s) on {crafts.Values.Distinct().Count()} craft(s) in {this._plumes.Count(plume => !plume.Orphaned)} plume(s): {string.Join(", ", sizes)}.");
            }

            foreach (var plume in this._plumes)
            {
                foreach (var nozzle in plume.Group.Nozzles.Cast<EngineNozzle>())
                {
                    var engine = engines[nozzle.Exhaust];
                    nozzle.ExhaustsOnEngine = engines.Count(other => other.Value == engine && other.Key.gameObject.activeInHierarchy);
                }
            }
        }

        private bool _merging = true;

        private void WatchRecentring()
        {
            var view = Game.Instance?.FlightScene?.ViewManager?.GameView;
            if (view != null && view != this._view)
            {
                if (this._view != null)
                {
                    this._view.ReferenceFrameRecentered -= this.OnRecentered;
                }

                this._view = view;
                this._view.ReferenceFrameRecentered += this.OnRecentered;
            }
        }

        // As the game moves its own engine smoke (ParticleManagerScript.OnReferenceFrameRecentered):
        // positions by the frame's shift, and velocities by the craft's own frame-velocity change
        // (CraftScript.RecenterFrameVelocityDelta; EmitterVelocityShift picks it for engine smoke),
        // not the frame's velocity change, so the gas keeps its speed relative to the craft.
        private void OnRecentered(IReferenceFrame frame, Vector3d positionDelta, Vector3d velocityDelta)
        {
            try
            {
                var position = frame.PlanetToFrameVector(positionDelta);
                // Not CraftScript.RecenterFrameVelocityDelta: in game it kept a stale 37 m/s on every
                // recentre while the frame changed by 1 m/s, kicking the gas each time.
                var velocity = frame.PlanetToFrameVector(velocityDelta);
                foreach (var plume in this._plumes)
                {
                    plume.Shift(position, velocity);
                }
            }
            catch (System.Exception e)
            {
                PlumeLog.Warning($"Couldn't follow the frame's recentre: {e.Message}");
            }
        }

        private void Clear()
        {
            this._meetings?.Clear();
            foreach (var plume in this._plumes)
            {
                plume.Destroy();
            }

            this._plumes.Clear();
        }

        /// <summary>For the log: whether the craft is in the planet's shadow, by the same test the rings use, and the numbers behind it.</summary>
        private string SunReport(ICraftScript craft)
        {
            var frame = this._lastFrame;
            if (!frame.HasSun)
            {
                return "Sun: not read (plumes ignore the planet's shadow).";
            }

            var position = craft.Transform.position;
            var up = (position - frame.PlanetCentre).normalized;
            var sunElevation = 90f - Vector3.Angle(up, frame.ToSun);
            var lit = EnginePlume.Sunlit(position, 0f, frame);
            return $"Sun {sunElevation:0.#}° above the craft's horizon, planet centre {(frame.PlanetCentre - position).magnitude / 1000f:0} km away (radius {frame.PlanetRadius / 1000f:0} km): craft sunlit {lit:0.##}.";
        }

        /// <summary>The sun's direction (the game's sun light, as Smoke Trails reads it) and the planet's centre and size.</summary>
        private void ReadSun(ICraftScript craft, ref PlumeFrame frame)
        {
            try
            {
                var sun = Game.Instance.FlightScene?.ViewManager?.GameView?.SunLight;
                var planet = (craft.CraftNode?.Parent as IPlanetNode)?.PlanetData;
                if (sun == null || planet == null)
                {
                    return;
                }

                frame.ToSun = -sun.transform.forward;
                frame.PlanetCentre = ToVector3(craft.ReferenceFrame.PlanetToFramePositiond(Vector3d.zero));
                frame.PlanetRadius = (float)planet.Radius;
                frame.HasSun = true;
            }
            catch (System.Exception e)
            {
                if (!this._reportedSunFailure)
                {
                    this._reportedSunFailure = true;
                    PlumeLog.Warning($"Couldn't read the sun or the planet, plumes ignore the planet's shadow: {e.Message}");
                }
            }
        }

        /// <summary>
        /// The radius of the dome a ring's gas lies on, as a multiple of the ring's radius: gas that
        /// left sideways at the bell opening's share of the exhaust speed, on a sphere through the
        /// ring's edge (same as the preview's dome_curve).
        /// </summary>
        private static float DomeCurve(float bellOpening)
        {
            var b = Mathf.Max(bellOpening, 0.05f);
            return Mathf.Sqrt(1f + (b * b)) / b;
        }

        private static ModApi.Planet.IPlanetAtmosphereData Air(ICraftScript craft)
        {
            return (craft.CraftNode?.Parent as IPlanetNode)?.PlanetData?.AtmosphereData;
        }

        private static Vector3 ToVector3(Vector3 v) => v;

        private static Vector3 ToVector3(Vector3d v) => new Vector3((float)v.x, (float)v.y, (float)v.z);

        /// <summary>What tuning needs: the planet's air, the cameras, the plumes and the frame time.</summary>
        private void Report(ICraftScript craft, List<ExhaustSystemScript> exhausts)
        {
            var planet = craft.CraftNode?.Parent as IPlanetNode;
            var air = planet?.PlanetData?.AtmosphereData;
            var planetName = planet?.PlanetData?.Name;
            if (air != null && planetName != this._reportedPlanet)
            {
                this._reportedPlanet = planetName;
                PlumeLog.Info($"Air of {planetName}: physics atmosphere {air.HasPhysicsAtmosphere}, surface density {air.SurfaceAirDensity:0.####} kg/m3, scale height {air.ScaleHeight:0} m, the game's cutoff at {air.Height:0} m.");
            }

            if (!this._reportedCameras && exhausts.Count > 0)
            {
                this._reportedCameras = true;
                var layer = exhausts[0].gameObject.layer;
                var cameras = Camera.allCameras.Where(cam => (cam.cullingMask & (1 << layer)) != 0)
                    .Select(cam => $"{cam.name} (near {cam.nearClipPlane:0.##} m, far {cam.farClipPlane:0} m, depth texture {cam.depthTextureMode})");
                PlumeLog.Info($"Plumes on layer {layer} ({LayerMask.LayerToName(layer)}), drawn by: {string.Join("; ", cameras)}.");
            }

            if (Time.unscaledTime >= this._nextReport)
            {
                this._nextReport = Time.unscaledTime + ReportInterval;
                var frameMs = this._frames > 0 ? this._frameTimes / this._frames * 1000f : 0f;
                this._frameTimes = 0f;
                this._frames = 0;
                var altitude = craft.AtmosphereSample.SampleAltitude;
                var pressure = PlumeAir.Pressure(air, altitude);
                var burning = this._plumes.Sum(plume => plume.Group.Nozzles.Count(nozzle => nozzle.Burning));
                var nozzles = this._plumes.Sum(plume => plume.Group.Nozzles.Count);
                var rings = this._plumes.Sum(plume => plume.RingCount);
                var largest = this._plumes.Count > 0 ? this._plumes.Max(plume => plume.LargestRadius) : 0f;
                var newest = this._plumes.Count > 0 ? this._plumes.Max(plume => plume.NewestLimit) : 0f;
                var craftInside = string.Join(", ", this._plumes.Select(plume => plume.CraftInside));
                PlumeLog.Debug($"Craft around: {this._shapes.Describe()}; burning balls: {string.Join(", ", this._plumes.Where(plume => plume.Fire > 0f).Select(plume => plume.Fire.ToString("0.00")))}; split at, per plume: {(craftInside.Length > 0 ? craftInside : "none")}.");
                PlumeLog.Debug($"Altitude {altitude:0} m, uncut pressure {pressure:0.###E+0} Pa: {burning} of {nozzles} nozzle(s) burning, {this._plumes.Count} plume(s), {rings} ring(s), widest {largest / 1000f:0.##} km, newest ring may reach {newest / 1000f:0.##} km. Frame {frameMs:0.0} ms on average over the last {ReportInterval:0} s. {this.SunReport(craft)}");
            }
        }
    }
}
