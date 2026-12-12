using System;
using System.Collections.Generic;
using System.Globalization;
using System.Collections;
using System.Reflection;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using AcApplication = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using AcEntity = Autodesk.AutoCAD.DatabaseServices.Entity;

[assembly: CommandClass(typeof(CETools.Civil3D.PipeInvertCommands))]

namespace CETools.Civil3D
{
    public sealed class PipeInvertCommands
    {
        internal static bool Editing { get; private set; }
        private const double Tol = InvertProfileGeometry.Tolerance;
        [CommandMethod("CE_TOOLS", "CE_UPDATEPIPEINVERTS", CommandFlags.Modal | CommandFlags.Redraw)]
        public void UpdatePipeInverts() { Run(); }

        private static void Run()
        {
            Document doc = AcApplication.DocumentManager.MdiActiveDocument;
            if (doc == null || CivilApplication.ActiveDocument == null) return;
            try
            {
                var options = new PipeInvertOptions { Layer = "<All layers>" };
                if (!CollectOptions(doc, options, true)) return;
                // Plan and validate every selected view before opening anything for write.
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                {
                    foreach (ObjectId viewId in options.Views)
                        if (((ProfileView)tr.GetObject(viewId, OpenMode.ForRead)).SplitProfileView)
                            throw new InvalidOperationException("Use unsplit profile views for invert editing; split datum transitions require separate targets/views.");
                    var parts = ReadParts(tr);
                    var selected = parts.Values.Where(p => DisplayedIn(p, options.Views) &&
                        (options.AllParts || options.Parts.Contains(p.ObjectId))).ToList();
                    if (selected.Count == 0) throw new InvalidOperationException("No selected gravity parts are displayed in the checked views.");
                    Update(doc, tr, options, parts, selected);
                }
                doc.Editor.Regen();
            }
            catch (System.Exception ex)
            {
                CeMessageDialog.Show("Pipe inverts", ex.Message + "\n\nAny uncommitted changes were rolled back.");
            }
        }

        internal static bool CollectOptions(Document doc, PipeInvertOptions options, bool update)
        {
            List<PipeInvertViewChoice> views;
            List<string> layers;
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                views = ModelIds(doc.Database, tr).Select(id => tr.GetObject(id, OpenMode.ForRead, false))
                    .OfType<ProfileView>().Where(v => !v.IsReferenceObject)
                    .Select(v => new PipeInvertViewChoice { Id = v.ObjectId, Name = v.Name + " [" + v.Handle + "]", Length = Math.Abs(v.StationEnd - v.StationStart) })
                    .OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                var table = (LayerTable)tr.GetObject(doc.Database.LayerTableId, OpenMode.ForRead);
                layers = table.Cast<ObjectId>().Select(id => ((LayerTableRecord)tr.GetObject(id, OpenMode.ForRead)).Name)
                    .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
            if (views.Count == 0) throw new InvalidOperationException("No editable profile views were found in model space.");
            while (true)
            {
                DialogResult result;
                using (var form = new PipeInvertDialog(options, views, layers, update))
                    result = Autodesk.AutoCAD.ApplicationServices.Application.ShowModalDialog(form);
                if (result == DialogResult.Cancel) return false;
                if (result == DialogResult.OK) return true;
                if (result != DialogResult.Retry) return false;
                Pick(doc, options);
            }
        }

        private static void Pick(Document doc, PipeInvertOptions options)
        {
            bool targets = options.SelectionRequest == "Targets";
            var result = doc.Editor.GetSelection(new PromptSelectionOptions {
                MessageForAdding = targets ? "\nSelect target polylines (other objects are ignored): "
                    : "\nSelect pipes, structures or their labels (other objects are ignored): ",
                AllowDuplicates = false, RejectObjectsFromNonCurrentSpace = true
            });
            if (result.Status != PromptStatus.OK || result.Value == null) return;
            var destination = targets ? options.Targets : options.Parts;
            var accepted = new HashSet<ObjectId>(); int ignored = 0;
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                if (targets)
                {
                    foreach (ObjectId id in result.Value.GetObjectIds())
                    {
                        var line = tr.GetObject(id, OpenMode.ForRead, false) as Polyline;
                        if (line != null && !line.Closed && line.NumberOfVertices >= 2 && Math.Abs(line.Normal.Z - 1) <= Tol &&
                            Enumerable.Range(0, line.NumberOfVertices).All(i => Math.Abs(line.GetBulgeAt(i)) <= Tol) &&
                            (options.Layer == "<All layers>" || line.Layer == options.Layer)) accepted.Add(id);
                        else ignored++;
                    }
                }
                else
                {
                    var parts = ReadParts(tr);
                    var requested = new HashSet<ObjectId>(result.Value.GetObjectIds());
                    accepted = InvertProfileGeometry.ResolveParts(requested,
                        id => parts.TryGetValue(id, out var part) && !part.IsReferenceObject && DisplayedIn(part, options.Views),
                        id => SelectionReferences(id, tr), out ignored);
                }
            }
            destination.Clear(); destination.UnionWith(accepted);
            doc.Editor.WriteMessage("\nRecognized {0} {1}; skipped {2} unrelated/out-of-scope selection(s).",
                accepted.Count, targets ? "target polylines" : "unique pipes/structures", ignored);
        }

