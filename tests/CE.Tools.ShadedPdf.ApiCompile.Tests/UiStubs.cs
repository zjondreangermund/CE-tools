namespace CETools.Civil3D
{
    internal static class CeThemeStore { internal static string Read() { return "Dark"; } }
    internal static class CeMessageDialog {
        internal static bool Show(string title, string message, bool confirm = false) { return true; }
    }
}
