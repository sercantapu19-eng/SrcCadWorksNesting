using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace SrcCadWorks.Services
{
    /// <summary>Polygon-based 2D nesting core. Coordinates are millimetres.</summary>
    public sealed class SmartNestPoint
    {
        public double X { get; set; }
        public double Y { get; set; }
        public SmartNestPoint() { }
        public SmartNestPoint(double x, double y) { X = x; Y = y; }
    }

    public sealed class SmartNestPart
    {
        public string Name { get; set; }
        public int Quantity { get; set; }
        public IList<SmartNestPoint> OuterContour { get; set; }
        public IList<IList<SmartNestPoint>> InnerContours { get; set; }
        public bool AllowRotation { get; set; }
        public double RotationStepDegrees { get; set; }
        public SmartNestPart()
        {
            Quantity = 1; AllowRotation = true; RotationStepDegrees = 5.0;
            OuterContour = new List<SmartNestPoint>();
            InnerContours = new List<IList<SmartNestPoint>>();
        }
    }

    public sealed class SmartNestSettings
    {
        public double SheetWidth { get; set; }
        public double SheetHeight { get; set; }
        public double PartGap { get; set; }
        public double EdgeMargin { get; set; }
        public double Kerf { get; set; }
        public SmartNestSettings()
        {
            SheetWidth = 1000; SheetHeight = 2000; PartGap = 5.0; EdgeMargin = 5.0; Kerf = 0.0;
        }
    }

    public sealed class SmartNestPlacement
    {
        public string PartName { get; set; }
        public int SheetIndex { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double RotationDegrees { get; set; }
        public IList<SmartNestPoint> Contour { get; set; }
        public IList<IList<SmartNestPoint>> InnerContours { get; set; }
    }

    public sealed class SmartNestResult
    {
        public IList<SmartNestPlacement> Placements { get; set; }
        public int SheetCount { get; set; }
        public double UtilizationPercent { get; set; }
        public double UsedPartArea { get; set; }
        public double TotalSheetArea { get; set; }
        public SmartNestResult() { Placements = new List<SmartNestPlacement>(); }
    }

    /// <summary>
    /// Deterministic polygon nesting. Concave contours are supported by edge intersection,
    /// point containment and segment-distance checks; SAT is deliberately not used because
    /// SAT is only correct for convex polygons. Inner loops are retained in placements/DXF.
    /// </summary>
    public static class SmartNestEngine
    {
        private const double Epsilon = 1e-8;
        private sealed class Candidate
        {
            public IList<SmartNestPoint> P;
            public IList<IList<SmartNestPoint>> Holes;
            public double A;
        }

        public static SmartNestResult Nest(IEnumerable<SmartNestPart> source, SmartNestSettings settings)
        {
            Validate(settings);
            var parts = new List<SmartNestPart>();
            foreach (var p in source ?? Enumerable.Empty<SmartNestPart>())
            {
                if (p == null || p.Quantity < 1) continue;
                ValidateContour(p.Name, p.OuterContour);
                foreach (var hole in p.InnerContours ?? new List<IList<SmartNestPoint>>())
                    ValidateContour((p.Name ?? "Parça") + " iç kontur", hole);
                for (int i = 0; i < p.Quantity; i++) parts.Add(p);
            }

            parts = parts.OrderByDescending(p => NetArea(p)).ToList();
            var result = new SmartNestResult { TotalSheetArea = settings.SheetWidth * settings.SheetHeight };
            foreach (var part in parts)
            {
                Candidate best = null;
                int bestSheet = -1;
                double bestX = 0, bestY = 0;
                int existingSheets = Math.Max(1, result.SheetCount);
                for (int s = 0; s < existingSheets; s++)
                {
                    FindBest(part, settings, result.Placements.Where(x => x.SheetIndex == s).ToList(),
                        s, ref best, ref bestSheet, ref bestX, ref bestY);
                    if (best != null) break;
                }

                if (best == null)
                {
                    int s = result.SheetCount;
                    FindBest(part, settings, new List<SmartNestPlacement>(), s,
                        ref best, ref bestSheet, ref bestX, ref bestY);
                    if (best == null) throw new InvalidOperationException("Parça sac alanına sığmıyor: " + part.Name);
                }

                result.SheetCount = Math.Max(result.SheetCount, bestSheet + 1);
                result.Placements.Add(new SmartNestPlacement
                {
                    PartName = part.Name ?? "Parça",
                    SheetIndex = bestSheet,
                    X = bestX,
                    Y = bestY,
                    RotationDegrees = best.A,
                    Contour = Translate(best.P, bestX, bestY),
                    InnerContours = (best.Holes ?? new List<IList<SmartNestPoint>>())
                        .Select(h => (IList<SmartNestPoint>)Translate(h, bestX, bestY)).ToList()
                });
                result.UsedPartArea += NetArea(part);
            }

            result.UtilizationPercent = result.TotalSheetArea * result.SheetCount <= 0
                ? 0 : 100.0 * result.UsedPartArea / (result.TotalSheetArea * result.SheetCount);
            return result;
        }

        private static void FindBest(SmartNestPart part, SmartNestSettings cfg,
            IList<SmartNestPlacement> placed, int sheet, ref Candidate best,
            ref int bestSheet, ref double bestX, ref double bestY)
        {
            double step = part.AllowRotation ? Math.Max(1, Math.Min(90, part.RotationStepDegrees)) : 360;
            int rotations = part.AllowRotation ? (int)Math.Ceiling(360.0 / step) : 1;
            double clearance = cfg.PartGap + cfg.Kerf;
            double scanStep = Math.Max(1.0, Math.Min(10.0, clearance <= 0 ? 5.0 : clearance));

            for (int r = 0; r < rotations; r++)
            {
                double angle = part.AllowRotation ? r * step : 0;
                var rotated = Rotate(part.OuterContour, angle);
                double minX = rotated.Min(q => q.X), minY = rotated.Min(q => q.Y);
                var normalized = rotated.Select(q => new SmartNestPoint(q.X - minX, q.Y - minY)).ToList();
                var normalizedHoles = (part.InnerContours ?? new List<IList<SmartNestPoint>>())
                    .Select(h => (IList<SmartNestPoint>)Rotate(h, angle)
                        .Select(q => new SmartNestPoint(q.X - minX, q.Y - minY)).ToList()).ToList();
                double w = normalized.Max(q => q.X), hgt = normalized.Max(q => q.Y);
                double maxX = cfg.SheetWidth - cfg.EdgeMargin - w;
                double maxY = cfg.SheetHeight - cfg.EdgeMargin - hgt;
                if (maxX < cfg.EdgeMargin - Epsilon || maxY < cfg.EdgeMargin - Epsilon) continue;

                for (double y = cfg.EdgeMargin; y <= maxY + Epsilon; y += scanStep)
                for (double x = cfg.EdgeMargin; x <= maxX + Epsilon; x += scanStep)
                {
                    var candidate = Translate(normalized, x, y);
                    bool hit = false;
                    foreach (var old in placed)
                    {
                        if (PolygonsConflict(candidate, old.Contour, clearance))
                        {
                            hit = true;
                            break;
                        }
                    }
                    if (!hit)
                    {
                        best = new Candidate { P = normalized, Holes = normalizedHoles, A = angle };
                        bestSheet = sheet;
                        bestX = x;
                        bestY = y;
                        return;
                    }
                }
            }
        }

        public static void WriteDxf(string path, SmartNestResult result)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("DXF yolu boş.", "path");
            if (result == null) throw new ArgumentNullException("result");
            var sb = new StringBuilder();
            Pair(sb, "0", "SECTION"); Pair(sb, "2", "HEADER"); Pair(sb, "0", "ENDSEC");
            Pair(sb, "0", "SECTION"); Pair(sb, "2", "ENTITIES");
            foreach (var p in result.Placements)
            {
                string layer = "SMARTNEST_SHEET_" + (p.SheetIndex + 1).ToString(CultureInfo.InvariantCulture);
                WritePolyline(sb, layer, p.Contour);
                foreach (var hole in p.InnerContours ?? new List<IList<SmartNestPoint>>())
                    WritePolyline(sb, layer + "_HOLES", hole);
            }
            Pair(sb, "0", "ENDSEC"); Pair(sb, "0", "EOF");
            File.WriteAllText(path, sb.ToString(), Encoding.ASCII);
        }

        private static void WritePolyline(StringBuilder sb, string layer, IList<SmartNestPoint> contour)
        {
            if (contour == null || contour.Count < 3) throw new InvalidDataException("DXF çıktısında geçersiz kontur var.");
            Pair(sb, "0", "LWPOLYLINE");
            Pair(sb, "8", layer);
            Pair(sb, "90", contour.Count.ToString(CultureInfo.InvariantCulture));
            Pair(sb, "70", "1");
            foreach (var v in contour) { Pair(sb, "10", F(v.X)); Pair(sb, "20", F(v.Y)); }
        }

        private static bool PolygonsConflict(IList<SmartNestPoint> a, IList<SmartNestPoint> b, double clearance)
        {
            if (a == null || b == null || a.Count < 3 || b.Count < 3) return true;
            if (PointInPolygon(a[0], b) || PointInPolygon(b[0], a)) return true;

            double minDistanceSquared = double.MaxValue;
            double limitSquared = clearance * clearance;
            for (int i = 0; i < a.Count; i++)
            {
                var a1 = a[i]; var a2 = a[(i + 1) % a.Count];
                for (int j = 0; j < b.Count; j++)
                {
                    var b1 = b[j]; var b2 = b[(j + 1) % b.Count];
                    if (SegmentsIntersect(a1, a2, b1, b2)) return true;
                    double d = SegmentDistanceSquared(a1, a2, b1, b2);
                    if (d < minDistanceSquared) minDistanceSquared = d;
                    if (minDistanceSquared <= limitSquared + Epsilon) return true;
                }
            }
            return false;
        }

        private static bool PointInPolygon(SmartNestPoint p, IList<SmartNestPoint> polygon)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                var a = polygon[i]; var b = polygon[j];
                if (PointOnSegment(p, a, b)) return true;
                bool crosses = ((a.Y > p.Y) != (b.Y > p.Y)) &&
                    (p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X);
                if (crosses) inside = !inside;
            }
            return inside;
        }

        private static bool SegmentsIntersect(SmartNestPoint a, SmartNestPoint b, SmartNestPoint c, SmartNestPoint d)
        {
            double o1 = Orientation(a, b, c), o2 = Orientation(a, b, d);
            double o3 = Orientation(c, d, a), o4 = Orientation(c, d, b);
            if (((o1 > Epsilon && o2 < -Epsilon) || (o1 < -Epsilon && o2 > Epsilon)) &&
                ((o3 > Epsilon && o4 < -Epsilon) || (o3 < -Epsilon && o4 > Epsilon))) return true;
            return (Math.Abs(o1) <= Epsilon && PointOnSegment(c, a, b)) ||
                   (Math.Abs(o2) <= Epsilon && PointOnSegment(d, a, b)) ||
                   (Math.Abs(o3) <= Epsilon && PointOnSegment(a, c, d)) ||
                   (Math.Abs(o4) <= Epsilon && PointOnSegment(b, c, d));
        }

        private static double Orientation(SmartNestPoint a, SmartNestPoint b, SmartNestPoint c)
        {
            return (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        }

        private static bool PointOnSegment(SmartNestPoint p, SmartNestPoint a, SmartNestPoint b)
        {
            return Math.Abs(Orientation(a, b, p)) <= Epsilon &&
                p.X >= Math.Min(a.X, b.X) - Epsilon && p.X <= Math.Max(a.X, b.X) + Epsilon &&
                p.Y >= Math.Min(a.Y, b.Y) - Epsilon && p.Y <= Math.Max(a.Y, b.Y) + Epsilon;
        }

        private static double SegmentDistanceSquared(SmartNestPoint a, SmartNestPoint b, SmartNestPoint c, SmartNestPoint d)
        {
            if (SegmentsIntersect(a, b, c, d)) return 0;
            return Math.Min(Math.Min(PointSegmentDistanceSquared(a, c, d), PointSegmentDistanceSquared(b, c, d)),
                Math.Min(PointSegmentDistanceSquared(c, a, b), PointSegmentDistanceSquared(d, a, b)));
        }

        private static double PointSegmentDistanceSquared(SmartNestPoint p, SmartNestPoint a, SmartNestPoint b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double lengthSquared = dx * dx + dy * dy;
            if (lengthSquared <= Epsilon) return Square(p.X - a.X) + Square(p.Y - a.Y);
            double t = Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lengthSquared));
            double x = a.X + t * dx, y = a.Y + t * dy;
            return Square(p.X - x) + Square(p.Y - y);
        }

        private static double NetArea(SmartNestPart part)
        {
            double area = Math.Abs(SignedArea(part.OuterContour));
            foreach (var hole in part.InnerContours ?? new List<IList<SmartNestPoint>>())
                area -= Math.Abs(SignedArea(hole));
            return Math.Max(0, area);
        }

        private static void Validate(SmartNestSettings s)
        {
            if (s == null || !IsFinite(s.SheetWidth) || !IsFinite(s.SheetHeight) ||
                !IsFinite(s.PartGap) || !IsFinite(s.EdgeMargin) || !IsFinite(s.Kerf) ||
                s.SheetWidth <= 0 || s.SheetHeight <= 0 || s.PartGap < 0 ||
                s.EdgeMargin < 0 || s.Kerf < 0)
                throw new ArgumentException("Sac ölçüleri, aralık, kenar payı ve kerf geçerli olmalı.");
            if (2 * s.EdgeMargin >= Math.Min(s.SheetWidth, s.SheetHeight))
                throw new ArgumentException("Kenar payı sac ölçüsüne göre çok büyük.");
        }

        private static void ValidateContour(string name, IList<SmartNestPoint> p)
        {
            if (p == null || p.Count < 3 || Math.Abs(SignedArea(p)) < 1e-8)
                throw new ArgumentException("Kapalı ve geçerli dış kontur gerekli: " + (name ?? "isimsiz parça"));
            if (p.Any(q => q == null || !IsFinite(q.X) || !IsFinite(q.Y)))
                throw new ArgumentException("Kontur koordinatları geçersiz: " + name);
        }

        private static bool IsFinite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
        private static double Square(double value) { return value * value; }
        private static double SignedArea(IList<SmartNestPoint> p)
        {
            double a = 0;
            for (int i = 0; i < p.Count; i++) { var q = p[i]; var n = p[(i + 1) % p.Count]; a += q.X * n.Y - n.X * q.Y; }
            return a / 2.0;
        }
        private static IList<SmartNestPoint> Rotate(IList<SmartNestPoint> p, double deg)
        {
            double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
            return p.Select(q => new SmartNestPoint(q.X * c - q.Y * s, q.X * s + q.Y * c)).ToList();
        }
        private static IList<SmartNestPoint> Translate(IList<SmartNestPoint> p, double x, double y)
        {
            return p.Select(q => new SmartNestPoint(q.X + x, q.Y + y)).ToList();
        }
        private static void Pair(StringBuilder b, string code, string value) { b.Append(code).Append("\r\n").Append(value).Append("\r\n"); }
        private static string F(double d) { return d.ToString("0.########", CultureInfo.InvariantCulture); }
    }
}