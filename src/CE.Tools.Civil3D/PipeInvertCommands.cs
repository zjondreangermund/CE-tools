using System;
using System.Collections.Generic;
using System.Globalization;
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

        [CommandMethod("CE_TOOLS", "CE_DRAWPIPEINVERTS", CommandFlags.Modal | CommandFlags.Redraw)]
        public void DrawPipeInverts() { Run(false); }

        [CommandMethod("CE_TOOLS", "CE_UPDATEPIPEINVERTS", CommandFlags.Modal | CommandFlags.Redraw)]
        public void UpdatePipeInverts() { Run(true); }

        private static void Run(bool update)
        {
            Document doc = AcApplication.DocumentManager.MdiActiveDocument;
            if (doc == null || CivilApplication.ActiveDocument == null) return;
            try
            {
                List<PipeInvertViewChoice> views;
                List<string> layers;
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                {
                    views = ModelIds(doc.Database, tr).Select(id => tr.GetObject(id, OpenMode.ForRead, false))
                        .OfType<ProfileView>().Where(v => !v.IsReferenceObject)
                        .Select(v => new PipeInvertViewChoice { Id = v.ObjectId, Name = v.Name + " [" + v.Handle + "]" })
                        .OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                    var table = (LayerTable)tr.GetObject(doc.Database.LayerTableId, OpenMode.ForRead);
                    layers = table.Cast<ObjectId>().Select(id => ((LayerTableRecord)tr.GetObject(id, OpenMode.ForRead)).Name)
                        .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
                }
                if (views.Count == 0) throw new InvalidOperationException("No editable profile views were found in model space.");
                var options = new PipeInvertOptions { Layer = update ? "<All layers>" : "CE-SEWER-INVERT" };
                while (true)
                {
                    DialogResult result;
                    using (var form = new PipeInvertDialog(options, views, layers, update))
                        result = Autodesk.AutoCAD.ApplicationServices.Application.ShowModalDialog(form);
                    if (result == DialogResult.Cancel) return;
                    if (result == DialogResult.OK) break;
                    if (result != DialogResult.Retry) return;
                    Pick(doc, options);
                }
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
                    if (update) Update(doc, tr, options, parts, selected);
                    else Draw(doc, tr, options, selected.OfType<Pipe>().ToList());
                }
                doc.Editor.Regen();
            }
            catch (System.Exception ex)
            {
                CeMessageDialog.Show("Pipe inverts", ex.Message + "\n\nAny uncommitted changes were rolled back.");
            }
        }

        private static void Pick(Document doc, PipeInvertOptions options)
        {
            bool targets = options.SelectionRequest == "Targets";
            var result = doc.Editor.GetSelection(new PromptSelectionOptions {
                MessageForAdding = targets ? "\nSelect target invert polylines in the checked profile views: "
                    : "\nSelect multiple pipes and structures displayed in the checked profile views: ",
                AllowDuplicates = false, RejectObjectsFromNonCurrentSpace = true
            }, targets ? new SelectionFilter(new[] { new TypedValue(0, "LWPOLYLINE") }) : null);
            if (result.Status != PromptStatus.OK || result.Value == null) return;
            var destination = targets ? options.Targets : options.Parts;
            var accepted = new HashSet<ObjectId>();
            using (var tr = doc.Database.TransactionManager.StartTransaction())
                foreach (ObjectId id in result.Value.GetObjectIds())
                {
                    var obj = tr.GetObject(id, OpenMode.ForRead, false);
                    if (targets)
                    {
                        var line = obj as Polyline;
                        if (line != null && (options.Layer == "<All layers>" || line.Layer == options.Layer)) accepted.Add(id);
                        continue;
                    }
                    var profilePart = obj as ProfileViewPart;
                    var part = (profilePart == null ? obj : tr.GetObject(profilePart.ModelPartId, OpenMode.ForRead, false)) as Part;
                    if ((part is Pipe || part is Structure) && !part.IsReferenceObject && DisplayedIn(part, options.Views))
                        accepted.Add(part.ObjectId);
                }
            destination.Clear(); destination.UnionWith(accepted);
            if (accepted.Count < result.Value.Count)
                CeMessageDialog.Show("Pipe invert selection", (result.Value.Count - accepted.Count) +
                    " selected objects were outside the chosen scope or were not compatible gravity parts/polylines.");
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

        private static void Draw(Document doc, Transaction tr, PipeInvertOptions options, IList<Pipe> pipes)
        {
            if (pipes.Count == 0) throw new InvalidOperationException("Select at least one displayed pipe.");
            var outputs = new List<List<Point2d>>();
            foreach (ObjectId viewId in options.Views)
            {
                var view = (ProfileView)tr.GetObject(viewId, OpenMode.ForRead);
                var spans = pipes.Where(p => DisplayedIn(p, new[] { viewId })).Select(p => ReadSpan(p, view, tr)).ToList();
                var remaining = new HashSet<Span>(spans);
                // Branch junctions and unselected gaps are separate polylines.
                Func<ObjectId, int> degree = id => id.IsNull ? 0 : spans.Count(s => s.StartStructure == id || s.EndStructure == id);
                while (remaining.Count > 0)
                {
                    var span = remaining.OrderBy(s => s.Low).First();
                    var vertices = new List<Point2d>();
                    while (span != null)
                    {
                        remaining.Remove(span);
                        var low = ProfilePoint(view, span.Low, span.LowInvert);
                        var high = ProfilePoint(view, span.High, span.HighInvert);
                        if (vertices.Count == 0 || vertices[vertices.Count - 1].GetDistanceTo(low) > Tol) vertices.Add(low);
                        vertices.Add(high);
                        // Same structure station + distinct invert => a true vertical segment.
                        var next = degree(span.HighStructure) == 2 ? remaining.Where(s => s.LowStructure == span.HighStructure && Math.Abs(s.Low - span.High) <= Tol).ToList() : new List<Span>();
                        span = next.Count == 1 ? next[0] : null;
                    }
                    outputs.Add(vertices);
                }
                // At branch junctions, several incoming runs share one structure.
                // Keep branches separate but still draw their common vertical drop.
                foreach (ObjectId structure in spans.SelectMany(s => new[] { s.StartStructure, s.EndStructure }).Where(id => !id.IsNull).Distinct())
                {
                    if (degree(structure) <= 2) continue;
                    var levels = spans.Where(s => s.StartStructure == structure || s.EndStructure == structure)
                        .Select(s => new InvertProfileGeometry.Vertex(s.StartStructure == structure ? s.A : s.B,
                            s.StartStructure == structure ? s.InvertA : s.InvertB)).ToList();
                    if (levels.Max(p => p.Elevation) - levels.Min(p => p.Elevation) > Tol)
                        outputs.Add(new List<Point2d> { ProfilePoint(view, levels[0].Station, levels.Max(p => p.Elevation)),
                            ProfilePoint(view, levels[0].Station, levels.Min(p => p.Elevation)) });
                }
            }
            if (outputs.Count == 0) throw new InvalidOperationException("No pipe spans found in the checked views.");
            ObjectId layerId = OutputLayer(doc.Database, tr, options.Layer);
            var space = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(doc.Database), OpenMode.ForWrite);
            foreach (var points in outputs)
            {
                var polyline = new Polyline(); polyline.SetDatabaseDefaults(doc.Database); polyline.LayerId = layerId;
                for (int i = 0; i < points.Count; i++) polyline.AddVertexAt(i, points[i], 0, 0, 0);
                space.AppendEntity(polyline); tr.AddNewlyCreatedDBObject(polyline, true);
            }
            tr.Commit();
            CeMessageDialog.Show("Pipe inverts", outputs.Count + " invert polyline(s) drawn on layer " + options.Layer + ".");
        }
        private static ObjectId OutputLayer(Database db, Transaction tr, string name)
        {
            SymbolUtilityServices.ValidateSymbolName(name, false);
            var layers = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (layers.Has(name))
            {
                var existing = (LayerTableRecord)tr.GetObject(layers[name], OpenMode.ForRead);
                if (existing.IsLocked || existing.IsOff || existing.IsFrozen || existing.IsDependent)
                    throw new InvalidOperationException("Choose an unlocked, visible local output layer.");
                return existing.ObjectId;
            }
            layers.UpgradeOpen();
            var layer = new LayerTableRecord { Name = name };
            var id = layers.Add(layer); tr.AddNewlyCreatedDBObject(layer, true); return id;
        }

        private sealed class Target
        {
            internal ObjectId View;
            internal List<InvertProfileGeometry.Vertex> Points;
        }
        private static List<Target> ReadTargets(Transaction tr, PipeInvertOptions options)
        {
            var targets = new List<Target>();
            foreach (ObjectId id in options.Targets)
            {
                var line = tr.GetObject(id, OpenMode.ForRead) as Polyline;
                if (line == null || line.Closed || line.NumberOfVertices < 2 || Math.Abs(line.Normal.Z - 1) > Tol)
                    throw new InvalidOperationException("Targets must be open, planar lightweight polylines.");
                if (options.Layer != "<All layers>" && line.Layer != options.Layer)
                    throw new InvalidOperationException("A selected target does not match the chosen layer filter. Reselect targets.");
                var matches = new List<Target>();
                foreach (ObjectId viewId in options.Views)
                {
                    var view = (ProfileView)tr.GetObject(viewId, OpenMode.ForRead);
                    var vertices = new List<InvertProfileGeometry.Vertex>();
                    for (int i = 0; i < line.NumberOfVertices; i++)
                    {
                        if (Math.Abs(line.GetBulgeAt(i)) > Tol) throw new InvalidOperationException("Targets must use straight segments; arcs are unsupported.");
                        Point3d p = line.GetPoint3dAt(i); double station = 0, elevation = 0;
                        if (!view.FindStationAndElevationAtXY(p.X, p.Y, ref station, ref elevation)) break;
                        vertices.Add(new InvertProfileGeometry.Vertex(station, elevation));
                    }
                    if (vertices.Count == line.NumberOfVertices)
                        matches.Add(new Target { View = viewId, Points = InvertProfileGeometry.Normalize(vertices) });
                }
                if (matches.Count != 1) throw new InvalidOperationException("Polyline " + id.Handle +
                    " must lie wholly inside exactly one checked profile view. Check overlapping view extents.");
                targets.Add(matches[0]);
            }
            return targets;
        }

        private sealed class PipeChange
        {
            internal Span Span;
            internal double A, B;
            internal Point3d Start, End;
        }
        private sealed class StructureChange
        {
            internal Structure Part;
            internal double Sump, Rim;
        }
        private static void Update(Document doc, Transaction tr, PipeInvertOptions options,
            IDictionary<ObjectId, Part> parts, IList<Part> selected)
        {
            var targets = ReadTargets(tr, options);
            var changes = new Dictionary<ObjectId, PipeChange>();
            foreach (Pipe pipe in selected.OfType<Pipe>())
                foreach (ObjectId viewId in options.Views.Where(v => DisplayedIn(pipe, new[] { v })))
                {
                    var span = ReadSpan(pipe, (ProfileView)tr.GetObject(viewId, OpenMode.ForRead), tr);
                    var matching = targets.Where(t => t.View == viewId && InvertProfileGeometry.Covers(t.Points, span.A, span.B)).ToList();
                    if (matching.Count == 0) continue; // another checked view may own this run
                    if (matching.Count > 1) throw new InvalidOperationException("Overlapping targets cover pipe " + pipe.Name + ". Select one target for that span.");
                    var fit = InvertProfileGeometry.FitPipe(matching[0].Points, span.A, span.B);
                    var a = new InvertProfileGeometry.Vertex(span.A, fit.Item1); var b = new InvertProfileGeometry.Vertex(span.B, fit.Item2);
                    var change = new PipeChange { Span = span, A = fit.Item1, B = fit.Item2,
                        Start = new Point3d(span.OriginalStart.X, span.OriginalStart.Y, InvertProfileGeometry.Interpolate(a, b, span.EndpointA) + span.Radius),
                        End = new Point3d(span.OriginalEnd.X, span.OriginalEnd.Y, InvertProfileGeometry.Interpolate(a, b, span.EndpointB) + span.Radius) };
                    if (changes.TryGetValue(pipe.ObjectId, out var previous) &&
                        (previous.Start.DistanceTo(change.Start) > Tol || previous.End.DistanceTo(change.End) > Tol))
                        throw new InvalidOperationException("Conflicting targets in different views for pipe " + pipe.Name + ".");
                    changes[pipe.ObjectId] = change;
                }
            var missing = selected.OfType<Pipe>().Where(p => !changes.ContainsKey(p.ObjectId)).ToList();
            if (missing.Count > 0) throw new InvalidOperationException("No target fully covers selected pipe(s): " + string.Join(", ", missing.Select(p => p.Name).Take(15)));
            var structures = new HashSet<ObjectId>(selected.OfType<Structure>().Select(s => s.ObjectId));
            if (options.ConnectedStructures)
                foreach (var change in changes.Values)
                    foreach (var id in new[] { change.Span.StartStructure, change.Span.EndStructure })
                        if (!id.IsNull) structures.Add(id);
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
                    { double value = start ? change.A : change.B; connectedInverts.Add(value); moved.Add(value); }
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
                if (connectedInverts.Any(v => v < sump - Tol))
                    throw new InvalidOperationException("Structure " + structure.Name + " has an unselected/lower connected pipe below the target sump. Include that pipe or lower the target.");
                structureChanges.Add(new StructureChange { Part = structure, Sump = sump,
                    Rim = structure.RimElevation + (options.MoveRims ? sump - structure.SumpElevation : 0) });
            }
            if (changes.Count + structureChanges.Count == 0) throw new InvalidOperationException("No changes matched the selected targets.");
            string preview = string.Join("\n", changes.Values.Select(c => string.Format(CultureInfo.InvariantCulture,
                "{0}: start {1:F3} -> {2:F3}; end {3:F3} -> {4:F3}", c.Span.Pipe.Name, c.Span.InvertA, c.A, c.Span.InvertB, c.B)).Take(45));
            preview += "\n\nPipes: " + changes.Count + "; structures: " + structureChanges.Count +
                ".\nSlopes will follow the target; structure drops are retained. Sump offset: " + options.SumpOffset +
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
