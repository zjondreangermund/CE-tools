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

        internal static double JunctionLevel(IList<Vertex> points, double station)
        {
            if (!Covers(points, station, station))
                throw new InvalidOperationException("No target covers this junction.");
            var exact = points.Where(p => Math.Abs(p.Station - station) <= Tolerance).ToList();
            return exact.Count > 0 ? exact.Min(p => p.Elevation) : At(points, station, station);
        }

        // A branch crossing the profile has no useful station span. Use its
        // own plan-axis coordinates; preserve a remote physical end if it has
        // no target. End coordinates are distances along the branch itself.
        internal static Tuple<double, double> FitConnection(double physicalLength,
            double centreA, double centreB, double originalA, double originalB,
            double? targetA, double? targetB)
        {
            double a = targetA.HasValue ? centreA : 0;
            double b = targetB.HasValue ? centreB : physicalLength;
            if (b - a <= Tolerance) throw new InvalidOperationException("Connected pipe has no usable plan length.");
            var va = new Vertex(a, targetA ?? originalA);
            var vb = new Vertex(b, targetB ?? originalB);
            return Tuple.Create(Interpolate(va, vb, 0), Interpolate(va, vb, physicalLength));
        }

        internal static bool Covers(IList<Vertex> points, double a, double b)
        {
            return Math.Min(a, b) >= points[0].Station - Tolerance &&
                   Math.Max(a, b) <= points[points.Count - 1].Station + Tolerance;
        }

        internal static Tuple<double, double> FitPipe(IList<Vertex> points, double a, double b)
        {
            double deviation;
            return FitPipe(points, a, b, false, out deviation);
        }

        // Sample each pipe at its own structure-centre stations. An actual
        // vertical drop at a structure retains independent in/out elevations.
        // An interior kink is representable only by a straight chord unless
        // the network is split; report its maximum real elevation deviation.
        internal static Tuple<double, double> FitPipe(IList<Vertex> points, double a, double b,
            bool fitEnds, out double deviation)
        {
            if (Math.Abs(a - b) <= Tolerance) throw new InvalidOperationException("A crossing/vertical pipe has no usable station span.");
            double start = At(points, a, b), end = At(points, b, a);
            deviation = 0;
            foreach (var point in points.Where(p => p.Station > Math.Min(a, b) + Tolerance && p.Station < Math.Max(a, b) - Tolerance))
                deviation = Math.Max(deviation, Math.Abs(point.Elevation - Interpolate(new Vertex(a, start), new Vertex(b, end), point.Station)));
            if (!fitEnds && deviation > Tolerance)
                throw new InvalidOperationException("A target bends or drops inside a pipe. Choose Fit pipe ends in the popup, or add a structure for an exact fit.");
            return Tuple.Create(start, end);
        }

        internal static double Interpolate(Vertex a, Vertex b, double station)
        {
            if (Math.Abs(a.Station - b.Station) <= Tolerance) throw new InvalidOperationException("Zero station span.");
            return a.Elevation + (b.Elevation - a.Elevation) * (station - a.Station) / (b.Station - a.Station);
        }
        internal static bool Finite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }

        internal static Tuple<double, double> DropExtents(IEnumerable<double> source)
        {
            var levels = source.ToList();
            if (levels.Any(v => !Finite(v))) throw new InvalidOperationException("A structure connection invert is not finite.");
            if (levels.Count < 2 || levels.Max() - levels.Min() <= Tolerance) return null;
            return Tuple.Create(levels.Max(), levels.Min());
        }

        // Calibrated from three interior native profile-view points. Conversion
        // remains valid outside an unsplit grid without relying on an API's
        // out-of-bounds return values. Basis vectors include exaggeration/rotation.
        internal sealed class Frame
        {
            private readonly double s0, e0, x0, y0, sx, sy, ex, ey, determinant;
            internal Frame(double station, double elevation, double x, double y,
                double stationStep, double stationX, double stationY,
                double elevationStep, double elevationX, double elevationY)
            {
                s0 = station; e0 = elevation; x0 = x; y0 = y;
                sx = (stationX - x) / stationStep; sy = (stationY - y) / stationStep;
                ex = (elevationX - x) / elevationStep; ey = (elevationY - y) / elevationStep;
                determinant = sx * ey - sy * ex;
                if (!Finite(determinant) || Math.Abs(determinant) < 1e-12)
                    throw new InvalidOperationException("Cannot calibrate the profile view coordinate system.");
            }
            internal double StationScale { get { return Math.Sqrt(sx * sx + sy * sy); } }
            internal double ElevationScale { get { return Math.Sqrt(ex * ex + ey * ey); } }
            internal Vertex FromXY(double x, double y)
            {
                return new Vertex(s0 + ((x - x0) * ey - (y - y0) * ex) / determinant,
                    e0 + (sx * (y - y0) - sy * (x - x0)) / determinant);
            }
            internal double Length(Vertex a, Vertex b)
            {
                double dx = sx * (b.Station - a.Station) + ex * (b.Elevation - a.Elevation);
                double dy = sy * (b.Station - a.Station) + ey * (b.Elevation - a.Elevation);
                return Math.Sqrt(dx * dx + dy * dy);
            }
        }

        internal static double OverlapLength(IList<Vertex> points, Frame frame,
            double stationMin, double stationMax, double elevationMin, double elevationMax)
        {
            double length = 0;
            for (int i = 1; i < points.Count; i++)
            {
                var a = points[i - 1]; var b = points[i]; double enter = 0, exit = 1;
                if (ClipAxis(a.Station, b.Station - a.Station, stationMin, stationMax, ref enter, ref exit) &&
                    ClipAxis(a.Elevation, b.Elevation - a.Elevation, elevationMin, elevationMax, ref enter, ref exit))
                    length += frame.Length(a, b) * Math.Max(0, exit - enter);
            }
            return length;
        }
        private static bool ClipAxis(double start, double delta, double min, double max, ref double enter, ref double exit)
        {
            if (Math.Abs(delta) < 1e-12) return start >= min && start <= max;
            double a = (min - start) / delta, b = (max - start) / delta;
            enter = Math.Max(enter, Math.Min(a, b)); exit = Math.Min(exit, Math.Max(a, b));
            return enter <= exit;
        }

        internal static List<Vertex> ClipStations(IList<Vertex> points, double min, double max)
        {
            var result = new List<Vertex>();
            for (int i = 1; i < points.Count; i++)
            {
                var a = points[i - 1]; var b = points[i];
                if (b.Station < min || a.Station > max) continue;
                if (a.Station < min) a = new Vertex(min, Interpolate(a, b, min));
                if (b.Station > max) b = new Vertex(max, Interpolate(a, b, max));
                if (result.Count == 0 || Math.Abs(result[result.Count - 1].Station - a.Station) > Tolerance ||
                    Math.Abs(result[result.Count - 1].Elevation - a.Elevation) > Tolerance) result.Add(a);
                result.Add(b);
            }
            return result;
        }

        // Mixed CAD selections may contain labels, displayed parts and unrelated
        // entities. Resolve explicit references only; never guess from text/shape.
        internal static HashSet<T> ResolveParts<T>(IEnumerable<T> roots, Func<T, bool> eligible,
            Func<T, IEnumerable<T>> references, out int ignored)
        {
            var result = new HashSet<T>(); ignored = 0;
            foreach (T root in roots)
            {
                bool found = false; var visited = new HashSet<T>(); var pending = new Stack<T>(); pending.Push(root);
                while (pending.Count > 0)
                {
                    T id = pending.Pop(); if (!visited.Add(id)) continue;
                    if (eligible(id)) { result.Add(id); found = true; continue; }
                    foreach (T link in references(id)) pending.Push(link);
                }
                if (!found) ignored++;
            }
            return result;
        }
    }
}
