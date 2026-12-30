namespace Assets.Scripts
{
    using ModApi.Settings.Core;

    /// <summary>How many rings and samples a plume uses.</summary>
    public enum PlumeQuality
    {
        Low,
        Medium,
        High,
    }

    /// <summary>The mod's settings (Settings → Mods → Vacuum Plumes).</summary>
    public class ModSettings : SettingsCategory<ModSettings>
    {
        private static ModSettings _instance;

        public ModSettings() : base("Vacuum Plumes")
        {
        }

        public static ModSettings Instance => _instance ?? (_instance = Game.Instance.Settings.ModSettings.GetCategory<ModSettings>());

        public BoolSetting Enabled { get; private set; }

        public NumericSetting<float> Brightness { get; private set; }

        public NumericSetting<float> LightLimit { get; private set; }

        public NumericSetting<float> CloseView { get; private set; }

        public NumericSetting<float> CoreBrightness { get; private set; }

        public NumericSetting<float> CoreWidth { get; private set; }

        public NumericSetting<float> CoreTime { get; private set; }

        public NumericSetting<float> NozzlePoint { get; private set; }

        public NumericSetting<float> ShellBrightness { get; private set; }

        public NumericSetting<float> Lobes { get; private set; }

        public NumericSetting<float> Wisps { get; private set; }

        public NumericSetting<float> StreakCount { get; private set; }

        public NumericSetting<float> StreakStrength { get; private set; }

        public NumericSetting<float> ShellThickness { get; private set; }

        public NumericSetting<float> SoftEdge { get; private set; }

        public NumericSetting<float> Jellyfish { get; private set; }

        public NumericSetting<float> InnerGas { get; private set; }

        public NumericSetting<float> Lumpiness { get; private set; }

        public NumericSetting<float> Turbulence { get; private set; }

        public NumericSetting<float> BellOpening { get; private set; }

        public NumericSetting<float> EggWidth { get; private set; }

        public NumericSetting<float> TrailTime { get; private set; }

        public NumericSetting<float> SpreadDimming { get; private set; }

        public NumericSetting<float> MaximumSize { get; private set; }

        public NumericSetting<float> FadeTime { get; private set; }

        public NumericSetting<float> ColourTint { get; private set; }

        public NumericSetting<float> DuskColours { get; private set; }

        public EnumSetting<PlumeQuality> Quality { get; private set; }

        public NumericSetting<float> LowTrail { get; private set; }

        public BoolSetting DebugLogging { get; private set; }

        public BoolSetting CameraColours { get; private set; }

        public BoolSetting LowResolution { get; private set; }

        public BoolSetting MergeEngines { get; private set; }

        public NumericSetting<float> EntryFire { get; private set; }

        public NumericSetting<float> StageRing { get; private set; }

        public BoolSetting CraftInPlume { get; private set; }

        protected override void InitializeSettings()
        {
            this.Enabled = this.CreateBool("Vacuum Plumes On", "Enabled")
                .SetDescription("Engines of the craft you fly leave a glowing exhaust plume that opens into a wide bell in thin air and near-vacuum. Purely visual.")
                .SetDefault(true);

            this.Brightness = this.CreateNumeric<float>("Brightness", 0.1f, 20f, 0.1f, "Brightness")
                .SetDescription("How much light the whole plume adds.")
                .SetDisplayFormatter(x => $"{x:0.#}x")
                .SetDefault(0.7f);

            this.LightLimit = this.CreateNumeric<float>("Light Limit", 0.1f, 1f, 0.05f, "LightLimit")
                .SetDescription("The brightest the gas gets where much of it lies behind each other, as when looking along the plume. Faint parts hardly change. Lower is softer; all the way up is off.")
                .SetDisplayFormatter(x => x > 0.99f ? "Off" : $"{x:0.##}")
                .SetDefault(0.4f);

            this.CloseView = this.CreateNumeric<float>("Close View", 0f, 1f, 0.05f, "CloseView")
                .SetDescription("How much of the plume is left when the camera is close to the engine (15 m or less), as in pictures from cameras on a rocket. It comes back gradually, all of it from 5 km away. All the way up is off.")
                .SetDisplayFormatter(x => x > 0.99f ? "Off" : $"{x * 100f:0}%")
                .SetDefault(0.1f);

            this.CoreBrightness = this.CreateNumeric<float>("Core Brightness", 0f, 5f, 0.05f, "CoreBrightness")
                .SetDescription("The narrow bright streak along the plume's middle, strongest at the engine. Seen in many kerosene upper stages; weak or absent in others.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(2f);

            this.CoreWidth = this.CreateNumeric<float>("Core Width", 0.01f, 0.5f, 0.01f, "CoreWidth")
                .SetDescription("How wide the core is, as a share of the plume's width.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(0.04f);

            this.CoreTime = this.CreateNumeric<float>("Core Time", 1f, 60f, 1f, "CoreTime")
                .SetDescription("How many seconds the bright streak along the plume's middle lasts as the gas flies out: longer reaches further down the bell (as in photos of upper stages).")
                .SetDisplayFormatter(x => $"{x:0} s")
                .SetDefault(15f);

            this.LowTrail = this.CreateNumeric<float>("Low Trail", 0f, 1f, 0.05f, "LowTrail")
                .SetDescription("Faint engine smoke that carries on where Juno's own smoke thins out, in the same colour, and turns into the white plume higher up. 0 for none.")
                .SetDisplayFormatter(x => $"{x * 100f:0}%")
                .SetDefault(0.3f);

            this.NozzlePoint = this.CreateNumeric<float>("Nozzle Point", 0f, 5f, 0.1f, "NozzlePoint")
                .SetDescription("The bright point right at the engine, as in photos of upper stages at any distance. 0 for none.")
                .SetDisplayFormatter(x => $"{x:0.#}")
                .SetDefault(1.5f);

            this.ShellBrightness = this.CreateNumeric<float>("Shell Brightness", 0f, 3f, 0.05f, "ShellBrightness")
                .SetDescription("The outer shell that forms the bell's edge.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(1f);

            this.Lobes = this.CreateNumeric<float>("Lobes", 0f, 1f, 0.05f, "Lobes")
                .SetDescription("With several engines close together, the front of the plume gets soft dents and brighter bands, one lobe per engine on the cluster's outside. They never make the plume wider, and fade into one smooth trail further back. 0 for none. Needs Merge Engines.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(0.5f);

            this.Wisps = this.CreateNumeric<float>("Wisps", 0f, 1f, 0.05f, "Wisps")
                .SetDescription("Irregular brighter and darker strands that fly out with the gas, also with a single engine. 0.2 is about as strong as in video of a real upper stage. 0 for none.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(0.2f);

            this.StreakCount = this.CreateNumeric<float>("Streak Count", -1f, 32f, 1f, "StreakCount")
                .SetDescription("How many bright streaks run along the plume, in its shell and the gas inside, fanning out around its axis (as in photos of upper stages). A few give broad bands, many give fine lines. 0 for none. Automatic: one per lobe, so none with a single engine.")
                .SetDisplayFormatter(x => x < -0.5f ? "Automatic" : $"{x:0}")
                .SetDefault(-1f);

            this.StreakStrength = this.CreateNumeric<float>("Streak Strength", 0f, 1f, 0.05f, "StreakStrength")
                .SetDescription("How strong the streaks are: 0 none, 1 dark gaps between them. The plume's total brightness stays the same.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(0.7f);

            this.ShellThickness = this.CreateNumeric<float>("Shell Thickness", 0.02f, 1f, 0.05f, "ShellThickness")
                .SetDescription("How thick the shell is, as a share of its radius. Thin shells give bright edges; thick ones a softer, fuller plume.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(0.05f);

            this.SoftEdge = this.CreateNumeric<float>("Soft Edge", 0f, 1f, 0.05f, "SoftEdge")
                .SetDescription("How much softer the plume's edge gets high up, where there is hardly any air left (from roughly 80 to 100 km with a large rocket). Lower down the edge stays as Shell Thickness says. 0 for the same edge everywhere.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(1f);

            this.Jellyfish = this.CreateNumeric<float>("Jellyfish", 0f, 1f, 0.05f, "Jellyfish")
                .SetDescription("The round jellyfish shape where thin air still holds the gas back (roughly 55 to 100 km with a large rocket): gas a little ahead of the engine, wide straight away, with a bright edge. 0 for a plume that starts in a point.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(1f);

            this.InnerGas = this.CreateNumeric<float>("Inner Gas", 0f, 1f, 0.05f, "InnerGas")
                .SetDescription("Faint gas filling the bell inside the shell.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(0.1f);

            this.Lumpiness = this.CreateNumeric<float>("Lumpiness", 0f, 1f, 0.05f, "Lumpiness")
                .SetDescription("Waves and lumps in the gas, growing as it flies out and travelling with it. Strongest where the plume forms in thicker air low down; higher up, in near-vacuum, the gas stays smooth.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(0.4f);

            this.Turbulence = this.CreateNumeric<float>("Turbulence", 0f, 1f, 0.05f, "Turbulence")
                .SetDescription("How much the air tears at the smoke of a climbing rocket: rough edges that become a cloud further behind, up to about 80 to 100 km on Earth. 0: smooth. Takes a few milliseconds a frame. Needs Low Resolution. Smoke of a boostback or braking burn always billows.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(1f);

            this.EntryFire = this.CreateNumeric<float>("Burning Ball", 0f, 1f, 0.05f, "EntryFire")
                .SetDescription("The ball of fire round the engines of a rocket that brakes at high speed in the upper air (about 60 km and lower on Earth), as in a Falcon 9's entry burn. Only fuels that burn with soot: kerosene, methane and solid fuel. 0 for none.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(1f);

            this.StageRing = this.CreateNumeric<float>("Ring Between Craft", 0f, 1f, 0.05f, "StageRing")
                .SetDescription("Two craft whose engines point at each other, such as a booster turning back below the stage it dropped: both plumes stop where they meet, and the gas runs out sideways as a ring that gets wider and fainter as they move apart. 0 for none. Stopping the plumes needs Low Resolution.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(1f);

            this.BellOpening = this.CreateNumeric<float>("Bell Opening", 0.1f, 1.5f, 0.05f, "BellOpening")
                .SetDescription("How fast the gas spreads sideways, as a share of the exhaust speed: how wide the bell opens.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(0.6f);

            this.EggWidth = this.CreateNumeric<float>("Egg Width", 0.3f, 3f, 0.05f, "EggWidth")
                .SetDescription("Lower down, where the air keeps the plume small: how fast the gas spreads sideways at the nozzle, as a share of the exhaust speed. Higher makes a rounder egg. Blends into Bell Opening as the plume can grow larger.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(1.5f);

            this.TrailTime = this.CreateNumeric<float>("Trail Time", 1f, 120f, 1f, "TrailTime")
                .SetDescription("Lower down, where the air keeps the plume small: how many seconds the gas stays visible behind the engine. It fades from half this time and is gone at the full time. Higher up, as the plume can grow larger, this gives way to Fade Time.")
                .SetDisplayFormatter(x => $"{x:0} s")
                .SetDefault(10f);

            this.SpreadDimming = this.CreateNumeric<float>("Spread Dimming", 0.5f, 2.5f, 0.05f, "SpreadDimming")
                .SetDescription("How fast gas fades as it spreads wider than about 20 km. 2 is as in reality (brightness falls with the square of the size, so the visible bell stays compact); 0.5 keeps far-spread gas visible, making very large plumes.")
                .SetDisplayFormatter(x => $"{x:0.##}")
                .SetDefault(2f);

            this.MaximumSize = this.CreateNumeric<float>("Maximum Size", 5f, 500f, 5f, "MaximumSize")
                .SetDescription("The widest a plume can grow, however thin the air.")
                .SetDisplayFormatter(x => $"{x:0} km")
                .SetDefault(150f);

            this.FadeTime = this.CreateNumeric<float>("Fade Time", 5f, 300f, 5f, "FadeTime")
                .SetDescription("How long exhaust stays visible in near-vacuum before it has thinned out.")
                .SetDisplayFormatter(x => $"{x:0} s")
                .SetDefault(60f);

            this.ColourTint = this.CreateNumeric<float>("Colour", -1f, 1f, 0.05f, "ColourTint")
                .SetDescription("0 is neutral white (sunlit ice and soot); below 0 bluer, above 0 warmer.")
                .SetDisplayFormatter(x => x == 0f ? "White" : (x < 0f ? $"Blue {-x:0.##}" : $"Warm {x:0.##}"))
                .SetDefault(0f);

            this.DuskColours = this.CreateNumeric<float>("Dusk Colours", 0f, 2f, 0.05f, "DuskColours")
                .SetDescription("At dusk and dawn, sunlight that came low over the planet colours the smoke: red and orange low down, gold and white to pale blue higher up. 0 keeps it white, 100 % is about as the eye sees it, more is deeper, as in photos.")
                .SetDisplayFormatter(x => $"{100f * x:0} %")
                .SetDefault(1f);

            this.Quality = this.CreateEnum<PlumeQuality>("Quality", "Quality")
                .SetDescription("How finely the plumes are drawn, and rings kept (Low 96, Medium 160, High 256). With Low Resolution on: Low and Medium at a quarter of the screen's width and height (Medium with twice the samples) and large clouds of blown-back gas at an eighth; High at half, and at a quarter when large. Off: 12, 20 or 32 samples per pixel. Higher is sharper and costs more graphics time.")
                .SetDefault(PlumeQuality.Medium);

            this.DebugLogging = this.CreateBool("Debug Logging", "DebugLogging")
                .SetDescription("Writes extra Vacuum Plumes diagnostics to Player.log.")
                .SetDefault(true);

            this.LowResolution = this.CreateBool("Low Resolution (test)", "LowResolution")
                .SetDescription("Draws the plume into a small texture and scales it up: much faster, almost the same picture. Off: drawn at full resolution, as before.")
                .SetDefault(true);

            this.MergeEngines = this.CreateBool("Merge Engines (test)", "MergeEngines")
                .SetDescription("Engines close together and pointing the same way share one wide plume, with a bright point at each nozzle: faster, and as wide as one engine with their combined thrust. Off: a plume per nozzle. Switching clears the plumes.")
                .SetDefault(true);

            this.CraftInPlume = this.CreateBool("Craft in Plume", "CraftInPlume")
                .SetDescription("Another craft inside the plume, such as a stage you dropped, stays visible: only the gas between it and the camera is drawn over it. Costs some graphics time while a craft is in the plume, nothing otherwise. Needs Low Resolution.")
                .SetDefault(true);

            this.CameraColours = this.CreateBool("Camera Colours", "CameraColours")
                .SetDescription("Debug: tints the plume by the camera that draws it (the game draws near and far with two cameras): red near, green far.")
                .SetDefault(false);
        }
    }
}
