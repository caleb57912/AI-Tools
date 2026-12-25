using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;

enum Shape { Length, Angle, Cobb, Ellipse, Box, Arrow, Text, Probe }

// A measurement or note. Points are in image pixels, with (0, 0) at the top left corner of the first pixel.
class Mark
{
    public Shape Shape; public List<PointF> P = new List<PointF>(); public string Text = "";
    public static int PointsFor(Shape s) { return s == Shape.Angle ? 3 : s == Shape.Cobb ? 4 : s == Shape.Text || s == Shape.Probe ? 1 : 2; }

    public string Save()
    {
        return Shape + ";" + string.Join(" ", P.Select(p => p.X.ToString("R", CultureInfo.InvariantCulture) + "," + p.Y.ToString("R", CultureInfo.InvariantCulture)).ToArray()) + ";" + Convert.ToBase64String(Encoding.UTF8.GetBytes(Text));
    }

    public static Mark Load(string line)
    {
        var parts = line.Split(';'); var m = new Mark();
        if (parts.Length != 3 || !Enum.TryParse(parts[0], out m.Shape)) return null;
        foreach (var pair in parts[1].Split(' ')) { var xy = pair.Split(','); m.P.Add(new PointF(float.Parse(xy[0], CultureInfo.InvariantCulture), float.Parse(xy[1], CultureInfo.InvariantCulture))); }
        m.Text = Encoding.UTF8.GetString(Convert.FromBase64String(parts[2]));
        return m.P.Count == PointsFor(m.Shape) ? m : null;
    }
}

class RoiStats { public double Mean, Deviation, Min, Max, Area; public int Count; public bool InMm; }

static class Measure
{
    // Millimeters per pixel at these points, or 0 when the image has no scale
    static void Scale(Frame f, IEnumerable<PointF> points, out double x, out double y)
    {
        x = f.SpX; y = f.SpY;
        if (f.Regions.Count == 0) return;
        x = y = 0;
        // Every point has to be inside the same ultrasound region
        foreach (var r in f.Regions) if (points.All(p => p.X >= r.X0 && p.X <= r.X1 + 1 && p.Y >= r.Y0 && p.Y <= r.Y1 + 1)) { x = r.Dx; y = r.Dy; return; }
    }

    static double Angle(double ax, double ay, double bx, double by)
    {
        double size = Math.Sqrt((ax * ax + ay * ay) * (bx * bx + by * by));
        return size == 0 ? 0 : Math.Acos(Math.Max(-1, Math.Min(1, (ax * bx + ay * by) / size))) * 180 / Math.PI;
    }

    public static double Distance(Frame f, PointF a, PointF b, out bool mm)
    {
        double sx, sy; Scale(f, new[] { a, b }, out sx, out sy);
        mm = sx > 0; if (!mm) sx = sy = 1;
        return Math.Sqrt(Math.Pow((a.X - b.X) * sx, 2) + Math.Pow((a.Y - b.Y) * sy, 2));
    }

    public static double Degrees(Frame f, Mark m)
    {
        double sx, sy; Scale(f, m.P, out sx, out sy);
        if (sx <= 0) { sx = f.SpX > 0 ? f.SpX : 1; sy = f.SpX > 0 ? f.SpY : 1; }
        var p = m.P;
        if (m.Shape == Shape.Angle) return Angle((p[0].X - p[1].X) * sx, (p[0].Y - p[1].Y) * sy, (p[2].X - p[1].X) * sx, (p[2].Y - p[1].Y) * sy);
        double cobb = Angle((p[1].X - p[0].X) * sx, (p[1].Y - p[0].Y) * sy, (p[3].X - p[2].X) * sx, (p[3].Y - p[2].Y) * sy);
        return cobb > 90 ? 180 - cobb : cobb;
    }