        private static IEnumerable<ObjectId> SelectionReferences(ObjectId id, Transaction tr)
        {
            if (id.IsNull || id.IsErased || !id.IsValid) return new ObjectId[0];
            Autodesk.AutoCAD.DatabaseServices.DBObject obj;
            try { obj = tr.GetObject(id, OpenMode.ForRead, false); }
            catch (Autodesk.AutoCAD.Runtime.Exception) { return new ObjectId[0]; }
            // Crossing a profile grid frame must not silently select its entire
            // network. The popup's All parts scope is the explicit bulk action.
            if (obj is ProfileView) return new ObjectId[0];
            if (obj is ProfileViewPart profilePart) return new[] { profilePart.ModelPartId };
            if (!(obj is Autodesk.Civil.DatabaseServices.Entity)) return new ObjectId[0];
            // Native plan/profile and spanning labels expose their actual model or
            // displayed part references. Resolve them without inferring from text.
            var links = new List<ObjectId>();
            foreach (string name in new[] { "FeatureId", "ProfileViewPartId", "AnchorProfileViewPartId",
                "ProfileViewPartIds", "ProfileViewPipeIds", "ProfileViewStructureIds" })
            {
                PropertyInfo property = obj.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (property == null || property.GetIndexParameters().Length != 0) continue;
                try
                {
                    object value = property.GetValue(obj, null);
                    if (value is ObjectId link) links.Add(link);
                    else if (value is IEnumerable collection)
                        foreach (object item in collection) if (item is ObjectId child) links.Add(child);
                }
                catch (TargetInvocationException) { }
            }
            return links.Where(link => !link.IsNull && link.IsValid && !link.IsErased).Distinct().ToArray();
        }

        private static List<ObjectId> ModelIds(Database db, Transaction tr)
        {
            return ((BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead)).Cast<ObjectId>().ToList();
        }
        private static Dictionary<ObjectId, Part> ReadParts(Transaction tr)
        {
            var result = new Dictionary<ObjectId, Part>();
            foreach (ObjectId id in CivilApplication.ActiveDocument.GetPipeNetworkIds())
            {
                var network = (Network)tr.GetObject(id, OpenMode.ForRead);
                foreach (ObjectId partId in network.GetPipeIds().Cast<ObjectId>().Concat(network.GetStructureIds().Cast<ObjectId>()))
                    result[partId] = (Part)tr.GetObject(partId, OpenMode.ForRead);
            }
            return result;
        }
        private static bool DisplayedIn(Part part, IEnumerable<ObjectId> views)
        {
            return part.GetProfileViewsDisplayingMe().Cast<ObjectId>().Intersect(views).Any();
        }
        private static double Station(Alignment alignment, Point3d point)
        {
            double station = 0, offset = 0;
            alignment.StationOffset(point.X, point.Y, ref station, ref offset);
            return station;
        }

