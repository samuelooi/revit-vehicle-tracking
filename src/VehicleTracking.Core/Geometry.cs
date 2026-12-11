using System;
using System.Collections.Generic;
using System.Linq;

namespace VehicleTracking.Core
{
    /// <summary>Immutable 2D vector / point in metres (plan coordinates).</summary>
    public readonly struct Vec2
    {
        public readonly double X;
        public readonly double Y;

        public Vec2(double x, double y) { X = x; Y = y; }

        public static readonly Vec2 Zero = new Vec2(0, 0);

        public double Length => Math.Sqrt(X * X + Y * Y);
        public double LengthSquared => X * X + Y * Y;

        public Vec2 Normalized()
        {
            double l = Length;
            return l < 1e-12 ? Zero : new Vec2(X / l, Y / l);
        }

        /// <summary>Left-hand perpendicular (rotated +90°).</summary>
        public Vec2 Perp => new Vec2(-Y, X);

        public Vec2 Rotate(double radians)
        {
            double c = Math.Cos(radians), s = Math.Sin(radians);
            return new Vec2(X * c - Y * s, X * s + Y * c);
        }

        public static double Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;
        public static double Cross(Vec2 a, Vec2 b) => a.X * b.Y - a.Y * b.X;

        /// <summary>Signed angle from a to b in radians (positive = anticlockwise / left).</summary>
        public static double SignedAngle(Vec2 a, Vec2 b) => Math.Atan2(Cross(a, b), Dot(a, b));

        public static double Distance(Vec2 a, Vec2 b) => (a - b).Length;

        public static Vec2 operator +(Vec2 a, Vec2 b) => new Vec2(a.X + b.X, a.Y + b.Y);
        public static Vec2 operator -(Vec2 a, Vec2 b) => new Vec2(a.X - b.X, a.Y - b.Y);
        public static Vec2 operator -(Vec2 a) => new Vec2(-a.X, -a.Y);
        public static Vec2 operator *(Vec2 a, double k) => new Vec2(a.X * k, a.Y * k);
        public static Vec2 operator *(double k, Vec2 a) => new Vec2(a.X * k, a.Y * k);
        public static Vec2 operator /(Vec2 a, double k) => new Vec2(a.X / k, a.Y / k);

        public override string ToString() => $"({X:0.###}, {Y:0.###})";
    }

    /// <summary>An ordered list of points, optionally closed.</summary>
    public class Polyline2
    {
        public List<Vec2> Points { get; }
        public bool Closed { get; }
        public string Tag { get; set; }

        public Polyline2(IEnumerable<Vec2> points, bool closed, string tag = null)
        {
            Points = points.ToList();
            Closed = closed;
            Tag = tag;
        }
    }

    public static class PolylineUtils
    {
        public static double Length(IReadOnlyList<Vec2> pts)
        {
            double len = 0;
            for (int i = 1; i < pts.Count; i++) len += Vec2.Distance(pts[i - 1], pts[i]);
            return len;
        }

        /// <summary>Removes consecutive duplicate points (closer than tol).</summary>
        public static List<Vec2> Dedupe(IEnumerable<Vec2> pts, double tol = 1e-6)
        {
            var result = new List<Vec2>();
            foreach (var p in pts)
            {
                if (result.Count == 0 || Vec2.Distance(result[result.Count - 1], p) > tol)
                    result.Add(p);
            }
            return result;
        }

