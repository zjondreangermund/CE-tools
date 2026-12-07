using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.GraphicsInterface;
using AcColor = Autodesk.AutoCAD.Colors.Color;

namespace CETools.Civil3D
{
    // Preview geometry only: no entity is appended to the drawing database.
    internal sealed class AlignmentDriveScene : IDisposable
    {
        private readonly List<Entity> context = new List<Entity>(), car = new List<Entity>();
        private readonly IntegerCollection viewports;
        private readonly double units;
        private Matrix3d carTransform = Matrix3d.Identity;
        private int lastCell = int.MinValue;
        private string lastTheme;
        internal int ContextCount { get { return context.Count; } }
        internal AlignmentDriveScene(int viewport, double scale)
        {
            units = scale; viewports = new IntegerCollection(new[] { viewport });
        }
        private void Show(Entity entity, List<Entity> group)
        {
            try { if (!TransientManager.CurrentTransientManager.AddTransient(entity, TransientDrawingMode.DirectShortTerm, 128, viewports)) throw new InvalidOperationException("AutoCAD could not display transient drive geometry."); group.Add(entity); }
            catch { entity.Dispose(); throw; }
        }
        private void Clear(List<Entity> group)
        {
            System.Exception failure = null;
            foreach (var item in group)
            {
                try { TransientManager.CurrentTransientManager.EraseTransient(item, viewports); }
                catch (System.Exception ex) { failure = ex; }
                finally { try { item.Dispose(); } catch (System.Exception ex) { failure = ex; } }
            }
            group.Clear();
            if (failure != null) throw new InvalidOperationException("Could not remove all drive graphics.", failure);
        }
        internal void Update(DrivePath path, double distance, DriveOptions options, Func<double, double, double?> terrain)
        {
            int cell = (int)Math.Floor(distance / (40 * units));
            string theme = options.Theme + "/" + options.Time + "/" + options.Scenery;
            if (lastCell != cell || lastTheme != theme)
            {
                Clear(context); lastCell = cell; lastTheme = theme;
                var origin = path.At(distance).Point;
                // A distant inward sky shell is transient, avoiding permanent
                // background objects, user preference edits or replacement terrain.
                Show(Ellipsoid(origin, 2400 * units, 2400 * units, 2400 * units,
                    options.Time == "Night" ? Rgb(9, 14, 29) : Rgb(170, 198, 215), true), context);
                if (options.Scenery)
                {
                    for (int i = Math.Max(0, cell - 3); i <= cell + 5; i++)
                    {
                        double at = i * 40 * units; if (at > path.Length) break;
                        var sample = path.At(at); var forward = path.Forward(at, false, 2 * units);
                        var right = new DrivePoint(forward.Y, -forward.X, 0).Unit;
                        foreach (int side in new[] { -1, 1 })
                        {
                            var anchor = sample.Point + right * (options.Setback * units * side);
                            if (terrain != null) { double? z = terrain(anchor.X, anchor.Y); if (!z.HasValue) continue; anchor.Z = z.Value; }
                            BuildContext(anchor, forward, side, options, new Random(i * 37 + (side + 1) * 101));
                        }
                    }
                }
            }
            bool external = options.View == "Chase" || options.View == "Side" || options.View == "Aerial";
            if (!options.Vehicle || !external) { if (car.Count > 0) Clear(car); carTransform = Matrix3d.Identity; return; }
            if (car.Count == 0) { carTransform = Matrix3d.Identity; BuildCar(); }
            var position = path.At(distance).Point;
            var direction = path.Forward(distance, options.Reverse, 2 * units);
            var axisX = new Vector3d(direction.Y, -direction.X, 0).GetNormal();
            var axisY = new Vector3d(direction.X, direction.Y, direction.Z).GetNormal();
            var axisZ = axisX.CrossProduct(axisY).GetNormal();
            Matrix3d next = Matrix3d.AlignCoordinateSystem(Point3d.Origin, Vector3d.XAxis, Vector3d.YAxis, Vector3d.ZAxis,
                P(position), axisX * units, axisY * units, axisZ * units);
            Matrix3d delta = next * carTransform.Inverse();
            foreach (var entity in car) { entity.TransformBy(delta); TransientManager.CurrentTransientManager.UpdateTransient(entity, viewports); }
            carTransform = next;
        }
        private void BuildCar()
        {
            var body = Rgb(216, 219, 221); var glass = Rgb(48, 75, 88); var tyre = Rgb(24, 25, 28);
            // Rounded cross-section shells, separate glazing and toroidal tyres.
            Show(Loft(new[] { -2.15, -1.9, -1.1, 0.5, 1.6, 2.1 }, new[] { 0.63, 0.87, 0.91, 0.9, 0.81, 0.6 },
                new[] { 0.65, 0.82, 0.9, 0.9, 0.8, 0.64 }, 0.42, body), car);
            Show(Loft(new[] { -1.45, -1.2, 0.25, 0.85 }, new[] { 0.64, 0.75, 0.73, 0.62 }, new[] { 1.12, 1.5, 1.48, 1.02 }, 0.82, body), car);
            Show(Quad(new DrivePoint(-0.63, 0.73, 1.04), new DrivePoint(0.63, 0.73, 1.04), new DrivePoint(0.64, 0.23, 1.44), new DrivePoint(-0.64, 0.23, 1.44), glass), car);
            Show(Quad(new DrivePoint(-0.62, -1.43, 1.12), new DrivePoint(-0.65, -1.18, 1.43), new DrivePoint(0.65, -1.18, 1.43), new DrivePoint(0.62, -1.43, 1.12), glass), car);
            foreach (int side in new[] { -1, 1 })
            {
                double x = side * 0.742;
                Show(Quad(new DrivePoint(x, -1.12, 0.96), new DrivePoint(x, -1.08, 1.4), new DrivePoint(x, -0.48, 1.41), new DrivePoint(x, -0.48, 0.97), glass), car);
                Show(Quad(new DrivePoint(x, -0.4, 0.97), new DrivePoint(x, -0.4, 1.41), new DrivePoint(x, 0.19, 1.4), new DrivePoint(x, 0.67, 1.04), glass), car);
                foreach (double y in new[] { -1.3, 1.3 })
                {
                    var wheel = new Solid3d(); wheel.CreateTorus(0.25, 0.085); wheel.Color = tyre;
                    wheel.TransformBy(Matrix3d.Rotation(Math.PI / 2, Vector3d.YAxis, Point3d.Origin)); wheel.TransformBy(Matrix3d.Displacement(new Vector3d(side * 0.84, y, 0.34))); Show(wheel, car);
                    Show(Cylinder(new DrivePoint(side * 0.88, y, 0.34), new DrivePoint(side * 0.93, y, 0.34), 0.2, Rgb(150, 157, 165)), car);
                }
                Show(Box(new DrivePoint(side * 0.53, 2.02, 0.68), 0.3, 0.09, 0.16, Rgb(250, 241, 200)), car);
                Show(Box(new DrivePoint(side * 0.55, -2.08, 0.68), 0.29, 0.08, 0.16, Rgb(175, 25, 20)), car);
                Show(Box(new DrivePoint(side * 0.9, 0.49, 1.02), 0.18, 0.22, 0.1, body), car);
            }
            Show(Box(new DrivePoint(0, 2.08, 0.49), 0.8, 0.06, 0.12, tyre), car);
            Show(Box(new DrivePoint(0, -2.13, 0.47), 1.5, 0.07, 0.12, tyre), car);
        }
        private void BuildContext(DrivePoint anchor, DrivePoint forward, int side, DriveOptions options, Random random)
        {
            double heading = Math.Atan2(-forward.X, forward.Y);
            var parts = new List<Entity>();
            bool highway = options.Theme == "Highway", rural = options.Theme == "Rural town";
            if (!highway)
            {
                double width = options.Theme == "Industrial" ? 16 : options.Theme == "City" ? 14 : options.Theme == "Informal" ? 5 : 9;
                double depth = options.Theme == "Industrial" ? 22 : options.Theme == "Informal" ? 6 : 12;
                int storeys = options.Theme == "City" ? 4 + random.Next(7) : options.Theme == "Town" ? 2 + random.Next(2) : 1;
                double h = options.Theme == "Industrial" ? 7 : storeys * 2.8;
                var wall = options.Theme == "Industrial" || options.Theme == "Informal" ? Rgb(125 + random.Next(45), 135 + random.Next(30), 141 + random.Next(20)) :
                    Rgb(185 + random.Next(45), 169 + random.Next(40), 139 + random.Next(35));
                parts.Add(Box(new DrivePoint(0, 0, h / 2), width, depth, h, wall));
                // Pitched roof and a separate overhang instead of a plain cuboid.
                if (options.Theme != "City")
                {
                    double roof = options.Theme == "Informal" ? 0.4 : 1.6;
                    parts.Add(Roof(width + 0.8, depth + 0.8, h, roof, options.Theme == "Industrial" ? Rgb(85, 99, 111) : Rgb(116, 72, 53)));
                }
                else
                {
                    parts.Add(Box(new DrivePoint(0, 0, h + 0.2), width + 0.5, depth + 0.5, 0.4, Rgb(80, 88, 97)));
                    parts.Add(Box(new DrivePoint(0, 0, h + 1), width * 0.4, depth * 0.35, 1.5, wall));
                }
                var glass = options.Time == "Night" ? Rgb(234, 194, 107) : Rgb(62, 94, 114);
                var vertices = new List<DrivePoint>(); var faces = new List<int>();
                for (int row = 0; row < storeys; row++) for (double x = -width / 2 + 1.3; x < width / 2 - 0.7; x += 2.1)
                {
                    AddQuad(vertices, faces, new DrivePoint(x - 0.55, -depth / 2 - 0.03, row * 2.8 + 0.9), new DrivePoint(x + 0.55, -depth / 2 - 0.03, row * 2.8 + 0.9),
                        new DrivePoint(x + 0.55, -depth / 2 - 0.03, row * 2.8 + 2.1), new DrivePoint(x - 0.55, -depth / 2 - 0.03, row * 2.8 + 2.1));
                }
                parts.Add(Mesh(vertices, faces, glass));
                parts.Add(Box(new DrivePoint(0, -depth / 2 - 0.08, 1.05), options.Theme == "Industrial" ? 4 : 1, 0.1, 2.1, Rgb(65, 71, 72)));
                if (options.Theme == "Industrial") for (double x = -width / 2; x <= width / 2; x += 1.2)
                    parts.Add(Box(new DrivePoint(x, -depth / 2 - 0.05, h / 2), 0.04, 0.05, h, Rgb(95, 107, 116)));
            }
            if (highway || rural || options.Theme == "Residential" || options.Theme == "Town")
            {
                for (int t = 0; t < (highway ? 2 : 1); t++)
                {
                    var p = new DrivePoint(-8 + t * 13, -9, 0);
                    parts.Add(Cylinder(p, p + new DrivePoint(0, 0, 5), 0.17, Rgb(105, 82, 52)));
                    parts.Add(Ellipsoid(p + new DrivePoint(0, 0, 5.8), 2.5, 2.1, 2.5, Rgb(46, 99 + random.Next(25), 44), false));
                    parts.Add(Ellipsoid(p + new DrivePoint(1.3, 0.3, 5), 1.8, 1.6, 1.7, Rgb(58, 116, 52), false));
                }
            }
            if (!highway && !rural && options.Theme != "Informal")
            {
                var p = new DrivePoint(side * -5, -9, 0);
                parts.Add(Cylinder(p, p + new DrivePoint(0, 0, 6), 0.06, Rgb(66, 75, 83)));
                parts.Add(Cylinder(p + new DrivePoint(0, 0, 6), p + new DrivePoint(side * -1.4, 0, 6), 0.05, Rgb(66, 75, 83)));
                parts.Add(Box(p + new DrivePoint(side * -1.4, 0, 5.98), 0.7, 0.3, 0.12, options.Time == "Night" ? Rgb(255, 229, 161) : Rgb(191, 199, 205)));
            }
            Matrix3d transform = Matrix3d.Displacement(new Vector3d(anchor.X, anchor.Y, anchor.Z)) *
                Matrix3d.Rotation(heading, Vector3d.ZAxis, Point3d.Origin) * Matrix3d.Scaling(units, Point3d.Origin);
            foreach (var entity in parts) { entity.TransformBy(transform); Show(entity, context); }
        }
        private static Point3d P(DrivePoint p) { return new Point3d(p.X, p.Y, p.Z); }
        private static AcColor Rgb(int r, int g, int b) { return AcColor.FromRgb((byte)r, (byte)g, (byte)b); }
        private static SubDMesh Mesh(IList<DrivePoint> vertices, IList<int> faces, AcColor color, int smooth = 0)
        {
            var mesh = new SubDMesh(); mesh.SetSubDMesh(new Point3dCollection(vertices.Select(P).ToArray()), new Int32Collection(faces.ToArray()), smooth); mesh.Color = color; return mesh;
        }
        private static void AddQuad(List<DrivePoint> points, List<int> faces, DrivePoint a, DrivePoint b, DrivePoint c, DrivePoint d)
        {
            int i = points.Count; points.AddRange(new[] { a, b, c, d }); faces.AddRange(new[] { 4, i, i + 1, i + 2, i + 3 });
        }
        private static Entity Quad(DrivePoint a, DrivePoint b, DrivePoint c, DrivePoint d, AcColor color)
        {
            var points = new List<DrivePoint>(); var faces = new List<int>(); AddQuad(points, faces, a, b, c, d); AddQuad(points, faces, d, c, b, a); return Mesh(points, faces, color);
        }
        private static Entity Box(DrivePoint center, double w, double d, double h, AcColor color)
        {
            var vertices = new[] { new DrivePoint(-w/2,-d/2,-h/2), new DrivePoint(w/2,-d/2,-h/2), new DrivePoint(w/2,d/2,-h/2), new DrivePoint(-w/2,d/2,-h/2),
                new DrivePoint(-w/2,-d/2,h/2), new DrivePoint(w/2,-d/2,h/2), new DrivePoint(w/2,d/2,h/2), new DrivePoint(-w/2,d/2,h/2) }.Select(p => p + center).ToArray();
            return Mesh(vertices, new[] {4,0,3,2,1, 4,4,5,6,7, 4,0,1,5,4, 4,1,2,6,5, 4,2,3,7,6, 4,3,0,4,7}, color);
        }
        private static Entity Roof(double w, double d, double h, double pitch, AcColor color)
        {
            return Mesh(new[] { new DrivePoint(-w/2,-d/2,h),new DrivePoint(w/2,-d/2,h),new DrivePoint(w/2,d/2,h),new DrivePoint(-w/2,d/2,h),new DrivePoint(0,-d/2,h+pitch),new DrivePoint(0,d/2,h+pitch) },
                new[] {4,0,4,5,3, 4,4,1,2,5, 3,0,1,4, 3,3,5,2}, color);
        }
        private static Entity Cylinder(DrivePoint a, DrivePoint b, double radius, AcColor color)
        {
            var direction = b - a; var z = new Vector3d(direction.X, direction.Y, direction.Z).GetNormal();
            var x = z.GetPerpendicularVector().GetNormal(); var y = z.CrossProduct(x).GetNormal();
            var vertices = new List<DrivePoint>(); var faces = new List<int>(); int n = 16;
            foreach (var center in new[] { a, b }) for (int i = 0; i < n; i++)
            {
                var offset = x * (radius * Math.Cos(i * 2 * Math.PI / n)) + y * (radius * Math.Sin(i * 2 * Math.PI / n)); vertices.Add(center + new DrivePoint(offset.X, offset.Y, offset.Z));
            }
            for (int i = 0; i < n; i++) faces.AddRange(new[] { 4, i, (i+1)%n, (i+1)%n+n, i+n });
            faces.Add(n); for (int i = n - 1; i >= 0; i--) faces.Add(i); faces.Add(n); for (int i = 0; i < n; i++) faces.Add(i+n);
            return Mesh(vertices, faces, color);
        }
        private static Entity Ellipsoid(DrivePoint center, double rx, double ry, double rz, AcColor color, bool inward)
        {
            var vertices = new List<DrivePoint>(); var faces = new List<int>(); int n = 20, rows = 10;
            for (int j = 0; j <= rows; j++) for (int i = 0; i < n; i++)
            {
                double lat = Math.PI * (j + 0.001) / (rows + 0.002), lon = 2 * Math.PI * i / n;
                vertices.Add(center + new DrivePoint(rx * Math.Sin(lat) * Math.Cos(lon), ry * Math.Sin(lat) * Math.Sin(lon), rz * Math.Cos(lat)));
            }
            for (int j = 0; j < rows; j++) for (int i = 0; i < n; i++)
            {
                int a = j*n+i, b = j*n+(i+1)%n, c = (j+1)*n+(i+1)%n, d = (j+1)*n+i;
                faces.AddRange(inward ? new[] {4,a,b,c,d} : new[] {4,d,c,b,a});
            }
            return Mesh(vertices, faces, color);
        }
        private static Entity Loft(double[] y, double[] width, double[] z, double bottom, AcColor color)
        {
            var vertices = new List<DrivePoint>(); var faces = new List<int>();
            for (int i = 0; i < y.Length; i++) vertices.AddRange(new[] { new DrivePoint(-width[i]*0.8,y[i],bottom),new DrivePoint(width[i]*0.8,y[i],bottom),new DrivePoint(width[i],y[i],z[i]-0.1),new DrivePoint(width[i]*0.85,y[i],z[i]),new DrivePoint(-width[i]*0.85,y[i],z[i]),new DrivePoint(-width[i],y[i],z[i]-0.1) });
            for (int j = 0; j < y.Length-1; j++) for (int i = 0; i < 6; i++) faces.AddRange(new[] {4,(j+1)*6+i,(j+1)*6+(i+1)%6,j*6+(i+1)%6,j*6+i});
            faces.Add(6); for (int i = 0; i < 6; i++) faces.Add(i); faces.Add(6); for (int i = 5; i >= 0; i--) faces.Add((y.Length-1)*6+i);
            return Mesh(vertices, faces, color, 1);
        }
        public void Dispose() { try { Clear(car); } finally { Clear(context); } }
    }
}