        private sealed class Span
        {
            internal Pipe Pipe;
            internal ObjectId StartStructure, EndStructure;
            internal double A, B, EndpointA, EndpointB, InvertA, InvertB;
            internal Point3d OriginalStart, OriginalEnd;
            internal double Radius;
            internal double Low { get { return Math.Min(A, B); } }
            internal double High { get { return Math.Max(A, B); } }
            internal ObjectId LowStructure { get { return A < B ? StartStructure : EndStructure; } }
            internal ObjectId HighStructure { get { return A < B ? EndStructure : StartStructure; } }
            internal double LowInvert { get { return A < B ? InvertA : InvertB; } }
            internal double HighInvert { get { return A < B ? InvertB : InvertA; } }
        }
        private static Span ReadSpan(Pipe pipe, ProfileView view, Transaction tr)
        {
            if (pipe.IsReferenceObject) throw new InvalidOperationException("Referenced pipe " + pipe.Name + " cannot be changed.");
            var alignment = (Alignment)tr.GetObject(view.AlignmentId, OpenMode.ForRead);
            var span = new Span { Pipe = pipe, StartStructure = pipe.StartStructureId, EndStructure = pipe.EndStructureId,
                OriginalStart = pipe.StartPoint, OriginalEnd = pipe.EndPoint, Radius = pipe.InnerHeight / 2 };
            if (!InvertProfileGeometry.Finite(span.Radius) || span.Radius <= 0)
                throw new InvalidOperationException("Cannot read the inner pipe height for " + pipe.Name + ".");
            span.EndpointA = Station(alignment, pipe.StartPoint); span.EndpointB = Station(alignment, pipe.EndPoint);
            span.A = pipe.StartStructureId.IsNull ? span.EndpointA : Station(alignment, ((Structure)tr.GetObject(pipe.StartStructureId, OpenMode.ForRead)).Position);
            span.B = pipe.EndStructureId.IsNull ? span.EndpointB : Station(alignment, ((Structure)tr.GetObject(pipe.EndStructureId, OpenMode.ForRead)).Position);
            if (Math.Abs(span.EndpointA - span.EndpointB) <= Tol || Math.Abs(span.A - span.B) <= Tol)
                throw new InvalidOperationException("Pipe " + pipe.Name + " is a crossing or has no profile station span.");
            var a = new InvertProfileGeometry.Vertex(span.EndpointA, pipe.StartPoint.Z - span.Radius);
            var b = new InvertProfileGeometry.Vertex(span.EndpointB, pipe.EndPoint.Z - span.Radius);
            span.InvertA = InvertProfileGeometry.Interpolate(a, b, span.A);
            span.InvertB = InvertProfileGeometry.Interpolate(a, b, span.B);
            return span;
        }
        private static Point2d ProfilePoint(ProfileView view, double station, double elevation)
        {
            double x = 0, y = 0;
            if (!view.FindXYAtStationAndElevation(station, elevation, ref x, ref y))
                throw new InvalidOperationException("An invert is outside profile view " + view.Name + ". Expand its station/elevation limits first.");
            return new Point2d(x, y);
        }

