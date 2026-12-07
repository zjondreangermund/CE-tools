using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using CivilFeatureLine = Autodesk.Civil.DatabaseServices.FeatureLine;

namespace CETools.Civil3D
{
    internal sealed class FeatureLineDensifyGeometry : IDisposable
    {
        internal const double Tolerance = 0.0001;
        internal readonly ObjectId Id;
        private readonly Polyline plan;
        private readonly List<OriginalPoint> original;
        private readonly List<Point3d> originalPis;
        private readonly int originalPiCount;
        private readonly List<Target> targets = new List<Target>();
        private readonly bool piMode;
        private readonly double interval;
        private sealed class OriginalPoint { internal Point3d Point; internal double Station, RelativeElevation; internal bool IsPi, Relative; }
        private sealed class Target { internal double Station; internal Point3d Point; internal int Segment, ExistingIndex; }
        internal int Count { get { return targets.Count; } }
        internal int Promotions { get { return targets.Count(t => t.ExistingIndex >= 0); } }
        internal FeatureLineDensifyGeometry(CivilFeatureLine line, double spacing, bool pi)
        {
            Id = line.ObjectId; interval = spacing; piMode = pi; originalPiCount = line.PIPointsCount;
            originalPis = ReadPoints(line, "PIPoint").Cast<Point3d>().ToList();
            plan = BuildPlan(line);
            original = new List<OriginalPoint>();
            try
            {
                var points = ReadPoints(line, "AllPoints");
                var piStations = new List<double>();
                for (int i = 0; i < plan.NumberOfVertices; i++) piStations.Add(plan.GetDistanceAtParameter(i));
                var sortedPi = piStations.Select(s => new FeatureLineIntervalPoint { Station = s }).OrderBy(p => p.Station).ToList();
                for (int i = 0; i < points.Count; i++)
                {
                    double station = Station(plan, points[i]);
                    bool relative = line.IsElevationRelativeToSurface(points[i]);
                    original.Add(new OriginalPoint { Point = points[i], Station = station, IsPi = FeatureLineIntervalPlanner.Nearest(sortedPi, station, Tolerance) >= 0,
                        Relative = relative, RelativeElevation = relative ? line.GetPointRelativeElevation(points[i]) : points[i].Z });
                }
                var input = original.Select((p, i) => new FeatureLineIntervalPoint { Station = p.Station, IsPi = p.IsPi, Index = i });
                foreach (var target in FeatureLineIntervalPlanner.Targets(plan.Length, interval, Tolerance, input, piMode))
                {
                    Point3d xy = plan.GetPointAtDist(target.Station);
                    // Project in XY onto the original native feature line. This
                    // supplies its real Z, without assuming Curve distances are 2D.
                    Point3d point = target.Promote ? original[target.ExistingIndex].Point : line.GetClosestPointTo(xy, Vector3d.ZAxis, false);
                    if (PlanDistance(xy, point) > Tolerance) throw new InvalidOperationException("A target cannot be projected onto the feature line at chainage " + target.Station.ToString("0.###") + ".");
                    double actual = Station(plan, point);
                    int segment = (int)Math.Floor(plan.GetParameterAtDistance(actual));
                    segment = Math.Min(segment, (line.Closed ? plan.NumberOfVertices : plan.NumberOfVertices - 1) - 1);
                    targets.Add(new Target { Station = actual, Point = point, Segment = segment, ExistingIndex = target.ExistingIndex });
                }
            }
            catch { plan.Dispose(); throw; }
        }
        internal void Apply(CivilFeatureLine line)
        {
            AssertUnchanged(line);
            if (targets.Count == 0) return;
            line.UpgradeOpen();
            var remainingEnds = new Dictionary<int, double>();
            for (int i = targets.Count - 1; i >= 0; i--)
            {
                Target target = targets[i];
                if (piMode)
                {
                    if (target.ExistingIndex >= 0) line.DeleteElevationPoint(target.Point);
                    int previousCount = line.PIPointsCount;
                    line.InsertPIPoint(target.Point);
                    if (line.PIPointsCount != previousCount + 1) throw new InvalidOperationException("Civil 3D did not create the requested PI point.");
                    double start = plan.GetDistanceAtParameter(target.Segment);
                    double end = plan.GetDistanceAtParameter(target.Segment + 1);
                    double remainingEnd;
                    if (!remainingEnds.TryGetValue(target.Segment, out remainingEnd)) remainingEnd = end;
                    var bulges = FeatureLineIntervalPlanner.SplitBulge(plan.GetBulgeAt(target.Segment), start, end, remainingEnd, target.Station);
                    RestoreBulge(line, target.Segment, bulges.Item1);
                    RestoreBulge(line, target.Segment + 1, bulges.Item2);
                    remainingEnds[target.Segment] = target.Station;
                }
                else line.InsertElevationPoint(target.Point);
            }
            Verify(line);
        }
        private void AssertUnchanged(CivilFeatureLine line)
        {
            var points = ReadPoints(line, "AllPoints");
            if (points.Count != original.Count || ReadPoints(line, "PIPoint").Count != originalPis.Count)
                throw new InvalidOperationException("The feature line changed after preview. Run Densify again.");
            for (int i = 0; i < points.Count; i++) if (points[i].DistanceTo(original[i].Point) > Tolerance)
                throw new InvalidOperationException("The feature line changed after preview. Run Densify again.");
            using (var current = BuildPlan(line))
            {
                for (int i = 0; i < plan.NumberOfVertices; i++)
                    if (Math.Abs(current.GetBulgeAt(i) - plan.GetBulgeAt(i)) > 1e-10) throw new InvalidOperationException("The feature-line curves changed after preview.");
            }
        }
        private void Verify(CivilFeatureLine line)
        {
            using (var finalPlan = BuildPlan(line))
            {
                if (Math.Abs(finalPlan.Length - plan.Length) > Math.Max(Tolerance, plan.Length * 1e-9)) throw new InvalidOperationException("Civil 3D changed the plan length while inserting vertices. No changes were committed.");
                var finalPis = ReadPoints(line, "PIPoint");
                if (piMode && line.PIPointsCount != originalPiCount + targets.Count)
                    throw new InvalidOperationException("The final PI point count does not match the interval plan.");
                var piStations = finalPis.Cast<Point3d>().Select((p,i) => new FeatureLineIntervalPoint { Station = Station(plan, p), IsPi = true, Index = i }).OrderBy(p => p.Station).ToList();
                var all = ReadPoints(line, "AllPoints");
                var allStations = all.Cast<Point3d>().Select((p,i) => new FeatureLineIntervalPoint { Station = Station(plan, p), Index = i }).OrderBy(p => p.Station).ToList();
                foreach (var point in original)
                {
                    int found = FeatureLineIntervalPlanner.Nearest(allStations, point.Station, Tolerance);
                    if (found < 0) throw new InvalidOperationException("An original feature-line point was lost.");
                    int index = allStations[found].Index;
                    // Restore the original relative elevation state of promoted
                    // points after all insertions, using freshly read native point coordinates.
                    bool relative = line.IsElevationRelativeToSurface(all[index]);
                    if (relative != point.Relative || (relative && Math.Abs(line.GetPointRelativeElevation(all[index]) - point.RelativeElevation) > Tolerance))
                        line.SetPointRelativeElevation(all[index], point.Relative, point.Relative ? point.RelativeElevation : point.Point.Z);
                }
                all = ReadPoints(line, "AllPoints");
                finalPis = ReadPoints(line, "PIPoint");
                foreach (var point in original)
                {
                    int found = FeatureLineIntervalPlanner.Nearest(allStations, point.Station, Tolerance);
                    int index = allStations[found].Index;
                    if (all[index].DistanceTo(point.Point) > Tolerance || line.IsElevationRelativeToSurface(all[index]) != point.Relative)
                        throw new InvalidOperationException("An original feature-line point or elevation state changed.");
                    if (point.IsPi && FeatureLineIntervalPlanner.Nearest(piStations, point.Station, Tolerance) < 0)
                        throw new InvalidOperationException("An original PI point was lost.");
                }
                foreach (var target in targets)
                {
                    var points = piMode ? piStations : allStations;
                    int found = FeatureLineIntervalPlanner.Nearest(points, target.Station, Tolerance);
                    if (found < 0) throw new InvalidOperationException("A requested interval point is missing.");
                    Point3d actual = piMode ? finalPis[points[found].Index] : all[points[found].Index];
                    if (actual.DistanceTo(target.Point) > Tolerance) throw new InvalidOperationException("An inserted interval point moved from its planned XYZ.");
                }
                // Verify the resulting arcs against the original, not just the
                // point count: every final span must retain its original bulge.
                for (int i = 0; i < finalPlan.NumberOfVertices - (line.Closed ? 0 : 1); i++)
                {
                    double a = Station(plan, finalPlan.GetPoint3dAt(i));
                    double b = i + 1 == finalPlan.NumberOfVertices ? plan.Length : Station(plan, finalPlan.GetPoint3dAt(i + 1));
                    int segment = Math.Min((int)Math.Floor(plan.GetParameterAtDistance((a+b)/2)), plan.NumberOfVertices - (line.Closed ? 1 : 2));
                    double span = plan.GetDistanceAtParameter(segment+1) - plan.GetDistanceAtParameter(segment);
                    double expected = Math.Tan(Math.Atan(plan.GetBulgeAt(segment)) * (b-a) / span);
                    if (Math.Abs(finalPlan.GetBulgeAt(i) - expected) > 1e-8) throw new InvalidOperationException("A curved segment was not preserved.");
                }
            }
        }
        private static void RestoreBulge(CivilFeatureLine line, int index, double value)
        {
            if (Math.Abs(line.GetBulge(index) - value) > 1e-10) line.SetBulge(index, value);
        }
        private static Polyline BuildPlan(CivilFeatureLine line)
        {
            var points = ReadPoints(line, "PIPoint").Cast<Point3d>().ToList();
            if (line.Closed && points.Count > 2 && PlanDistance(points[0], points[points.Count-1]) <= Tolerance) points.RemoveAt(points.Count-1);
            if (points.Count < 2) throw new InvalidOperationException("At least two feature-line PI points are required.");
            var poly = new Polyline(points.Count) { Closed = line.Closed, Normal = Vector3d.ZAxis, Elevation = 0 };
            try
            {
                int segments = line.Closed ? points.Count : points.Count - 1;
                for (int i = 0; i < points.Count; i++) poly.AddVertexAt(i, new Point2d(points[i].X, points[i].Y), i < segments ? line.GetBulge(i) : 0, 0, 0);
                if (Math.Abs(poly.Length - line.Length2D) > Math.Max(Tolerance, line.Length2D * 1e-9))
                    throw new InvalidOperationException("The feature line's PI/bulge geometry does not match its 2D length. Smoothed or unsupported geometry must be converted to editable line/arc segments first.");
                return poly;
            }
            catch { poly.Dispose(); throw; }
        }
        private static double Station(Polyline plan, Point3d point)
        {
            var flat = new Point3d(point.X, point.Y, 0); var closest = plan.GetClosestPointTo(flat, false);
            if (closest.DistanceTo(flat) > Tolerance) throw new InvalidOperationException("A feature-line point left the original plan geometry.");
            return plan.GetDistAtPoint(closest);
        }
        private static double PlanDistance(Point3d a, Point3d b) { return Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y)); }
        internal static Point3dCollection ReadPoints(CivilFeatureLine line, string type)
        {
            MethodInfo method = line.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "GetPoints" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsEnum);
            if (method == null) throw new InvalidOperationException("Civil 3D did not expose FeatureLine.GetPoints.");
            object value = Enum.Parse(method.GetParameters()[0].ParameterType, type, true);
            var points = method.Invoke(line, new[] { value }) as Point3dCollection;
            if (points == null) throw new InvalidOperationException("Unable to read feature-line " + type + ".");
            return points;
        }
        public void Dispose() { plan.Dispose(); }
    }
}
