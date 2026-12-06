using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Civil.ApplicationServices;
using Autodesk.Civil.DatabaseServices;
using AcApplication = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using CivilNetwork = Autodesk.Civil.DatabaseServices.Network;
using CivilPipe = Autodesk.Civil.DatabaseServices.Pipe;
using CivilStructure = Autodesk.Civil.DatabaseServices.Structure;

[assembly: CommandClass(typeof(CETools.Civil3D.PipeInvertProfilePolylineCommands))]

namespace CETools.Civil3D
{
    /// <summary>
    /// Creates profile-view polylines representing selected gravity pipe inverts.
    /// Pipe endpoints are located at connected structure centres. Connected
    /// pipes with different invert levels receive vertical drop connectors.
    /// </summary>
    public sealed class PipeInvertProfilePolylineCommands
    {
        private static string _lastOutputLayer = "CE-PIPE-INVERT-PROFILE";
        private static string _lastPipeScope = "Select";

        [CommandMethod("CE_TOOLS", "CE_PIPEINVERTPROFILE",
            CommandFlags.Modal | CommandFlags.UsePickSet | CommandFlags.Redraw)]
        public void CreatePipeInvertProfile()
        {
            Document doc = AcApplication.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            Editor ed = doc.Editor;
            Database db = doc.Database;
            CivilDocument civil = CivilDocument.GetCivilDocument(db);

            // Standard CE popup: checked views, pipe scope, layer and themed controls.
            var options = new PipeInvertOptions { SeparateSegments = true,
                AllParts = _lastPipeScope.Equals("All", StringComparison.OrdinalIgnoreCase),
                Layer = _lastOutputLayer };
            if (!PipeInvertCommands.CollectOptions(doc, options, false)) return;
            _lastPipeScope = options.AllParts ? "All" : "Select";
            _lastOutputLayer = options.Layer;
            var viewIds = options.Views.ToList();

            bool all = _lastPipeScope.Equals("All", StringComparison.OrdinalIgnoreCase);

            var networkPipeIds = new HashSet<ObjectId>();
            if (all)
            {
                foreach (ObjectId networkId in civil.GetPipeNetworkIds())
                {
                    using (Transaction tr = db.TransactionManager.StartTransaction())
                    {
                        CivilNetwork network = tr.GetObject(networkId, OpenMode.ForRead, false) as CivilNetwork;
                        if (network != null)
                            foreach (ObjectId pipeId in network.GetPipeIds()) networkPipeIds.Add(pipeId);
                    }
                }
            }
            else
            {
                networkPipeIds.UnionWith(options.Parts);
            }

            int pipeCount = 0, dropCount = 0, skipped = 0;
            var reports = new List<string>();
            using (DocumentLock docLock = doc.LockDocument())
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                if (!all)
                    networkPipeIds = PipeInvertProfileScope.ResolvePipes(options.Parts,
                        id => tr.GetObject(id, OpenMode.ForRead, false) is CivilPipe,
                        id => {
                            var structure = tr.GetObject(id, OpenMode.ForRead, false) as CivilStructure;
                            return structure == null ? new List<ObjectId>() : SewerPipeConnections.PipeIds(structure);
                        });
                if (networkPipeIds.Count == 0)
                {
                    CeMessageDialog.Show("Pipe invert profile", "No pipes were found. Select pipes, their labels, or structures with connected pipes in the checked profile views.");
                    return;
                }
                var displayedViews = new Dictionary<ObjectId, List<ObjectId>>();
                foreach (ObjectId pipeId in networkPipeIds)
                {
                    var pipe = tr.GetObject(pipeId, OpenMode.ForRead, false) as CivilPipe;
                    if (pipe == null) continue;
                    try { displayedViews[pipeId] = pipe.GetProfileViewsDisplayingMe().Cast<ObjectId>().ToList(); }
                    catch { displayedViews[pipeId] = new List<ObjectId>(); }
                }
                EnsureLayer(db, tr, _lastOutputLayer);
                BlockTableRecord space = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);