    // Uses every pixel whose center is inside the shape
    public static RoiStats Roi(Frame f, Mark m)
    {
        double x0 = Math.Min(m.P[0].X, m.P[1].X), x1 = Math.Max(m.P[0].X, m.P[1].X), y0 = Math.Min(m.P[0].Y, m.P[1].Y), y1 = Math.Max(m.P[0].Y, m.P[1].Y);
        var s = new RoiStats { Min = double.MaxValue, Max = double.MinValue };
        double sx, sy; Scale(f, m.P, out sx, out sy);
        s.InMm = sx > 0; if (!s.InMm) sx = sy = 1;
        s.Area = (x1 - x0) * (y1 - y0) * sx * sy * (m.Shape == Shape.Ellipse ? Math.PI / 4 : 1);
        if (f.Raw == null) return s;
        double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, rx = (x1 - x0) / 2, ry = (y1 - y0) / 2, mean = 0, spread = 0;
        for (int y = Math.Max(0, (int)Math.Floor(y0)); y < Math.Min(f.H, y1); y++)
            for (int x = Math.Max(0, (int)Math.Floor(x0)); x < Math.Min(f.W, x1); x++)
            {
                double px = x + 0.5, py = y + 0.5;
                if (px < x0 || px > x1 || py < y0 || py > y1) continue;
                if (m.Shape == Shape.Ellipse && (rx <= 0 || ry <= 0 || Math.Pow((px - cx) / rx, 2) + Math.Pow((py - cy) / ry, 2) > 1)) continue;
                int stored = f.Stored(y * f.W + x);
                if (f.IsPad(stored)) continue;
                double v = f.Value(stored), d = v - mean;
                s.Count++; mean += d / s.Count; spread += d * (v - mean);
                if (v < s.Min) s.Min = v; if (v > s.Max) s.Max = v;
            }
        s.Mean = mean; s.Deviation = s.Count > 0 ? Math.Sqrt(spread / s.Count) : 0;
        return s;
    }

    static string N(double v) { return Math.Abs(v) >= 100 || v == Math.Floor(v) ? v.ToString("0") : v.ToString("0.0#"); }

    public static string Describe(Frame f, Mark m)
    {
        string note = f.SpacingNote == "" || f.Regions.Count > 0 ? "" : " (" + f.SpacingNote + ")";
        if (m.Shape == Shape.Length)
        {
            bool mm; double d = Distance(f, m.P[0], m.P[1], out mm);
            return mm ? d.ToString("0.0") + " mm" + note : d.ToString("0.0") + " px (no scale)";
        }
        if (m.Shape == Shape.Angle || m.Shape == Shape.Cobb) return (m.Shape == Shape.Cobb ? "Cobb " : "") + Degrees(f, m).ToString("0.0") + "°";
        if (m.Shape == Shape.Probe)
        {
            int x = (int)Math.Floor(m.P[0].X), y = (int)Math.Floor(m.P[0].Y);
            return x < 0 || y < 0 || x >= f.W || y >= f.H ? "" : ValueAt(f, x, y);
        }
        if (m.Shape == Shape.Ellipse || m.Shape == Shape.Box)
        {
            var s = Roi(f, m);
            string area = s.InMm ? (s.Area >= 100 ? (s.Area / 100).ToString("0.00") + " cm²" : s.Area.ToString("0.0") + " mm²") + note : N(s.Area) + " px²";
            string unit = f.Unit == "" ? "" : " " + f.Unit;
            return s.Count == 0 ? area : "Mean " + N(s.Mean) + unit + "   SD " + N(s.Deviation) + "\nMin " + N(s.Min) + "   Max " + N(s.Max) + "\n" + area;
        }
        return m.Text;
    }

    public static string ValueAt(Frame f, int x, int y)
    {
        int i = y * f.W + x;
        if (f.Rgb != null) { int c = f.Rgb[i]; return "R " + (c >> 16 & 255) + " G " + (c >> 8 & 255) + " B " + (c & 255); }
        return N(f.Value(f.Stored(i))) + (f.Unit == "" ? "" : " " + f.Unit);
    }
}
