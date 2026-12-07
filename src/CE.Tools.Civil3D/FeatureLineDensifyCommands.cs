using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using CivilFeatureLine = Autodesk.Civil.DatabaseServices.FeatureLine;
using AcApplication = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(CETools.Civil3D.FeatureLineDensifyCommands))]

namespace CETools.Civil3D
{
    /// <summary>Fixed horizontal-chainage densification, preserving native feature-line identity.</summary>
    public sealed class FeatureLineDensifyCommands
    {
        private static double _lastInterval = 0.50;
        private const double PointTolerance = FeatureLineDensifyGeometry.Tolerance;

        [CommandMethod("CE_TOOLS", "CE_DENSIFYFEATURELINES", CommandFlags.Modal | CommandFlags.UsePickSet | CommandFlags.Redraw)]
        public void Execute()
        {
            Document document = AcApplication.DocumentManager.MdiActiveDocument;
            if (document == null) return;
            Editor editor = document.Editor;
            var settings = new ProductionSettingsDialogModel("CE Tools - Densify Feature Lines",
                "Insert points at fixed horizontal chainages from the start of each feature line, including arc lengths. " +
                "Existing vertices remain; those between interval positions create shorter gaps. In PI mode, elevation-only points at interval positions become PIs.");
            settings.AddPositiveDouble("Interval", "01 Spacing", "Vertex interval / distance (m)", _lastInterval,
                "Exact interval in metres: for 0.5 m, target 0.5, 1.0, 1.5... from each feature-line start. The final remainder can be shorter.");
            string units = document.Database.Insunits == UnitsValue.Feet ? "Feet" : document.Database.Insunits == UnitsValue.Millimeters ? "Millimetres" : document.Database.Insunits == UnitsValue.Inches ? "Inches" : "Metres";
            settings.AddChoice("Units", "01 Spacing", "Drawing coordinate units", units,
                "Converts the metre interval into the drawing's coordinate units. Confirm this for drawings with unspecified insertion units.", new[] { "Metres", "Millimetres", "Feet", "Inches" });
            settings.AddChoice("PointType", "02 Point type", "Insert point type", "PI vertices",
                "PI mode creates real geometry vertices and promotes coincident elevation-only points. Arc bulges, existing XYZ and relative elevations are checked before committing. Elevation-only mode keeps geometry point types unchanged.",
                new[] { "PI vertices", "Elevation points (preserve plan geometry)" });
            if (!DisciplineWorkflowDialogs.EditSettings(settings)) return;
            double metres = settings.Double("Interval", _lastInterval);
            double interval = metres * FeatureLineIntervalPlanner.DrawingUnitsPerMetre(settings.Text("Units"));
            if (!FeatureLineIntervalPlanner.Finite(interval) || interval <= PointTolerance)
            { editor.WriteMessage("\nChoose a finite distance greater than the point tolerance."); return; }
            _lastInterval = metres;
            bool piVertices = settings.Text("PointType") == "PI vertices";
            var selection = editor.GetSelection(new PromptSelectionOptions { MessageForAdding = "\nSelect editable Civil 3D feature lines to densify: ", AllowDuplicates = false, RejectObjectsFromNonCurrentSpace = true });
            if (selection.Status != PromptStatus.OK || selection.Value == null) return;
            var plans = new List<FeatureLineDensifyGeometry>();
            int skipped = 0, eligible = 0;
            bool committed = false;
            try
            {
                using (var tr = document.Database.TransactionManager.StartTransaction())
                {
                    foreach (ObjectId id in selection.Value.GetObjectIds().Distinct())
                    {
                        var line = tr.GetObject(id, OpenMode.ForRead, false) as CivilFeatureLine;
                        if (!IsEditable(tr, line)) { skipped++; continue; }
                        eligible++;
                        FeatureLineDensifyGeometry plan;
                        try { plan = new FeatureLineDensifyGeometry(line, interval, piVertices); }
                        catch (System.Exception ex) { throw new InvalidOperationException("Feature line " + line.Handle + ": " + ex.Message, ex); }
                        plans.Add(plan);
                        if (plans.Sum(p => p.Count) > FeatureLineIntervalPlanner.MaximumTargets)
                            throw new InvalidOperationException("This selection exceeds 100,000 changes. Increase spacing or split the selection.");
                    }
                }
                int changes = plans.Sum(p => p.Count), promoted = plans.Sum(p => p.Promotions);
                if (changes == 0)
                { editor.WriteMessage("\nAll requested interval positions already have the selected point type. Eligible feature lines={0}; skipped={1}.", eligible, skipped); return; }
                if (!DisciplineWorkflowDialogs.Confirm("CE Tools - Densify Feature Lines",
                    "Eligible feature lines: " + eligible + "\nNew points: " + (changes - promoted) + "\nElevation points to promote to PIs: " + promoted +
                    "\nHorizontal interval: " + metres.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " m\nType: " + (piVertices ? "PI vertices" : "Elevation points") +
                    "\n\nExisting XYZ and curved plan geometry are retained. Existing off-grid vertices and the final remainder can produce shorter gaps. Continue?")) return;
                int changed = 0;
                using (var tr = document.Database.TransactionManager.StartTransaction())
                {
                    foreach (var plan in plans)
                    {
                        var line = tr.GetObject(plan.Id, OpenMode.ForRead, false) as CivilFeatureLine;
                        if (!IsEditable(tr, line)) throw new InvalidOperationException("A previewed feature line is no longer editable. Run Densify again.");
                        try { plan.Apply(line); }
                        catch (System.Exception ex) { throw new InvalidOperationException("Feature line " + line.Handle + ": " + ex.Message, ex); }
                        if (plan.Count > 0) changed++;
                    }
                    tr.Commit(); committed = true;
                }
                editor.Regen();
                editor.WriteMessage("\nCE_DENSIFYFEATURELINES completed. Feature lines changed={0}; new {1}={2}; promoted elevation points={3}; skipped={4}; horizontal interval={5:G} m.",
                    changed, piVertices ? "PI vertices" : "elevation points", changes - promoted, promoted, skipped, metres);
            }
            catch (System.Exception ex) { editor.WriteMessage((committed ? "\nCE_DENSIFYFEATURELINES changes were committed; display refresh failed: " : "\nCE_DENSIFYFEATURELINES stopped; no densification changes were committed: ") + ex.Message); }
            finally { foreach (var plan in plans) plan.Dispose(); }
        }
        private static bool IsEditable(Transaction transaction, CivilFeatureLine line)
        {
            if (line == null || line.IsErased || line.IsReferenceObject || !line.IsEditable) return false;
            var layer = transaction.GetObject(line.LayerId, OpenMode.ForRead, false) as LayerTableRecord;
            return layer != null && !layer.IsLocked;
        }
    }
}
