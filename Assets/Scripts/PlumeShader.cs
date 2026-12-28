namespace VacuumPlumes
{
    using Jundroo.ModTools;
    using UnityEngine;

    /// <summary>Loads the plume shader from the mod and makes the material every plume shares.</summary>
    public static class PlumeShader
    {
        public const string ShaderAssetPath = "Assets/Content/Shaders/PlumeVolume.shader";

        public const string FireAssetPath = "Assets/Content/Shaders/PlumeFire.shader";

        public static Material Material { get; private set; }

        /// <summary>For the burning ball and the ring between two craft (PlumeFire); null: they aren't drawn.</summary>
        public static Material FireMaterial { get; private set; }

        public static bool Load(IModResourceLoader loader)
        {
            try
            {
                var shader = loader.LoadAsset<Shader>(ShaderAssetPath);
                if (shader == null)
                {
                    PlumeLog.Error($"Shader '{ShaderAssetPath}' not found in the mod (is it in ModData's Other Assets?).");
                    return false;
                }

                if (!shader.isSupported)
                {
                    PlumeLog.Error($"Shader '{shader.name}' isn't supported on {SystemInfo.graphicsDeviceType}.");
                    return false;
                }

                Material = new Material(shader) { name = "VacuumPlumes.Plume" };
                Material.SetTexture("_Noise", PlumeNoise.Make());
                Material.SetTexture("_EddyNoise", PlumeNoise.MakeEddies());
                LoadFire(loader);
                PlumeLog.Info($"Shader '{shader.name}' loaded and supported on {SystemInfo.graphicsDeviceType} ({SystemInfo.graphicsDeviceName}).");
                return true;
            }
            catch (System.Exception e)
            {
                PlumeLog.Error($"Couldn't load the plume shader: {e}");
                return false;
            }
        }

        /// <summary>The plumes do without it if it can't be loaded.</summary>
        private static void LoadFire(IModResourceLoader loader)
        {
            try
            {
                var shader = loader.LoadAsset<Shader>(FireAssetPath);
                if (shader == null || !shader.isSupported)
                {
                    PlumeLog.Warning($"Shader '{FireAssetPath}' {(shader == null ? "not found in the mod" : "isn't supported here")}: no burning ball and no ring between two craft.");
                    return;
                }

                FireMaterial = new Material(shader) { name = "VacuumPlumes.Fire" };
                FireMaterial.SetTexture("_EddyNoise", Material.GetTexture("_EddyNoise"));
                PlumeLog.Info($"Shader '{shader.name}' loaded.");
            }
            catch (System.Exception e)
            {
                PlumeLog.Warning($"Couldn't load '{FireAssetPath}': no burning ball and no ring between two craft: {e.Message}");
            }
        }
    }
}
