namespace CETools.Civil3D {
 internal static class CeThemeStore { internal static string Theme = "Dark"; internal static string Read() { return Theme; } }
 internal static class CeMessageDialog { internal static int Notices; internal static bool Show(string title, string message, bool confirm = false) { Notices++; return true; } }
}