        private sealed class Target
        {
            internal ObjectId View;
            internal List<InvertProfileGeometry.Vertex> Points;
            internal double Overlap;
            internal int EligibleParts;
        }
        private static InvertProfileGeometry.Frame ViewFrame(ProfileView view)
        {
            if (view.SplitProfileView) throw new InvalidOperationException("Use an unsplit profile view for invert updates.");
            double ds = (view.StationEnd - view.StationStart) / 2;
            double de = (view.ElevationMax - view.ElevationMin) / 2;
            if (ds <= Tol || de <= Tol) throw new InvalidOperationException("Profile view " + view.Name + " has no usable grid range.");
            double station = view.StationStart + ds / 2, elevation = view.ElevationMin + de / 2;
            var origin = ProfilePoint(view, station, elevation);
            var stationPoint = ProfilePoint(view, station + ds, elevation);
            var elevationPoint = ProfilePoint(view, station, elevation + de);
            return new InvertProfileGeometry.Frame(station, elevation, origin.X, origin.Y,
                ds, stationPoint.X, stationPoint.Y, de, elevationPoint.X, elevationPoint.Y);
        }
        private static List<Target> ReadTargets(Transaction tr, PipeInvertOptions options, IList<Part> selected)
        {
            var targets = new List<Target>();
            var views = options.Views.Select(id => (ProfileView)tr.GetObject(id, OpenMode.ForRead)).ToList();
            var frames = views.ToDictionary(v => v.ObjectId, ViewFrame);
            foreach (ObjectId id in options.Targets)
            {
                var line = tr.GetObject(id, OpenMode.ForRead) as Polyline;
                if (line == null || line.Closed || line.NumberOfVertices < 2 || Math.Abs(line.Normal.Z - 1) > Tol)
                    throw new InvalidOperationException("Targets must be open, planar lightweight polylines.");
                if (options.Layer != "<All layers>" && line.Layer != options.Layer)
                    throw new InvalidOperationException("A selected target does not match the chosen layer filter. Reselect targets.");
                if (Enumerable.Range(0, line.NumberOfVertices).Any(i => Math.Abs(line.GetBulgeAt(i)) > Tol))
                    throw new InvalidOperationException("Targets must use straight segments; arcs are unsupported.");
                var matches = new List<Target>();
                foreach (var view in views)
                {
                    var frame = frames[view.ObjectId];
                    var vertices = Enumerable.Range(0, line.NumberOfVertices).Select(i => {
                        var p = line.GetPoint3dAt(i); return frame.FromXY(p.X, p.Y);
                    }).ToList();
                    double stationMargin = (double)options.ViewOverlapTolerance / frame.StationScale;
                    double elevationMargin = (double)options.ViewOverlapTolerance / frame.ElevationScale;
                    double paddedOverlap = InvertProfileGeometry.OverlapLength(vertices, frame,
                        view.StationStart - stationMargin, view.StationEnd + stationMargin,
                        view.ElevationMin - elevationMargin, view.ElevationMax + elevationMargin);
                    if (paddedOverlap <= Tol) continue;
                    List<InvertProfileGeometry.Vertex> points;
                    try { points = InvertProfileGeometry.Normalize(vertices); }
                    catch (InvalidOperationException) { continue; }
                    var overlappingSpan = InvertProfileGeometry.ClipStations(points,
                        view.StationStart - stationMargin, view.StationEnd + stationMargin);
                    if (overlappingSpan.Count < 2) continue;
                    var alignment = (Alignment)tr.GetObject(view.AlignmentId, OpenMode.ForRead);
                    int eligible = 0;
                    foreach (var part in selected.Where(p => DisplayedIn(p, new[] { view.ObjectId })))
                    {
                        if (part is Pipe pipe)
                        {
                            var a = pipe.StartStructureId.IsNull ? pipe.StartPoint : ((Structure)tr.GetObject(pipe.StartStructureId, OpenMode.ForRead)).Position;
                            var b = pipe.EndStructureId.IsNull ? pipe.EndPoint : ((Structure)tr.GetObject(pipe.EndStructureId, OpenMode.ForRead)).Position;
                            if (InvertProfileGeometry.Covers(points, Station(alignment, a), Station(alignment, b))) eligible++;
                        }
                        else if (part is Structure structure)
                        {
                            double station = Station(alignment, structure.Position);
                            if (InvertProfileGeometry.Covers(points, station, station)) eligible++;
                        }
                    }
                    if (eligible == 0) continue;
                    matches.Add(new Target { View = view.ObjectId, Points = points, EligibleParts = eligible,
                        Overlap = InvertProfileGeometry.OverlapLength(overlappingSpan, frame,
                            view.StationStart, view.StationEnd, view.ElevationMin, view.ElevationMax) });
                }
                if (matches.Count == 0) continue; // unrelated mixed-selection polyline
                // Borders may overlap. Prefer the greatest actual grid intersection,
                // then selected-part coverage. Keep true ties for the existing
                // per-pipe conflict check, never guess differing invert elevations.
                double best = matches.Max(t => t.Overlap);
                matches = matches.Where(t => best - t.Overlap <= Tol).ToList();
                int mostParts = matches.Max(t => t.EligibleParts);
                targets.AddRange(matches.Where(t => t.EligibleParts == mostParts));
            }
            if (targets.Count == 0) throw new InvalidOperationException(
                "No compatible target overlaps the selected parts' profile views. Increase View border tolerance for targets outside the grid, and check target station order.");
            return targets;
        }

        private sealed class PipeChange
        {
            internal Span Span;
            internal double A, B, Deviation;
            internal bool AutoConnection;
            internal Point3d Start, End;
        }
        private sealed class StructureChange
        {
            internal Structure Part;
            internal double Sump, Rim;
        }
        private static double? JunctionTarget(Structure structure, IEnumerable<Target> targets, Transaction tr)
        {
            var values = new List<double>();
            foreach (var target in targets.Where(t => DisplayedIn(structure, new[] { t.View })))
            {
                var view = (ProfileView)tr.GetObject(target.View, OpenMode.ForRead);
                double station = Station((Alignment)tr.GetObject(view.AlignmentId, OpenMode.ForRead), structure.Position);
                if (InvertProfileGeometry.Covers(target.Points, station, station))
                    values.Add(InvertProfileGeometry.JunctionLevel(target.Points, station));
            }
            // Multiple branches may have independent drop levels at a shared
            // structure. A branch without its own target uses the lowest.
            return values.Count == 0 ? (double?)null : values.Min();
        }

