using System;
using System.Collections.Generic;
using System.Linq;

namespace CETools.Civil3D
{
    // Station/elevation mathematics, independent of drawing scale and Autodesk objects.
    internal static class InvertProfileGeometry
    {
        internal const double Tolerance = 0.0001;
        internal struct Vertex
        {
            internal double Station, Elevation;
            internal Vertex(double station, double elevation) { Station = station; Elevation = elevation; }
        }

        internal static List<Vertex> Normalize(IEnumerable<Vertex> source)
        {
            var points = source.ToList();
            if (points.Count < 2 || points.Any(p => !Finite(p.Station) || !Finite(p.Elevation)))
                throw new InvalidOperationException("A target needs at least two finite vertices.");
            if (points[0].Station > points[points.Count - 1].Station) points.Reverse();
            if (points[points.Count - 1].Station - points[0].Station <= Tolerance)
                throw new InvalidOperationException("A target cannot consist only of a vertical drop.");
            for (int i = 1; i < points.Count; i++)
                if (points[i].Station < points[i - 1].Station - Tolerance)
                    throw new InvalidOperationException("Target polylines must run in station order; loops/backtracking are ambiguous.");
            return points;
        }

        // At a vertical segment, use the nonvertical segment on the pipe's side.
        // This is independent of drawing direction, flow direction and vertex order.
        internal static double At(IList<Vertex> points, double station, double insideStation)
        {
            var values = new List<double>();
            for (int i = 1; i < points.Count; i++)
            {
                var a = points[i - 1]; var b = points[i];
                if (b.Station - a.Station <= Tolerance) continue;
                if (station < a.Station - Tolerance || station > b.Station + Tolerance) continue;
                if (Math.Abs(station - a.Station) <= Tolerance && insideStation < station) continue;
                if (Math.Abs(station - b.Station) <= Tolerance && insideStation > station) continue;
                values.Add(Interpolate(a, b, station));
            }
            if (values.Count == 0) throw new InvalidOperationException("The target does not cover a pipe end on the required side of the structure.");
            if (values.Any(v => Math.Abs(v - values[0]) > Tolerance))
                throw new InvalidOperationException("The target gives conflicting elevations at one station.");
            return values[0];
        }

        internal static bool Covers(IList<Vertex> points, double a, double b)
        {
            return Math.Min(a, b) >= points[0].Station - Tolerance &&
                   Math.Max(a, b) <= points[points.Count - 1].Station + Tolerance;
        }

        internal static Tuple<double, double> FitPipe(IList<Vertex> points, double a, double b)
        {
            if (Math.Abs(a - b) <= Tolerance) throw new InvalidOperationException("A crossing/vertical pipe has no usable station span.");
            double start = At(points, a, b), end = At(points, b, a);
            // A Civil 3D pipe is straight in profile. Never silently claim to fit
            // a kink or drop that occurs between its connected structures.
            foreach (var point in points.Where(p => p.Station > Math.Min(a, b) + Tolerance && p.Station < Math.Max(a, b) - Tolerance))
                if (Math.Abs(point.Elevation - Interpolate(new Vertex(a, start), new Vertex(b, end), point.Station)) > Tolerance)
                    throw new InvalidOperationException("A target bends or drops inside a pipe. Add a structure there or edit the target.");
            return Tuple.Create(start, end);
        }

        internal static double Interpolate(Vertex a, Vertex b, double station)
        {
            if (Math.Abs(a.Station - b.Station) <= Tolerance) throw new InvalidOperationException("Zero station span.");
            return a.Elevation + (b.Elevation - a.Elevation) * (station - a.Station) / (b.Station - a.Station);
        }
        internal static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
    }
}
