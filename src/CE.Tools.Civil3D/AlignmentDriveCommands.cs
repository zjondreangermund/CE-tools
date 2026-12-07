using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using Autodesk.AutoCAD.Windows;
using Autodesk.Civil.ApplicationServices;
using CivilAlignment = Autodesk.Civil.DatabaseServices.Alignment;
using CivilProfile = Autodesk.Civil.DatabaseServices.Profile;
using CivilSurface = Autodesk.Civil.DatabaseServices.Surface;
using AcApplication = Autodesk.AutoCAD.ApplicationServices.Core.Application;
using MenuApplication = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: CommandClass(typeof(CETools.Civil3D.AlignmentDriveCommands))]

namespace CETools.Civil3D
{
    public sealed class AlignmentDriveCommands
    {
        private static ContextMenuExtension menu;
        private static RXClass alignmentClass;
        private static AlignmentDriveSession session;
        internal static void Initialize()
        {
            if (menu != null) return;
            try
            {
                alignmentClass = RXObject.GetClass(typeof(CivilAlignment));
                menu = new ContextMenuExtension { Title = "CE Tools" };
                var item = new MenuItem("Drive - CE Realistic");
                item.Click += (s, e) => AcApplication.DocumentManager.MdiActiveDocument?.SendStringToExecute("CE_ROADDRIVE ", true, false, false);
                menu.MenuItems.Add(item); MenuApplication.AddObjectContextMenuExtension(alignmentClass, menu);
            }
            catch (System.Exception ex) { menu?.Dispose(); menu = null; AcApplication.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nCE drive menu: " + ex.Message); }
        }
        internal static void Terminate()
        {
            session?.Stop(true); session = null;
            if (menu == null) return;
            try { MenuApplication.RemoveObjectContextMenuExtension(alignmentClass, menu); }
            finally { menu.Dispose(); menu = null; }
        }
        [CommandMethod("CE_TOOLS", "CE_ROADDRIVE", CommandFlags.Modal | CommandFlags.UsePickSet | CommandFlags.Redraw)]
        public void DriveActualDesign()
        {
            var doc = AcApplication.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try
            {
                session?.Stop(true); session = null;
                if (!doc.Database.TileMode) throw new InvalidOperationException("Open the Model tab before starting Drive. Paper-space viewport scales will not be changed.");
                var civil = CivilDocument.GetCivilDocument(doc.Database);
                var ids = new Dictionary<int, ObjectId>();
                var alignments = new List<DriveChoice>();
                var surfaces = new List<DriveChoice> { new DriveChoice { Key = -1, Name = "None - profile levels / illustrative context level" } };
                int key = 0;
                ObjectId picked = ObjectId.Null;
                var implied = doc.Editor.SelectImplied();
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                {
                    if (implied.Status == PromptStatus.OK && implied.Value != null)
                        picked = implied.Value.GetObjectIds().FirstOrDefault(id => tr.GetObject(id, OpenMode.ForRead) is CivilAlignment);
                    foreach (ObjectId id in civil.GetAlignmentIds())
                    {
                        var a = (CivilAlignment)tr.GetObject(id, OpenMode.ForRead);
                        var choice = new DriveChoice { Key = key++, Name = a.Name, Start = a.StartingStation, End = a.EndingStation }; ids.Add(choice.Key, id);
                        foreach (ObjectId profileId in a.GetProfileIds())
                        {
                            var p = (CivilProfile)tr.GetObject(profileId, OpenMode.ForRead);
                            var item = new DriveChoice { Key = key++, Name = p.Name, Start = p.StartingStation, End = p.EndingStation };
                            choice.Profiles.Add(item); ids.Add(item.Key, profileId);
                        }
                        alignments.Add(choice);
                    }
                    foreach (ObjectId id in civil.GetSurfaceIds())
                    {
                        var s = (CivilSurface)tr.GetObject(id, OpenMode.ForRead); var item = new DriveChoice { Key = key++, Name = s.Name };
                        surfaces.Add(item); ids.Add(item.Key, id);
                    }
                }
                if (alignments.Count == 0) throw new InvalidOperationException("No Civil 3D alignments were found.");
                alignments = alignments.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                var options = new DriveOptions { Alignment = alignments.FirstOrDefault(a => ids[a.Key] == picked)?.Key ?? alignments[0].Key,
                    Units = doc.Database.Insunits == UnitsValue.Feet ? "Feet" : "Metres" };
                options.ContextSurface = surfaces.FirstOrDefault(s => s.Key >= 0 && (s.Name.IndexOf("EG", StringComparison.OrdinalIgnoreCase) >= 0 || s.Name.IndexOf("existing", StringComparison.OrdinalIgnoreCase) >= 0))?.Key ?? -1;
                double start = 0, end = 0;
                while (true)
                {
                    using (var form = new DriveSetupDialog(options, alignments, surfaces))
                    {
                        var result = MenuApplication.ShowModalDialog(form);
                        if (result == System.Windows.Forms.DialogResult.Cancel) return;
                        if (form.PickAlignment)
                        {
                            var prompt = new PromptEntityOptions("\nSelect the road alignment to drive: "); prompt.SetRejectMessage("\nSelect a Civil 3D alignment."); prompt.AddAllowedClass(typeof(CivilAlignment), false);
                            var selected = doc.Editor.GetEntity(prompt);
                            if (selected.Status == PromptStatus.OK)
                            {
                                var found = alignments.FirstOrDefault(a => ids[a.Key] == selected.ObjectId);
                                if (found != null) { options.Alignment = found.Key; options.Profile = -1; options.RangeStart = options.RangeEnd = double.NaN; }
                            }
                            continue;
                        }
                        if (result != System.Windows.Forms.DialogResult.OK) return;
                        start = form.StartStation; end = form.EndStation; break;
                    }
                }
                ObjectId alignmentId = ids[options.Alignment], profile = options.Profile < 0 ? ObjectId.Null : ids[options.Profile], surface = options.Surface < 0 ? ObjectId.Null : ids[options.Surface];
                Func<DrivePath> read = () => ReadPath(doc, alignmentId, profile, surface, start, end, options);
                var path = read();
                ObjectId ground = options.ContextSurface < 0 ? ObjectId.Null : ids[options.ContextSurface];
                session = new AlignmentDriveSession(doc, path, read, ground, options);
                session.Open();
                doc.Editor.WriteMessage("\nCE_ROADDRIVE: using actual drawing geometry, alignment and selected design levels. Context and vehicle graphics are temporary review illustrations. Close the drive window to restore the view.");
            }
            catch (System.Exception ex) { session?.Stop(true); session = null; CeMessageDialog.Show("Road Drive", ex.Message); }
        }
        private static DrivePath ReadPath(Document doc, ObjectId alignmentId, ObjectId profileId, ObjectId surfaceId, double start, double end, DriveOptions options)
        {
            double count = Math.Ceiling((end - start) / (options.Spacing * options.UnitsPerMetre));
            if (!DrivePath.Finite(count) || count > 20000) throw new InvalidOperationException("This range needs more than 20,000 path samples. Choose a shorter station range or larger sampling spacing.");
            int intervals = Math.Max(2, (int)count);
            var samples = new List<DriveSample>();
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var alignment = (CivilAlignment)tr.GetObject(alignmentId, OpenMode.ForRead);
                var profile = profileId.IsNull ? null : (CivilProfile)tr.GetObject(profileId, OpenMode.ForRead);
                var surface = surfaceId.IsNull ? null : (CivilSurface)tr.GetObject(surfaceId, OpenMode.ForRead);
                if (start < alignment.StartingStation || end > alignment.EndingStation) throw new InvalidOperationException("The station range is outside the alignment.");
                for (int i = 0; i <= intervals; i++)
                {
                    double station = i == intervals ? end : start + (end - start) * i / intervals;
                    double x = 0, y = 0, z;
                    try
                    {
                        alignment.PointLocation(station, options.LaneOffset * options.UnitsPerMetre, ref x, ref y);
                        z = surface != null ? surface.FindElevationAtXY(x, y) : profile.ElevationAt(station);
                    }
                    catch (System.Exception ex) { throw new InvalidOperationException("Cannot read actual design at station " + station.ToString("0.###") + ". Check profile range, station equations and final-surface coverage at the chosen lane offset. " + ex.Message, ex); }
                    samples.Add(new DriveSample(station, new DrivePoint(x, y, z)));
                }
            }
            return new DrivePath(samples);
        }
    }
    internal sealed class AlignmentDriveSession
    {
        private readonly Document doc;
        private DrivePath path;
        private readonly Func<DrivePath> read;
        private readonly ObjectId ground;
        private readonly DriveOptions options;
        private readonly DriveControlDialog form;
        private readonly ViewTableRecord original;
        private AlignmentDriveScene scene;
        private ObjectId realistic;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private double lastTime, lastDraw, distance, pendingSeconds;
        private bool stopped, inFrame;
        internal AlignmentDriveSession(Document document, DrivePath route, Func<DrivePath> reader, ObjectId terrain, DriveOptions state)
        {
            doc = document; path = route; read = reader; ground = terrain; options = state;
            original = doc.Editor.GetCurrentView();
            form = new DriveControlDialog(options, path);
        }
        internal void Open()
        {
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var styles = (DBDictionary)tr.GetObject(doc.Database.VisualStyleDictionaryId, OpenMode.ForRead);
                if (!styles.Contains("Realistic")) throw new InvalidOperationException("Restore the drawing's Realistic visual style with VISUALSTYLES, then retry.");
                realistic = styles.GetAt("Realistic");
            }
            scene = new AlignmentDriveScene(Convert.ToInt32(AcApplication.GetSystemVariable("CVPORT")), options.UnitsPerMetre);
            doc.CommandWillStart += OnCommand;
            AcApplication.DocumentManager.DocumentToBeDeactivated += OnDeactivate;
            AcApplication.DocumentManager.DocumentToBeDestroyed += OnDestroyed;
            AcApplication.Idle += OnIdle;
            MenuApplication.ShowModelessDialog(form);
        }
        private void OnCommand(object sender, CommandEventArgs e) { form.Pause(); form.FreeNavigation = true; form.Dirty = true; pendingSeconds = 0; }
        private void OnDeactivate(object sender, DocumentCollectionEventArgs e) { if (e.Document == doc) Stop(true); }
        private void OnDestroyed(object sender, DocumentCollectionEventArgs e) { if (e.Document == doc) Stop(false); }
        private void OnIdle(object sender, EventArgs e)
        {
            if (stopped || inFrame) return;
            double now = clock.Elapsed.TotalSeconds, elapsed = Math.Min(0.2, now - lastTime); lastTime = now;
            if (AcApplication.DocumentManager.MdiActiveDocument != doc) { Stop(false); return; }
            if (!doc.Editor.IsQuiescent) { pendingSeconds = 0; return; }
            if (form.FinishRequested) { Stop(true); return; }
            if (!doc.Database.TileMode) { Stop(false); return; }
            if (!string.IsNullOrEmpty(form.NavigationCommand))
            {
                string command = form.NavigationCommand; form.NavigationCommand = null; doc.SendStringToExecute(command, true, false, false); return;
            }
            if (form.Playing && !form.FreeNavigation) pendingSeconds += elapsed; else pendingSeconds = 0;
            if (now - lastDraw < 0.05) return;
            if (!form.Dirty && !form.Playing && !form.ReloadRequested) return;
            inFrame = true;
            try
            {
                using (doc.LockDocument())
                {
                    if (form.ReloadRequested)
                    {
                        form.ReloadRequested = false; path = read(); form.SetPath(path); scene.Dispose();
                        scene = new AlignmentDriveScene(Convert.ToInt32(AcApplication.GetSystemVariable("CVPORT")), options.UnitsPerMetre);
                    }
                    if (form.SeekDistance >= 0) { distance = DrivePath.Clamp(form.SeekDistance, 0, path.Length); form.SeekDistance = -1; pendingSeconds = 0; }
                    if (form.Playing && !form.FreeNavigation)
                    {
                        distance = path.Advance(distance, pendingSeconds, options.Speed, options.UnitsPerMetre, options.Reverse);
                        if (distance <= 0 || distance >= path.Length) form.Pause();
                    }
                    pendingSeconds = 0;
                    if (!form.FreeNavigation)
                    {
                        var camera = DriveCamera.Build(path, distance, options);
                        using (var view = doc.Editor.GetCurrentView())
                        {
                            double aspect = view.Width / Math.Max(1e-9, view.Height);
                            view.Target = new Point3d(camera.Target.X, camera.Target.Y, camera.Target.Z);
                            view.ViewDirection = new Vector3d(camera.Eye.X - camera.Target.X, camera.Eye.Y - camera.Target.Y, camera.Eye.Z - camera.Target.Z);
                            view.PerspectiveEnabled = true; view.ViewTwist = 0; view.CenterPoint = Point2d.Origin;
                            view.LensLength = options.Lens; view.Width = view.ViewDirection.Length * 36 / options.Lens; view.Height = view.Width / aspect;
                            view.FrontClipEnabled = false; view.BackClipEnabled = false;
                            view.VisualStyleId = realistic; view.DefaultLightingOn = true;
                            view.Brightness = options.Time == "Night" ? 0.35 : 1;
                            doc.Editor.SetCurrentView(view);
                        }
                    }
                    using (var tr = doc.Database.TransactionManager.StartTransaction())
                    {
                        var surface = ground.IsNull ? null : tr.GetObject(ground, OpenMode.ForRead) as CivilSurface;
                        Func<double, double, double?> terrain = surface == null ? (Func<double, double, double?>)null : (x, y) => {
                            try { return surface.FindElevationAtXY(x, y); } catch (Autodesk.Civil.PointNotOnEntityException) { return null; }
                        };
                        scene.Update(path, distance, options, terrain);
                    }
                    var point = path.At(distance);
                    form.UpdatePosition(distance, "STA " + point.Station.ToString("0.000") + "  |  " + options.Speed.ToString("0") + " km/h\n" + options.Time + " / " + options.Theme + "  |  " + (form.FreeNavigation ? "Free navigation" : form.Playing ? "Driving" : "Paused"));
                    form.Dirty = false; lastDraw = now;
                    AcApplication.UpdateScreen();
                }
            }
            catch (System.Exception ex) { form.Pause(); doc.Editor.WriteMessage("\nCE_ROADDRIVE paused: " + ex.Message); Stop(true); CeMessageDialog.Show("Road Drive", "Drive stopped and the original view was restored where possible.\n\n" + ex.Message); }
            finally { inFrame = false; }
        }
        internal void Stop(bool restore)
        {
            if (stopped) return; stopped = true;
            AcApplication.Idle -= OnIdle; doc.CommandWillStart -= OnCommand;
            AcApplication.DocumentManager.DocumentToBeDeactivated -= OnDeactivate;
            AcApplication.DocumentManager.DocumentToBeDestroyed -= OnDestroyed;
            try
            {
                try { scene?.Dispose(); }
                catch (System.Exception ex) { doc.Editor.WriteMessage("\nCE_ROADDRIVE transient cleanup: " + ex.Message); }
                if (restore && AcApplication.DocumentManager.MdiActiveDocument == doc)
                    using (doc.LockDocument()) { doc.Editor.SetCurrentView(original); AcApplication.UpdateScreen(); }
            }
            catch (System.Exception ex) { doc.Editor.WriteMessage("\nCE_ROADDRIVE cleanup: " + ex.Message); }
            finally { original.Dispose(); form.AllowClose = true; form.Close(); form.Dispose(); }
        }
    }
}
