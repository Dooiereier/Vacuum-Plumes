namespace VacuumPlumes
{
    /// <summary>Logging with the mod's prefix. Debug lines only with Debug Logging on.</summary>
    public static class PlumeLog
    {
        private const string Prefix = "[VacuumPlumes] ";

        public static bool DebugEnabled
        {
            get
            {
                try
                {
                    return Assets.Scripts.ModSettings.Instance?.DebugLogging?.Value ?? false;
                }
                catch (System.Exception)
                {
                    return false;
                }
            }
        }

        public static void Info(string message) => UnityEngine.Debug.Log(Prefix + message);

        public static void Debug(string message)
        {
            if (DebugEnabled)
            {
                UnityEngine.Debug.Log(Prefix + message);
            }
        }

        public static void Warning(string message) => UnityEngine.Debug.LogWarning(Prefix + message);

        public static void Error(string message) => UnityEngine.Debug.LogError(Prefix + message);
    }
}