        /// <summary>Resamples a polyline at a uniform arc-length spacing. The last point is always kept.</summary>
        public static List<Vec2> Resample(IReadOnlyList<Vec2> input, double step)
        {
            var pts = Dedupe(input);
            var result = new List<Vec2>();
            if (pts.Count == 0) return result;
            result.Add(pts[0]);
            if (pts.Count == 1) return result;

            double total = Length(pts);
            int n = Math.Max(1, (int)Math.Round(total / step));
            double ds = total / n;

            int seg = 0;
            double segStart = 0;
            double segLen = Vec2.Distance(pts[0], pts[1]);
            for (int k = 1; k < n; k++)
            {
                double target = k * ds;
                while (segStart + segLen < target && seg < pts.Count - 2)
                {
                    segStart += segLen;
                    seg++;
                    segLen = Vec2.Distance(pts[seg], pts[seg + 1]);
                }
                double t = segLen < 1e-12 ? 0 : (target - segStart) / segLen;
                t = Math.Max(0, Math.Min(1, t));
                result.Add(pts[seg] + (pts[seg + 1] - pts[seg]) * t);
            }
            result.Add(pts[pts.Count - 1]);
            return result;
        }

        /// <summary>Douglas–Peucker simplification.</summary>
        public static List<Vec2> Simplify(IReadOnlyList<Vec2> pts, double tolerance, bool closed = false)
        {
            if (pts.Count < 3) return pts.ToList();
            if (closed)
            {
                // split the ring at the point farthest from the first point so both halves are open chains
                int far = 0; double best = -1;
                for (int i = 1; i < pts.Count; i++)
                {
                    double d = Vec2.Distance(pts[0], pts[i]);
                    if (d > best) { best = d; far = i; }
                }
                var a = pts.Take(far + 1).ToList();
                var b = pts.Skip(far).Concat(new[] { pts[0] }).ToList();
                var sa = Simplify(a, tolerance);
                var sb = Simplify(b, tolerance);
                sa.RemoveAt(sa.Count - 1);
                sb.RemoveAt(sb.Count - 1);
                sa.AddRange(sb);
                return sa;
            }

            var keep = new bool[pts.Count];
            keep[0] = keep[pts.Count - 1] = true;
            var stack = new Stack<(int, int)>();
            stack.Push((0, pts.Count - 1));
            while (stack.Count > 0)
            {
                var (s, e) = stack.Pop();
                double maxD = 0; int idx = -1;
                for (int i = s + 1; i < e; i++)
                {
                    double d = DistanceToSegment(pts[i], pts[s], pts[e]);
                    if (d > maxD) { maxD = d; idx = i; }
                }
                if (idx >= 0 && maxD > tolerance)
                {
                    keep[idx] = true;
                    stack.Push((s, idx));
                    stack.Push((idx, e));
                }
            }
            var result = new List<Vec2>();
            for (int i = 0; i < pts.Count; i++) if (keep[i]) result.Add(pts[i]);
            return result;
        }

        public static double DistanceToSegment(Vec2 p, Vec2 a, Vec2 b)
        {
            var ab = b - a;
            double l2 = ab.LengthSquared;
            if (l2 < 1e-18) return Vec2.Distance(p, a);
            double t = Math.Max(0, Math.Min(1, Vec2.Dot(p - a, ab) / l2));
            return Vec2.Distance(p, a + ab * t);
        }

        /// <summary>Andrew's monotone chain convex hull, anticlockwise.</summary>
        public static List<Vec2> ConvexHull(IEnumerable<Vec2> input)
        {
            var pts = input.OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
            if (pts.Count < 3) return pts;
            var hull = new Vec2[2 * pts.Count];
            int k = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                while (k >= 2 && Vec2.Cross(hull[k - 1] - hull[k - 2], pts[i] - hull[k - 2]) <= 0) k--;
                hull[k++] = pts[i];
            }
            for (int i = pts.Count - 2, t = k + 1; i >= 0; i--)
            {
                while (k >= t && Vec2.Cross(hull[k - 1] - hull[k - 2], pts[i] - hull[k - 2]) <= 0) k--;
                hull[k++] = pts[i];
            }
            return hull.Take(k - 1).ToList();
        }

        public static double SignedArea(IReadOnlyList<Vec2> ring)
        {
            double a = 0;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                a += Vec2.Cross(ring[j], ring[i]);
            return a / 2;
        }
    }
}