                foreach (ObjectId viewId in viewIds)
                {
                    ProfileView view = tr.GetObject(viewId, OpenMode.ForRead, false) as ProfileView;
                    if (view == null)
                    {
                        reports.Add("View " + viewId.Handle + ": unavailable; no output.");
                        continue;
                    }
                    int viewPipes = pipeCount, viewDrops = dropCount, viewSkipped = skipped;
                    int filtered = 0;
                    var failures = new List<string>();
                    ObjectId alignmentId = view.AlignmentId;
                    Alignment alignment = tr.GetObject(alignmentId, OpenMode.ForRead, false) as Alignment;
                    if (alignment == null)
                    {
                        reports.Add(view.Name + ": no usable alignment; no output.");
                        continue;
                    }

                    var selectedPipes = new List<CivilPipe>();
                    foreach (ObjectId pipeId in networkPipeIds)
                    {
                        CivilPipe pipe = tr.GetObject(pipeId, OpenMode.ForRead, false) as CivilPipe;
                        if (pipe == null) continue;
                        ObjectId refAlignment = ObjectId.Null;
                        try { refAlignment = pipe.RefAlignmentId; } catch { }
                        List<ObjectId> displayed;
                        displayedViews.TryGetValue(pipeId, out displayed);
                        if (!PipeInvertProfileScope.MatchesView(displayed, viewId,
                            !refAlignment.IsNull && refAlignment == alignmentId)) { filtered++; continue; }
                        selectedPipes.Add(pipe);
                    }

                    var structureLevels = new Dictionary<ObjectId, List<double>>();
                    foreach (CivilPipe pipe in selectedPipes)
                    {
                        CivilStructure start = pipe.StartStructureId.IsNull ? null :
                            tr.GetObject(pipe.StartStructureId, OpenMode.ForRead, false) as CivilStructure;
                        CivilStructure end = pipe.EndStructureId.IsNull ? null :
                            tr.GetObject(pipe.EndStructureId, OpenMode.ForRead, false) as CivilStructure;
                        // A free pipe end has no structure centre; use its own XY.
                        Point3d startPosition = start == null ? pipe.StartPoint : start.Position;
                        Point3d endPosition = end == null ? pipe.EndPoint : end.Position;

                        double startInvert = pipe.StartPoint.Z - pipe.InnerHeight * 0.5;
                        double endInvert = pipe.EndPoint.Z - pipe.InnerHeight * 0.5;
                        double startStation = 0.0, startOffset = 0.0, endStation = 0.0, endOffset = 0.0;
                        try
                        {
                            alignment.StationOffset(startPosition.X, startPosition.Y,
                                ref startStation, ref startOffset);
                            alignment.StationOffset(endPosition.X, endPosition.Y,
                                ref endStation, ref endOffset);
                        }
                        catch { skipped++; failures.Add("Pipe " + pipe.Handle + ": cannot project endpoints onto alignment."); continue; }

                        double x1 = 0, y1 = 0, x2 = 0, y2 = 0;
                        try
                        {
                            if (!view.FindXYAtStationAndElevation(startStation, startInvert, ref x1, ref y1) ||
                                !view.FindXYAtStationAndElevation(endStation, endInvert, ref x2, ref y2))
                                throw new InvalidOperationException("Endpoint outside the profile grid.");
                        }
                        catch { skipped++; failures.Add("Pipe " + pipe.Handle + ": invert cannot be plotted in this view; check station/elevation limits."); continue; }

                        Polyline pline = new Polyline(2);
                        pline.AddVertexAt(0, new Point2d(x1, y1), 0, 0, 0);
                        pline.AddVertexAt(1, new Point2d(x2, y2), 0, 0, 0);
                        pline.Layer = _lastOutputLayer;
                        pline.ColorIndex = 3;
                        space.AppendEntity(pline);
                        tr.AddNewlyCreatedDBObject(pline, true);
                        pipeCount++;

                        AddLevel(structureLevels, pipe.StartStructureId, startInvert);
                        AddLevel(structureLevels, pipe.EndStructureId, endInvert);
                    }

                    foreach (KeyValuePair<ObjectId, List<double>> entry in structureLevels)
                    {
                        List<double> levels = entry.Value
                            .OrderByDescending(v => v).ToList();
                        if (levels.Count < 2) continue;
                        double upper = levels[0], lower = levels[levels.Count - 1];
                        if (upper - lower < 1e-4) continue;

                        CivilStructure structure = tr.GetObject(entry.Key, OpenMode.ForRead, false) as CivilStructure;
                        if (structure == null) continue;
                        double station = 0.0, offset = 0.0;
                        try
                        {
                            alignment.StationOffset(structure.Position.X, structure.Position.Y,
                                ref station, ref offset);
                        }
                        catch { skipped++; failures.Add("Structure " + structure.Handle + ": cannot project drop onto alignment."); continue; }

                        double xt = 0, yt = 0, xb = 0, yb = 0;
                        try
                        {
                            if (!view.FindXYAtStationAndElevation(station, upper, ref xt, ref yt) ||
                                !view.FindXYAtStationAndElevation(station, lower, ref xb, ref yb))
                                throw new InvalidOperationException("Drop outside the profile grid.");
                        }
                        catch { skipped++; failures.Add("Structure " + structure.Handle + ": drop cannot be plotted in this view; check station/elevation limits."); continue; }

                        Polyline drop = new Polyline(2);
                        drop.AddVertexAt(0, new Point2d(xt, yt), 0, 0, 0);
                        drop.AddVertexAt(1, new Point2d(xb, yb), 0, 0, 0);
                        drop.Layer = _lastOutputLayer;
                        drop.ColorIndex = 1;
                        space.AppendEntity(drop);
                        tr.AddNewlyCreatedDBObject(drop, true);
                        dropCount++;
                    }
                    reports.Add(string.Format("{0}: {1} matching pipes; {2} segments, {3} drops; {4} outside this view, {5} projection failures.",
                        view.Name, selectedPipes.Count, pipeCount - viewPipes, dropCount - viewDrops, filtered, skipped - viewSkipped));
                    reports.AddRange(failures);
                }
                if (pipeCount > 0 || dropCount > 0) tr.Commit();
            }

            foreach (string report in reports) ed.WriteMessage("\n" + report);
            if (pipeCount == 0)
                CeMessageDialog.Show("Pipe invert profile", "No pipe invert polylines were created.\n\n" + string.Join("\n", reports) +
                    "\n\nCheck the selected parts and each view's station/elevation limits. Full details are in command history.");
            ed.WriteMessage("\nCE_PIPEINVERTPROFILE: created {0} pipe invert polylines and {1} vertical drop connectors. Skipped {2} pipe(s)/point(s). Output layer: {3}.",
                pipeCount, dropCount, skipped, _lastOutputLayer);
        }

        private static void AddLevel(Dictionary<ObjectId, List<double>> map, ObjectId id, double z)
        {
            if (id.IsNull) return;
            List<double> values;
            if (!map.TryGetValue(id, out values))
            {
                values = new List<double>();
                map.Add(id, values);
            }
            values.Add(z);
        }

        private static void EnsureLayer(Database db, Transaction tr, string layerName)
        {
            LayerTable layers = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (layers.Has(layerName)) return;
            layers.UpgradeOpen();
            LayerTableRecord layer = new LayerTableRecord { Name = layerName, Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByAci, 3) };
            layers.Add(layer);
            tr.AddNewlyCreatedDBObject(layer, true);
        }

    }
}
