namespace Assets.Scripts
{
    using VacuumPlumes;

    public class Mod : ModApi.Mods.GameMod
    {
        private Mod() : base()
        {
        }

        public static Mod Instance { get; } = GetModInstance<Mod>();

        // Purely visual: crafts never need the mod.
        public override bool IsModRequiredForCraft(ModApi.Craft.CraftData craftData) => false;

        protected override void OnModInitialized()
        {
            try
            {
                _ = ModSettings.Instance;
            }
            catch (System.Exception e)
            {
                PlumeLog.Warning($"Couldn't register the mod settings: {e.Message}");
            }

            var loaded = PlumeShader.Load(this.ResourceLoader);
            if (loaded)
            {
                PlumeManager.Initialize();
                PlumeWarmUp.Fill();
            }

            // Always logged: shows in a player's log whether the mod came up.
            PlumeLog.Info($"Started: shader {(loaded ? "ready" : "not available, the mod does nothing")}.");
        }
    }
}
