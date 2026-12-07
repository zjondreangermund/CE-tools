using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.PlottingServices;
using Autodesk.AutoCAD.Runtime;
using AcApplication = Autodesk.AutoCAD.ApplicationServices.Core.Application;

[assembly: CommandClass(typeof(CETools.Civil3D.ShadedPdfCommands))]

namespace CETools.Civil3D
{
    public sealed class ShadedPdfCommands
    {
        private static string lastStyle = "Conceptual", lastFolder;
        private static short lastDpi = 300;

        [CommandMethod("CE_TOOLS", "CE_SHADEDPDF", CommandFlags.Modal | CommandFlags.Redraw)]
        public void ExportShadedLayouts()
        {
            Document doc = AcApplication.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try { Run(doc); }
            catch (System.Exception ex) { CeMessageDialog.Show("Conceptual / Realistic PDF", ex.Message); }
        }

        private static void Run(Document doc)
        {
            Database db = doc.Database;
            var layoutIds = new Dictionary<string, ObjectId>(StringComparer.OrdinalIgnoreCase);
            List<string> names;
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var dictionary = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                var layouts = dictionary.Cast<DBDictionaryEntry>().Select(e => (Layout)tr.GetObject(e.Value, OpenMode.ForRead))
                    .Where(l => !l.ModelType).OrderBy(l => l.TabOrder).ToList();
                foreach (var layout in layouts) layoutIds.Add(layout.LayoutName, layout.ObjectId);
                names = layouts.Select(l => l.LayoutName).ToList();
            }
            if (names.Count == 0) throw new InvalidOperationException("Create a paper-space layout with model viewports first.");
            var validator = PlotSettingsValidator.Current;
            List<string> devices;
            using (var settings = new PlotSettings(false))
            {
                validator.RefreshLists(settings);
                devices = validator.GetPlotDeviceList().Cast<string>()
                    .Where(n => n.EndsWith(".pc3", StringComparison.OrdinalIgnoreCase) && n.IndexOf("PDF", StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            }
            string originalLayout = LayoutManager.Current.CurrentLayout;
            bool originalModel = db.TileMode;
            object originalViewport = AcApplication.GetSystemVariable("CVPORT");
            var options = new ShadedPdfOptions { Style = lastStyle, Dpi = lastDpi,
                Device = devices.FirstOrDefault(n => n.Equals("AutoCAD PDF (High Quality Print).pc3", StringComparison.OrdinalIgnoreCase)) ??
                    devices.FirstOrDefault(n => n.Equals("DWG To PDF.pc3", StringComparison.OrdinalIgnoreCase)) ?? devices.FirstOrDefault(),
                Folder = lastFolder ?? (string.IsNullOrWhiteSpace(Path.GetDirectoryName(doc.Name))
                    ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : Path.GetDirectoryName(doc.Name)) };
            options.Layouts.Add(layoutIds.ContainsKey(originalLayout) ? originalLayout : names[0]);
            using (var dialog = new ShadedPdfDialog(options, names, devices))
                if (Autodesk.AutoCAD.ApplicationServices.Application.ShowModalDialog(dialog) != System.Windows.Forms.DialogResult.OK) return;
            if (options.ExportPdf && PlotFactory.ProcessPlotState != ProcessPlotState.NotPlotting)
                throw new InvalidOperationException("Another plot is running. Finish it before exporting shaded PDFs.");
            lastStyle = options.Style; lastDpi = options.Dpi; lastFolder = options.Folder;
            var selected = names.Where(options.Layouts.Contains).ToList();
            var messages = new List<string>();
            var media = new Dictionary<string, string>();
            // Preflight every sheet before changing the display or creating files.
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var styles = (DBDictionary)tr.GetObject(db.VisualStyleDictionaryId, OpenMode.ForRead);
                if (!styles.Contains(options.Style))
                    throw new InvalidOperationException("The drawing has no " + options.Style + " visual style. Restore it using VISUALSTYLES, then retry.");
                ObjectId styleId = styles.GetAt(options.Style);
                foreach (string name in selected)
                {
                    var layout = (Layout)tr.GetObject(layoutIds[name], OpenMode.ForRead);
                    if (options.ExportPdf)
                        using (var settings = PdfSettings(layout, options, null)) media.Add(name, settings.CanonicalMediaName);
                }
                foreach (string name in selected)
                {
                    var layout = (Layout)tr.GetObject(layoutIds[name], OpenMode.ForWrite);
                    // Let each viewport's explicit style control shaded plotting.
                    layout.SetShadePlot(PlotSettingsShadePlotType.AsDisplayed, ObjectId.Null);
                    layout.ShadePlotResLevel = ShadePlotResLevel.Custom; layout.ShadePlotCustomDpi = options.Dpi;
                    layout.PlotPlotStyles = options.UsePlotStyles; layout.ShowPlotStyles = options.UsePlotStyles;
                    var paper = (BlockTableRecord)tr.GetObject(layout.BlockTableRecordId, OpenMode.ForRead);
                    int count = 0;
                    foreach (ObjectId id in paper)
                    {
                        var viewport = tr.GetObject(id, OpenMode.ForRead) as Viewport;
                        if (viewport == null || viewport.Number == 1) continue;
                        viewport.UpgradeOpen();
                        viewport.VisualStyleId = styleId;
                        viewport.SetShadePlot(ShadePlotType.VisualStyle, styleId);
                        viewport.HiddenLinesRemoved = false;
                        viewport.RecordGraphicsModified(true);
                        count++;
                    }
                    messages.Add(name + ": " + count + " viewports set to " + options.Style + (count == 0 ? " (no model viewports)." : "."));
                }
                tr.Commit();
            }
            doc.Editor.Regen();
            AcApplication.UpdateScreen();
            if (!options.ExportPdf)
            {
                Report(doc, messages, 0, false); return;
            }

            string folder = Path.GetFullPath(options.Folder);
            Directory.CreateDirectory(folder);
            var used = new HashSet<string>(Directory.EnumerateFiles(folder).Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
            string staging = Path.Combine(folder, ".ce-shaded-pdf-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            object oldBackgroundPlot = AcApplication.GetSystemVariable("BACKGROUNDPLOT");
            int exported = 0;
            bool cancelled = false;
            try
            {
                AcApplication.SetSystemVariable("BACKGROUNDPLOT", 0);
                foreach (string name in selected)
                {
                    string file = ShadedPdfPolicy.ReserveName(Path.GetFileNameWithoutExtension(doc.Name), name, options.Style, used);
                    string temporary = Path.Combine(staging, file);
                    try
                    {
                        LayoutManager.Current.CurrentLayout = name;
                        doc.Editor.SwitchToPaperSpace();
                        doc.Editor.Regen();
                        using (var tr = db.TransactionManager.StartTransaction())
                        {
                            var layout = (Layout)tr.GetObject(layoutIds[name], OpenMode.ForRead);
                            using (var settings = PdfSettings(layout, options, media[name]))
                                Plot(doc, layout.ObjectId, settings, temporary);
                        }
                        VerifyPdf(temporary);
                        // Never overwrite an existing drawing PDF, including a race
                        // with another process after the initial filename scan.
                        string destination = Path.Combine(folder, file);
                        File.Move(temporary, destination);
                        messages.Add("PDF: " + destination); exported++;
                    }
                    catch (OperationCanceledException) { cancelled = true; messages.Add(name + ": export cancelled."); break; }
                    catch (System.Exception ex) { messages.Add(name + ": PDF failed - " + ex.Message); }
                }
            }
            finally
            {
                try { AcApplication.SetSystemVariable("BACKGROUNDPLOT", oldBackgroundPlot); }
                catch (System.Exception ex) { messages.Add("Could not restore BACKGROUNDPLOT: " + ex.Message); }
                try
                {
                    LayoutManager.Current.CurrentLayout = originalLayout;
                    if (!originalModel && Convert.ToInt32(originalViewport) > 1)
                    {
                        doc.Editor.SwitchToModelSpace();
                        AcApplication.SetSystemVariable("CVPORT", originalViewport);
                    }
                    doc.Editor.Regen();
                }
                catch (System.Exception ex) { messages.Add("Could not restore the original active layout/viewport: " + ex.Message); }
                try { Directory.Delete(staging, true); }
                catch (System.Exception ex) { messages.Add("Temporary plot folder could not be removed: " + staging + " (" + ex.Message + ")"); }
            }
            Report(doc, messages, exported, cancelled);
        }

        private static PlotSettings PdfSettings(Layout layout, ShadedPdfOptions options, string knownMedia)
        {
            var settings = new PlotSettings(false);
            try
            {
                settings.CopyFrom(layout);
                var validator = PlotSettingsValidator.Current;
                Point2d size = layout.PlotPaperSize;
                validator.SetPlotConfigurationName(settings, options.Device, null);
                validator.RefreshLists(settings);
                string match = knownMedia;
                if (match == null)
                {
                    var names = validator.GetCanonicalMediaNameList(settings).Cast<string>()
                        .OrderBy(n => n.Equals(layout.CanonicalMediaName, StringComparison.OrdinalIgnoreCase) ? 0 : 1);
                    foreach (string name in names)
                    {
                        try
                        {
                            validator.SetCanonicalMediaName(settings, name);
                            Point2d candidate = settings.PlotPaperSize;
                            if (ShadedPdfPolicy.SamePaper(size.X, size.Y, candidate.X, candidate.Y)) { match = name; break; }
                        }
                        catch (Autodesk.AutoCAD.Runtime.Exception) { }
                    }
                }
                if (match == null) throw new InvalidOperationException("Layout " + layout.LayoutName + ": the PDF plotter has no exact matching paper size. Set up the correct PDF page size first; no sheet was resized.");
                validator.SetCanonicalMediaName(settings, match);
                validator.SetPlotRotation(settings, layout.PlotRotation);
                validator.SetPlotPaperUnits(settings, layout.PlotPaperUnits);
                validator.SetPlotType(settings, Autodesk.AutoCAD.DatabaseServices.PlotType.Layout);
                validator.SetUseStandardScale(settings, true);
                validator.SetStdScaleType(settings, StdScaleType.StdScale1To1);
                settings.SetShadePlot(PlotSettingsShadePlotType.AsDisplayed, ObjectId.Null);
                settings.ShadePlotResLevel = ShadePlotResLevel.Custom; settings.ShadePlotCustomDpi = options.Dpi;
                settings.PlotPlotStyles = options.UsePlotStyles;
                return settings;
            }
            catch { settings.Dispose(); throw; }
        }

        private static void Plot(Document doc, ObjectId layoutId, PlotSettings settings, string file)
        {
            using (var info = new PlotInfo { Layout = layoutId, OverrideSettings = settings })
            using (var validator = new PlotInfoValidator { MediaMatchingPolicy = MatchingPolicy.MatchDisabled })
            using (var engine = PlotFactory.CreatePublishEngine())
            using (var progress = new PlotProgressDialog(false, 1, true))
            {
                validator.Validate(info);
                progress.OnBeginPlot(); progress.IsVisible = true;
                engine.BeginPlot(progress, null);
                engine.BeginDocument(info, doc.Name, null, 1, true, file);
                progress.OnBeginSheet();
                using (var page = new PlotPageInfo())
                {
                    engine.BeginPage(page, info, true, null);
                    engine.BeginGenerateGraphics(null); engine.EndGenerateGraphics(null);
                    engine.EndPage(null);
                }
                progress.OnEndSheet();
                engine.EndDocument(null); engine.EndPlot(null); progress.OnEndPlot();
                if (progress.IsPlotCancelled || progress.IsSheetCancelled) throw new OperationCanceledException();
            }
        }

        private static void VerifyPdf(string file)
        {
            using (var stream = File.OpenRead(file))
            {
                byte[] header = new byte[5];
                if (stream.Length < 10 || stream.Read(header, 0, 5) != 5 || System.Text.Encoding.ASCII.GetString(header) != "%PDF-")
                    throw new InvalidOperationException("The PDF driver did not produce a valid PDF file.");
            }
        }

        private static void Report(Document doc, IList<string> messages, int exported, bool cancelled)
        {
            foreach (string message in messages) doc.Editor.WriteMessage("\nCE_SHADEDPDF: " + message);
            string summary = "Layout display updated. PDFs exported: " + exported + (cancelled ? " (cancelled)." : ".");
            CeMessageDialog.Show("Conceptual / Realistic PDF", summary + "\n\n" + string.Join("\n", messages.Take(12)) +
                (messages.Count > 12 ? "\nFurther details are in command history." : ""));
        }
    }
}