        private static PipeChange FitConnectedPipe(Pipe pipe, IDictionary<ObjectId, double> levels,
            IDictionary<ObjectId, Part> parts)
        {
            if (pipe.IsReferenceObject) throw new InvalidOperationException("Referenced connected pipe " + pipe.Name + " cannot be edited.");
            var a = pipe.StartPoint; var b = pipe.EndPoint;
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double length = Math.Sqrt(dx * dx + dy * dy), radius = pipe.InnerHeight / 2;
            if (length <= Tol || radius <= 0 || !InvertProfileGeometry.Finite(radius))
                throw new InvalidOperationException("Cannot determine geometry of connected pipe " + pipe.Name + ".");
            double Centre(ObjectId id, double fallback)
            {
                if (id.IsNull) return fallback;
                var point = ((Structure)parts[id]).Position;
                return ((point.X - a.X) * dx + (point.Y - a.Y) * dy) / length;
            }
            double ca = Centre(pipe.StartStructureId, 0), cb = Centre(pipe.EndStructureId, length);
            double? ta = levels.TryGetValue(pipe.StartStructureId, out var va) ? va : (double?)null;
            double? tb = levels.TryGetValue(pipe.EndStructureId, out var vb) ? vb : (double?)null;
            var fit = InvertProfileGeometry.FitConnection(length, ca, cb, a.Z - radius, b.Z - radius, ta, tb);
            var v1 = new InvertProfileGeometry.Vertex(0, fit.Item1);
            var v2 = new InvertProfileGeometry.Vertex(length, fit.Item2);
            var span = new Span { Pipe = pipe, StartStructure = pipe.StartStructureId, EndStructure = pipe.EndStructureId,
                OriginalStart = a, OriginalEnd = b, Radius = radius, A = ca, B = cb, EndpointA = 0, EndpointB = length,
                InvertA = InvertProfileGeometry.Interpolate(new InvertProfileGeometry.Vertex(0,a.Z-radius), new InvertProfileGeometry.Vertex(length,b.Z-radius),ca),
                InvertB = InvertProfileGeometry.Interpolate(new InvertProfileGeometry.Vertex(0,a.Z-radius), new InvertProfileGeometry.Vertex(length,b.Z-radius),cb) };
            return new PipeChange { Span = span, AutoConnection = true,
                A = InvertProfileGeometry.Interpolate(v1,v2,ca), B = InvertProfileGeometry.Interpolate(v1,v2,cb),
                Start = new Point3d(a.X,a.Y,fit.Item1+radius), End = new Point3d(b.X,b.Y,fit.Item2+radius) };
        }

