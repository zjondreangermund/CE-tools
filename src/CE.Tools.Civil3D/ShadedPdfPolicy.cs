using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CETools.Civil3D
{
    internal static class ShadedPdfPolicy
    {
        internal static bool SamePaper(double width, double height, double candidateWidth, double candidateHeight)
        {
            return width > 0 && height > 0 && !double.IsInfinity(width) && !double.IsInfinity(height) &&
                Math.Abs(width - candidateWidth) <= 0.1 && Math.Abs(height - candidateHeight) <= 0.1;
        }

        internal static string SafeName(string value)
        {
            var invalid = new HashSet<char>("<>:\"/\\|?*");
            string result = new string((value ?? "").Select(c => c < 32 || invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
            if (result.Length == 0) result = "Sheet";
            if (result.Length > 70) result = result.Substring(0, 70).TrimEnd('.', ' ');
            string head = result.Split('.')[0].ToUpperInvariant();
            if (new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }.Contains(head)) result = "_" + result;
            return result;
        }

        internal static string ReserveName(string drawing, string layout, string style, ISet<string> used)
        {
            string stem = SafeName(drawing) + "-" + SafeName(layout) + "-" + SafeName(style);
            string candidate = stem + ".pdf";
            int suffix = 2;
            while (!used.Add(candidate)) candidate = stem + "-" + suffix++ + ".pdf";
            return candidate;
        }
    }
}
