using System;
using System.Collections.Generic;
using System.Linq;

namespace CETools.Civil3D
{
    internal sealed class FeatureLineIntervalPoint
    {
        internal double Station;
        internal bool IsPi;
        internal int Index;
    }
    internal sealed class FeatureLineIntervalTarget
    {
        internal double Station;
        internal int ExistingIndex = -1;
        internal bool Promote { get { return ExistingIndex >= 0; } }
    }
    internal static class FeatureLineIntervalPlanner
    {
        internal const int MaximumTargets = 100000;
        internal static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
        internal static List<double> Stations(double length, double interval, double tolerance)
        {
            if (!Finite(length) || length < 0 || !Finite(interval) || interval <= tolerance || !Finite(tolerance) || tolerance <= 0)
                throw new InvalidOperationException("Length and spacing must be finite; interval must exceed the point tolerance.");
            if (length / interval > MaximumTargets + 1) throw new InvalidOperationException("More than 100,000 interval positions are requested. Increase spacing or shorten the selection.");
            var result = new List<double>();
            for (int index = 1; index <= MaximumTargets + 1; index++)
            {
                double station = index * interval; // No cumulative station += interval drift.
                if (station >= length - tolerance) break;
                result.Add(station);
            }
            if (result.Count > MaximumTargets) throw new InvalidOperationException("More than 100,000 interval positions are requested.");
            return result;
        }
        internal static int Nearest(IList<FeatureLineIntervalPoint> sorted, double station, double tolerance)
        {
            int lo = 0, hi = sorted.Count;
            while (lo < hi) { int mid = lo + (hi - lo) / 2; if (sorted[mid].Station < station) lo = mid + 1; else hi = mid; }
            int best = -1; double error = tolerance;
            foreach (int index in new[] { lo - 1, lo })
                if (index >= 0 && index < sorted.Count && Math.Abs(sorted[index].Station - station) <= error)
                { best = index; error = Math.Abs(sorted[index].Station - station); }
            return best;
        }
        internal static List<FeatureLineIntervalTarget> Targets(double length, double interval, double tolerance, IEnumerable<FeatureLineIntervalPoint> points, bool piMode)
        {
            var all = points.OrderBy(p => p.Station).ToList();
            var pi = all.Where(p => p.IsPi).ToList();
            var result = new List<FeatureLineIntervalTarget>();
            foreach (double station in Stations(length, interval, tolerance))
            {
                if (piMode && Nearest(pi, station, tolerance) >= 0) continue;
                int existing = Nearest(all, station, tolerance);
                if (existing >= 0 && !piMode) continue;
                result.Add(new FeatureLineIntervalTarget { Station = station, ExistingIndex = existing < 0 ? -1 : all[existing].Index });
            }
            return result;
        }
        internal static Tuple<double, double> SplitBulge(double original, double segmentStart, double segmentEnd, double remainingEnd, double station)
        {
            double length = segmentEnd - segmentStart;
            if (!Finite(original) || length <= 0 || station <= segmentStart || station >= remainingEnd || remainingEnd > segmentEnd + 1e-8)
                throw new InvalidOperationException("Invalid feature-line arc split.");
            double quarter = Math.Atan(original);
            return Tuple.Create(Math.Tan(quarter * (station - segmentStart) / length), Math.Tan(quarter * (remainingEnd - station) / length));
        }
        internal static double DrawingUnitsPerMetre(string units)
        {
            switch (units) { case "Metres": return 1; case "Millimetres": return 1000; case "Feet": return 1 / 0.3048; case "Inches": return 1 / 0.0254; default: throw new InvalidOperationException("Choose the drawing units."); }
        }
    }
}
