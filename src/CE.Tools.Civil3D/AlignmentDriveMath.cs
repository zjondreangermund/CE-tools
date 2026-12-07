using System;
using System.Collections.Generic;
using System.Linq;

namespace CETools.Civil3D
{
    internal struct DrivePoint
    {
        internal double X, Y, Z;
        internal DrivePoint(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static DrivePoint operator +(DrivePoint a, DrivePoint b) { return new DrivePoint(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static DrivePoint operator -(DrivePoint a, DrivePoint b) { return new DrivePoint(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static DrivePoint operator *(DrivePoint a, double scale) { return new DrivePoint(a.X * scale, a.Y * scale, a.Z * scale); }
        internal double Length { get { return Math.Sqrt(X * X + Y * Y + Z * Z); } }
        internal DrivePoint Unit { get { double length = Length; if (length < 1e-9) throw new InvalidOperationException("Drive direction is undefined."); return this * (1 / length); } }
    }
    internal sealed class DriveSample
    {
        internal double Station, Distance;
        internal DrivePoint Point;
        internal DriveSample(double station, DrivePoint point) { Station = station; Point = point; }
    }
    internal sealed class DrivePath
    {
        internal readonly List<DriveSample> Samples;
        internal double Length { get { return Samples[Samples.Count - 1].Distance; } }
        internal DrivePath(IEnumerable<DriveSample> values)
        {
            Samples = values.ToList();
            if (Samples.Count < 2) throw new InvalidOperationException("At least two valid design samples are required.");
            double length = 0;
            for (int i = 0; i < Samples.Count; i++)
            {
                var sample = Samples[i];
                if (!Finite(sample.Station) || !Finite(sample.Point.X) || !Finite(sample.Point.Y) || !Finite(sample.Point.Z)) throw new InvalidOperationException("Nonfinite design geometry.");
                if (i > 0)
                {
                    if (sample.Station <= Samples[i - 1].Station) throw new InvalidOperationException("Design stations must increase.");
                    double step = (sample.Point - Samples[i - 1].Point).Length;
                    if (step < 1e-8) throw new InvalidOperationException("Coincident design samples.");
                    length += step;
                }
                sample.Distance = length;
            }
        }
        internal static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }
        internal static double Clamp(double value, double min, double max) { return Math.Max(min, Math.Min(max, value)); }
        internal DriveSample At(double distance)
        {
            distance = Clamp(distance, 0, Length);
            int lo = 0, hi = Samples.Count - 1;
            while (hi - lo > 1) { int mid = (hi + lo) / 2; if (Samples[mid].Distance < distance) lo = mid; else hi = mid; }
            var a = Samples[lo]; var b = Samples[hi]; double t = (distance - a.Distance) / (b.Distance - a.Distance);
            return new DriveSample(a.Station + (b.Station - a.Station) * t, a.Point + (b.Point - a.Point) * t) { Distance = distance };
        }
        internal double AtStation(double station)
        {
            station = Clamp(station, Samples[0].Station, Samples[Samples.Count - 1].Station);
            int lo = 0, hi = Samples.Count - 1;
            while (hi - lo > 1) { int mid = (hi + lo) / 2; if (Samples[mid].Station < station) lo = mid; else hi = mid; }
            var a = Samples[lo]; var b = Samples[hi];
            return a.Distance + (b.Distance - a.Distance) * (station - a.Station) / (b.Station - a.Station);
        }
        internal DrivePoint Forward(double distance, bool reverse, double span)
        {
            double half = Math.Max(0.01, span / 2);
            var direction = At(distance + half).Point - At(distance - half).Point;
            return direction.Unit * (reverse ? -1 : 1);
        }
        internal double Advance(double distance, double seconds, double kilometresPerHour, double unitsPerMetre, bool reverse)
        {
            if (!Finite(seconds) || seconds < 0 || !Finite(kilometresPerHour) || kilometresPerHour < 0 || !Finite(unitsPerMetre) || unitsPerMetre <= 0)
                throw new InvalidOperationException("Invalid drive speed, timing or units.");
            return Clamp(distance + kilometresPerHour / 3.6 * seconds * unitsPerMetre * (reverse ? -1 : 1), 0, Length);
        }
    }
    internal sealed class DriveCamera
    {
        internal DrivePoint Eye, Target;
        internal static DriveCamera Build(DrivePath path, double distance, DriveOptions options)
        {
            double u = options.UnitsPerMetre;
            DrivePoint position = path.At(distance).Point;
            DrivePoint forward = path.Forward(distance, options.Reverse, 2 * u);
            DrivePoint right = new DrivePoint(forward.Y, -forward.X, 0).Unit;
            DrivePoint up = new DrivePoint(0, 0, 1);
            double behind = options.View == "Chase" ? 7 : options.View == "Aerial" ? 20 : 0;
            double side = options.View == "Passenger" ? 0.6 : options.View == "Side" ? 12 : 0;
            var pan = right * (options.PanX * u) + up * (options.PanY * u);
            double yaw = options.Yaw * Math.PI / 180, pitch = options.Pitch * Math.PI / 180;
            var heading = forward * Math.Cos(yaw) + right * Math.Sin(yaw);
            DrivePoint eye, target;
            if (options.View == "Chase" || options.View == "Aerial" || options.View == "Side")
            {
                double radius = options.View == "Side" ? side : behind;
                var radial = options.View == "Side" ? right * Math.Cos(yaw) + forward * Math.Sin(yaw) : heading * -1;
                eye = position + radial * (radius * Math.Cos(pitch) * u) + up * ((options.Height + radius * Math.Sin(pitch)) * u) + pan;
                target = position + forward * (2 * u) + up * u + pan;
            }
            else
            {
                eye = position + right * (side * u) + forward * ((options.View == "Bonnet" ? 1.4 : 0) * u) + up * (options.Height * u) + pan;
                target = eye + heading * (options.LookAhead * Math.Cos(pitch) * u) + up * (options.LookAhead * Math.Sin(pitch) * u);
            }
            return new DriveCamera { Eye = eye, Target = target };
        }
    }
    internal sealed class DriveOptions
    {
        internal int Alignment, Profile = -1, Surface = -1, ContextSurface = -1;
        internal string Units = "Metres", View = "Driver", Time = "Day", Theme = "Residential";
        internal double Height = 1.3, Speed = 30, LaneOffset, LookAhead = 25, Lens = 35, PanX, PanY, Yaw, Pitch;
        internal double Setback = 25, Spacing = 2;
        internal double RangeStart = double.NaN, RangeEnd = double.NaN;
        internal bool Reverse, Scenery = true, Vehicle = true;
        internal double UnitsPerMetre { get { return Units == "Feet" ? 1 / 0.3048 : 1; } }
        internal static readonly string[] Views = { "Driver", "Bonnet", "Passenger", "Truck driver", "Chase", "Side", "Aerial" };
        internal static readonly string[] Themes = { "Town", "City", "Rural town", "Informal", "Industrial", "Residential", "Highway" };
        internal static double DefaultHeight(string view) { return view == "Aerial" ? 20 : view == "Chase" ? 3.2 : view == "Side" ? 4 : view == "Truck driver" ? 2.8 : view == "Bonnet" ? 1.1 : 1.3; }
    }
}