        private static void Update(Document doc, Transaction tr, PipeInvertOptions options,
            IDictionary<ObjectId, Part> parts, IList<Part> selected)
        {
            var targets = ReadTargets(tr, options, selected);
            var changes = new Dictionary<ObjectId, PipeChange>();
            // Expand only around selected parts, never the entire network.
            var seed = new HashSet<ObjectId>(selected.OfType<Structure>().Select(s => s.ObjectId));
            foreach (var pipe in selected.OfType<Pipe>())
                foreach (var id in new[] { pipe.StartStructureId, pipe.EndStructureId })
                    if (!id.IsNull) seed.Add(id);
            var candidates = selected.OfType<Pipe>().ToList();
            if (options.ConnectedPipes)
                candidates = candidates.Concat(seed.SelectMany(id => SewerPipeConnections.PipeIds((Structure)parts[id]))
                    .Select(id => (Pipe)parts[id])).GroupBy(p => p.ObjectId).Select(group => group.First()).ToList();
            foreach (Pipe pipe in candidates)
                foreach (ObjectId viewId in options.Views.Where(v => DisplayedIn(pipe, new[] { v })))
                {
                    var view = (ProfileView)tr.GetObject(viewId, OpenMode.ForRead);
                    var alignment = (Alignment)tr.GetObject(view.AlignmentId, OpenMode.ForRead);
                    var centreA = pipe.StartStructureId.IsNull ? pipe.StartPoint : ((Structure)parts[pipe.StartStructureId]).Position;
                    var centreB = pipe.EndStructureId.IsNull ? pipe.EndPoint : ((Structure)parts[pipe.EndStructureId]).Position;
                    // Crossing pipes and partial target coverage are handled
                    // by the junction pass, not by profile station interpolation.
                    if (Math.Abs(Station(alignment,centreA)-Station(alignment,centreB))<=Tol ||
                        Math.Abs(Station(alignment,pipe.StartPoint)-Station(alignment,pipe.EndPoint))<=Tol) continue;
                    var span = ReadSpan(pipe, view, tr);
                    var matching = targets.Where(t => t.View == viewId && InvertProfileGeometry.Covers(t.Points, span.A, span.B)).ToList();
                    if (matching.Count == 0) continue; // another checked view may own this run
                    double maxDeviation = 0;
                    var fits = matching.Select(t => {
                        double deviation;
                        var result = InvertProfileGeometry.FitPipe(t.Points, span.A, span.B, options.FitPipeEnds, out deviation);
                        maxDeviation = Math.Max(maxDeviation, deviation);
                        return result;
                    }).ToList();
                    var fit = fits[0];
                    if (fits.Any(f => Math.Abs(f.Item1 - fit.Item1) > Tol || Math.Abs(f.Item2 - fit.Item2) > Tol))
                        throw new InvalidOperationException("Selected targets give different inverts for pipe " + pipe.Name + ". Select its intended target only.");
                    var a = new InvertProfileGeometry.Vertex(span.A, fit.Item1); var b = new InvertProfileGeometry.Vertex(span.B, fit.Item2);
                    var change = new PipeChange { Span = span, A = fit.Item1, B = fit.Item2, Deviation = maxDeviation,
                        Start = new Point3d(span.OriginalStart.X, span.OriginalStart.Y, InvertProfileGeometry.Interpolate(a, b, span.EndpointA) + span.Radius),
                        End = new Point3d(span.OriginalEnd.X, span.OriginalEnd.Y, InvertProfileGeometry.Interpolate(a, b, span.EndpointB) + span.Radius) };
                    if (changes.TryGetValue(pipe.ObjectId, out var previous) &&
                        (previous.Start.DistanceTo(change.Start) > Tol || previous.End.DistanceTo(change.End) > Tol))
                        throw new InvalidOperationException("Conflicting targets in different views for pipe " + pipe.Name + ".");
                    if (previous != null) change.Deviation = Math.Max(previous.Deviation, change.Deviation);
                    changes[pipe.ObjectId] = change;
                }
            var structures = new HashSet<ObjectId>(selected.OfType<Structure>().Select(s => s.ObjectId));
            if (options.ConnectedStructures || options.ConnectedPipes)
                foreach (var change in changes.Values)
                    foreach (var id in new[] { change.Span.StartStructure, change.Span.EndStructure })
                        if (!id.IsNull) structures.Add(id);
            if (options.ConnectedPipes)
            {
                var levels = new Dictionary<ObjectId,double>();
                foreach (var change in changes.Values)
                    foreach (var end in new[] { Tuple.Create(change.Span.StartStructure,change.A), Tuple.Create(change.Span.EndStructure,change.B) })
                        if (!end.Item1.IsNull)
                            levels[end.Item1] = levels.TryGetValue(end.Item1,out var old) ? Math.Min(old,end.Item2) : end.Item2;
                foreach (var id in seed.Concat(structures).Distinct())
                {
                    var level = JunctionTarget((Structure)parts[id],targets,tr);
                    if (level.HasValue)
                        levels[id] = levels.TryGetValue(id,out var old) ? Math.Min(old,level.Value) : level.Value;
                }
                foreach (var id in levels.Keys) structures.Add(id);
                // Match every connected end at these junctions, including
                // crossing/incoming pipes absent from the checked profile.
                // Preserve full own-profile fits and unmatched remote ends.
                foreach (var pipeId in levels.Keys.SelectMany(id => SewerPipeConnections.PipeIds((Structure)parts[id])).Distinct())
                    if (!changes.ContainsKey(pipeId))
                        changes[pipeId] = FitConnectedPipe((Pipe)parts[pipeId],levels,parts);
            }
            var missing = selected.OfType<Pipe>().Where(p => !changes.ContainsKey(p.ObjectId)).ToList();
            if (missing.Count > 0) throw new InvalidOperationException("No target covers a selected pipe or its connected junction: " + string.Join(", ", missing.Select(p => p.Name).Take(15)));
            var structureChanges = new List<StructureChange>();
            foreach (ObjectId id in structures)
            {
                var structure = (Structure)parts[id];
                if (structure.IsReferenceObject) throw new InvalidOperationException("Structure " + structure.Name + " is referenced.");
                var connectedInverts = new List<double>(); var moved = new List<double>();
                foreach (ObjectId pipeId in SewerPipeConnections.PipeIds(structure))
                {
                    var pipe = (Pipe)parts[pipeId]; bool start = pipe.StartStructureId == id;
                    if (changes.TryGetValue(pipeId, out var change))
                    { double value = start ? change.A : change.B; connectedInverts.Add(Math.Min(value,(start ? change.Start.Z : change.End.Z)-change.Span.Radius)); moved.Add(value); }
                    else connectedInverts.Add(SewerPipeConnections.Invert(pipe, start));
                }
                double invert;
                if (moved.Count > 0) invert = moved.Min();
                else
                {
                    var values = new List<double>();
                    foreach (var target in targets.Where(t => DisplayedIn(structure, new[] { t.View })))
                    {
                        var view = (ProfileView)tr.GetObject(target.View, OpenMode.ForRead);
                        double station = Station((Alignment)tr.GetObject(view.AlignmentId, OpenMode.ForRead), structure.Position);
                        if (!InvertProfileGeometry.Covers(target.Points, station, station)) continue;
                        // Structure-only selection at a drop uses the lower vertex.
                        var exact = target.Points.Where(p => Math.Abs(p.Station - station) <= Tol).ToList();
                        values.Add(exact.Count > 0 ? exact.Min(p => p.Elevation) : InvertProfileGeometry.At(target.Points, station, station));
                    }
                    if (values.Count == 0 || values.Any(v => Math.Abs(v - values[0]) > Tol))
                        throw new InvalidOperationException("Missing or conflicting target at structure " + structure.Name + ".");
                    invert = values[0];
                }
                double sump = invert - (double)options.SumpOffset;
                if (options.ConnectedPipes && connectedInverts.Count > 0) sump = Math.Min(invert,connectedInverts.Min()) - (double)options.SumpOffset;
                if (connectedInverts.Any(v => v < sump - Tol))
                    throw new InvalidOperationException("Structure " + structure.Name + " has an unselected/lower connected pipe below the target sump. Include that pipe or lower the target.");
                structureChanges.Add(new StructureChange { Part = structure, Sump = sump,
                    Rim = structure.RimElevation + (options.MoveRims ? sump - structure.SumpElevation : 0) });
            }
            if (changes.Count + structureChanges.Count == 0) throw new InvalidOperationException("No changes matched the selected targets.");
            string preview = string.Join("\n", changes.Values.Select(c => string.Format(CultureInfo.InvariantCulture,
                "{0}: start {1:F3} -> {2:F3}; end {3:F3} -> {4:F3}", c.Span.Pipe.Name, c.Span.InvertA, c.A, c.Span.InvertB, c.B)).Take(45));
            var automatic = changes.Values.Where(c => c.AutoConnection).ToList();
            var additional = changes.Values.Count(c => !selected.Any(p => p.ObjectId == c.Span.Pipe.ObjectId));
            var gradeWarnings = changes.Values.Where(c =>
            {
                double dx=c.End.X-c.Start.X, dy=c.End.Y-c.Start.Y;
                double length=Math.Sqrt(dx*dx+dy*dy);
                if (length<=Tol) return true;
                double fall=c.Start.Z-c.End.Z;
                bool forward;
                if (SewerPipeConnections.TryForward(c.Span.Pipe,tr,out forward) && !forward) fall=-fall;
                return fall/length < .0065;
            }).ToList();
            if (gradeWarnings.Count>0)
                preview = "CHECK GRADES: " + gradeWarnings.Count + " pipe(s) below 0.65% or adverse in their original flow direction. Review before Apply.\n" +
                    string.Join(", ",gradeWarnings.Take(25).Select(c=>c.Span.Pipe.Name)) + "\n\n" + preview;
            if (additional>0 || automatic.Count>0)
                preview = "AUTO CONNECTIONS: " + additional + " additional pipe(s); " + automatic.Count +
                    " junction-fit pipe(s). Unmatched remote physical ends remain unchanged. Junctions without an own target use the lowest target at a drop.\n" +
                    string.Join("\n",automatic.Take(45).Select(c=>string.Format(CultureInfo.InvariantCulture,
                        "{0}: start {1:F3} -> {2:F3}; end {3:F3} -> {4:F3}",c.Span.Pipe.Name,c.Span.OriginalStart.Z-c.Span.Radius,c.Start.Z-c.Span.Radius,c.Span.OriginalEnd.Z-c.Span.Radius,c.End.Z-c.Span.Radius))) + "\n\n" + preview;
            var approximated = changes.Values.Where(c => c.Deviation > Tol).OrderByDescending(c => c.Deviation).ToList();
            if (approximated.Count > 0)
            {
                string warning = "\n\nWARNING: " + approximated.Count + " pipe(s) contain interior target kinks/drops. " +
                    "Existing pipes remain straight between matched structure-centre inverts. No structures will be inserted. " +
                    "Maximum vertical deviation: " + approximated[0].Deviation.ToString("F4", CultureInfo.InvariantCulture) + " elevation units. " +
                    "Check grades and cover before accepting.\n" +
                    string.Join("\n", approximated.Take(20).Select(c => c.Span.Pipe.Name + ": max deviation " + c.Deviation.ToString("F4", CultureInfo.InvariantCulture))) +
                    (approximated.Count > 20 ? "\nAdditional affected pipes: " + (approximated.Count - 20) : "");
                preview = warning.TrimStart() + "\n\n" + preview;
            }
            preview += "\n\nPipes: " + changes.Count + "; structures: " + structureChanges.Count +
                ".\nPipe ends follow the target; drops at structures are retained. Sump offset: " + options.SumpOffset +
                ".\nRims: " + (options.MoveRims ? "move with sumps (surface adjustment disabled)." : "retain current elevation.");
            if (!CeMessageDialog.Show("Review invert changes", preview, true)) return;
            var pipeBefore = parts.Values.OfType<Pipe>().ToDictionary(p => p.ObjectId, p => Tuple.Create(p.StartPoint, p.EndPoint));
            var structureBefore = parts.Values.OfType<Structure>().ToDictionary(s => s.ObjectId, s => Tuple.Create(s.RimElevation, s.SumpElevation));
            Editing = true;
            try
            {
                foreach (var change in changes.Values)
                {
                    CheckLayer(change.Span.Pipe, tr); change.Span.Pipe.UpgradeOpen();
                    change.Span.Pipe.StartPoint = change.Start; change.Span.Pipe.EndPoint = change.End;
                    change.Span.Pipe.RecordGraphicsModified(true);
                }
                foreach (var change in structureChanges)
                {
                    var structure = change.Part; CheckLayer(structure, tr); structure.UpgradeOpen();
                    if (options.MoveRims) structure.AutomaticRimSurfaceAdjustment = false;
                    structure.RimElevation = change.Rim;
                    structure.ControlSumpBy = StructureControlSumpType.ByElevation;
                    structure.SumpElevation = change.Sump;
                    structure.RecordGraphicsModified(true);
                    if (Math.Abs(structure.SumpElevation - change.Sump) > Tol || Math.Abs(structure.RimElevation - change.Rim) > Tol)
                        throw new InvalidOperationException("Civil 3D constrained the requested levels at " + structure.Name + ". Review its part dimensions/connected pipes.");
                }
                // Civil 3D structure resize behavior must not silently move other pipes.
                foreach (Pipe pipe in parts.Values.OfType<Pipe>())
                {
                    var expected = changes.TryGetValue(pipe.ObjectId, out var c) ? Tuple.Create(c.Start, c.End) : pipeBefore[pipe.ObjectId];
                    if (pipe.StartPoint.DistanceTo(expected.Item1) > Tol || pipe.EndPoint.DistanceTo(expected.Item2) > Tol)
                        throw new InvalidOperationException("Civil 3D adjusted an unexpected endpoint on " + pipe.Name + ". Entire update cancelled.");
                }
                foreach (var change in structureChanges)
                    if (Math.Abs(change.Part.SumpElevation - change.Sump) > Tol || Math.Abs(change.Part.RimElevation - change.Rim) > Tol)
                        throw new InvalidOperationException("Final structure levels did not match the target at " + change.Part.Name + ".");
                foreach (Structure structure in parts.Values.OfType<Structure>().Where(s => !structures.Contains(s.ObjectId)))
                {
                    var before = structureBefore[structure.ObjectId];
                    if (Math.Abs(before.Item1 - structure.RimElevation) > Tol || Math.Abs(before.Item2 - structure.SumpElevation) > Tol)
                        throw new InvalidOperationException("An unselected structure would change: " + structure.Name + ". Include connected structures and retry.");
                }
                tr.Commit();
            }
            finally { Editing = false; }
            CeMessageDialog.Show("Pipe inverts", changes.Count + " pipes and " + structureChanges.Count + " structures updated. Native labels refresh from the changed model.");
        }
        private static void CheckLayer(AcEntity part, Transaction tr)
        {
            if (((LayerTableRecord)tr.GetObject(part.LayerId, OpenMode.ForRead)).IsLocked)
                throw new InvalidOperationException("Unlock the layer of " + part.Handle + " before updating it.");
        }
    }
}
