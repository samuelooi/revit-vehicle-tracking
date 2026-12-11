using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using LibTessDotNet;

namespace VehicleTracking.Core
{
    public readonly struct Vec3
    {
        public readonly double X, Y, Z;
        public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";
    }

    /// <summary>Closed triangle mesh, outward-facing (anticlockwise seen from outside), metres.</summary>
    public class TriangleMesh
    {
        public List<Vec3> Vertices = new List<Vec3>();
        public List<int[]> Triangles = new List<int[]>();
        public int SampledPoints;
        public int UnsupportedPoints;   // points with no floor below (elevation borrowed from the nearest supported point)
        public double MinZ, MaxZ;

        /// <summary>Every edge is used exactly twice, in opposite directions (closed, consistently oriented).</summary>
        public bool IsWatertight()
        {
            var edges = new Dictionary<(int, int), int>();
            foreach (var t in Triangles)
                for (int i = 0; i < 3; i++)
                {
                    var e = (t[i], t[(i + 1) % 3]);
                    edges[e] = edges.TryGetValue(e, out int c) ? c + 1 : 1;
                }
            foreach (var kv in edges)
            {
                if (kv.Value != 1) return false;
                if (!edges.TryGetValue((kv.Key.Item2, kv.Key.Item1), out int back) || back != 1) return false;
            }
            return true;
        }

        public double Volume()
        {
            double v = 0;
            foreach (var t in Triangles)
            {
                var a = Vertices[t[0]]; var b = Vertices[t[1]]; var c = Vertices[t[2]];
                v += (a.X * (b.Y * c.Z - b.Z * c.Y) - a.Y * (b.X * c.Z - b.Z * c.X) + a.Z * (b.X * c.Y - b.Y * c.X)) / 6;
            }
            return v;
        }
    }

    /// <summary>
    /// Turns a 2D swept envelope into a closed 3D volume whose underside follows a surface
    /// (e.g. ramp floors) and whose top is offset vertically by a fixed height.
    /// The envelope is cut on a regular grid so the underside can follow slopes and breaks.
    /// All vertices are snapped to whole millimetres so neighbouring pieces share vertices exactly.
    /// </summary>
    public static class EnvelopeMesher
    {
        const double Scale = 1000.0; // metres -> mm

        /// <param name="rings">Envelope rings (outer anticlockwise, holes clockwise), metres.</param>
        /// <param name="height">Height above the surface, metres.</param>
        /// <param name="cellSize">Grid size for following the surface, metres.</param>
        /// <param name="elevation">Surface elevation at (x, y) in metres, or NaN where there is no surface.</param>
        public static TriangleMesh Build(IReadOnlyList<List<Vec2>> rings, double height, double cellSize,
            Func<double, double, double> elevation)
        {
            long g = Math.Max(10, (long)Math.Round(cellSize * Scale));

            // 1. rings in mm, simplified, with a vertex added wherever an edge crosses a grid line
            var paths = new Paths64();
            foreach (var ring in rings)
            {
                var simple = PolylineUtils.Simplify(ring, 0.005, true);
                var p = new Path64();
                foreach (var q in simple) p.Add(new Point64((long)Math.Round(q.X * Scale), (long)Math.Round(q.Y * Scale)));
                p = Dedupe(p);
                if (p.Count >= 3) paths.Add(Subdivide(p, g));
            }
            if (paths.Count == 0) throw new ArgumentException("The swept envelope is empty.");

            var vertexIndex = new Dictionary<(long, long), int>();
            var xy = new List<Point64>();
            int V(Point64 p)
            {
                if (!vertexIndex.TryGetValue((p.X, p.Y), out int i))
                {
                    i = xy.Count;
                    vertexIndex[(p.X, p.Y)] = i;
                    xy.Add(p);
                }
                return i;
            }

            var floorTris = new List<int[]>(); // anticlockwise seen from above

            // 2. clip the envelope into grid cells and triangulate each piece
            long minX = paths.Min(p => p.Min(q => q.X)), maxX = paths.Max(p => p.Max(q => q.X));
            long minY = paths.Min(p => p.Min(q => q.Y)), maxY = paths.Max(p => p.Max(q => q.Y));
            long gx0 = FloorDiv(minX, g), gx1 = FloorDiv(maxX, g);
            long gy0 = FloorDiv(minY, g), gy1 = FloorDiv(maxY, g);

            for (long ix = gx0; ix <= gx1; ix++)
            {
                // pre-clip to the column to keep each cell clip cheap
                var colRect = new Path64 { new Point64(ix * g, minY - g), new Point64((ix + 1) * g, minY - g),
                    new Point64((ix + 1) * g, maxY + g), new Point64(ix * g, maxY + g) };
                var column = Intersect(paths, colRect);
                if (column.Count == 0) continue;
                for (long iy = gy0; iy <= gy1; iy++)
                {
                    var cell = new Path64 { new Point64(ix * g, iy * g), new Point64((ix + 1) * g, iy * g),
                        new Point64((ix + 1) * g, (iy + 1) * g), new Point64(ix * g, (iy + 1) * g) };
                    var piece = Intersect(column, cell);
                    if (piece.Count == 0) continue;
                    Triangulate(piece, ix * g, iy * g, V, floorTris);
                }
            }

            // 3. elevations
            var mesh = new TriangleMesh();
            var z = new double[xy.Count];
            var known = new List<int>();
            for (int i = 0; i < xy.Count; i++)
            {
                z[i] = elevation(xy[i].X / Scale, xy[i].Y / Scale);
                if (!double.IsNaN(z[i]) && !double.IsInfinity(z[i])) known.Add(i);
            }
            mesh.SampledPoints = xy.Count;
            mesh.UnsupportedPoints = xy.Count - known.Count;
            if (known.Count == 0) throw new InvalidOperationException("No floor was found under the swept path.");
            if (known.Count < xy.Count) FillFromNearest(xy, z, known);

            int n = xy.Count;
            for (int i = 0; i < n; i++) mesh.Vertices.Add(new Vec3(xy[i].X / Scale, xy[i].Y / Scale, z[i]));
            for (int i = 0; i < n; i++) mesh.Vertices.Add(new Vec3(xy[i].X / Scale, xy[i].Y / Scale, z[i] + height));
            mesh.MinZ = z.Min();
            mesh.MaxZ = z.Max() + height;

            // 4. underside (faces down), top (faces up)
            foreach (var t in floorTris)
            {
                mesh.Triangles.Add(new[] { t[0], t[2], t[1] });
                mesh.Triangles.Add(new[] { t[0] + n, t[1] + n, t[2] + n });
            }

            // 5. walls along every ring edge (outside is on the right of an anticlockwise outer / clockwise hole)
            foreach (var ring in paths)
            {
                for (int i = 0; i < ring.Count; i++)
                {
                    int a = vertexIndex.TryGetValue((ring[i].X, ring[i].Y), out int ia) ? ia : -1;
                    var nb = ring[(i + 1) % ring.Count];
                    int b = vertexIndex.TryGetValue((nb.X, nb.Y), out int ib) ? ib : -1;
                    if (a < 0 || b < 0 || a == b) continue;
                    mesh.Triangles.Add(new[] { a, b, b + n });
                    mesh.Triangles.Add(new[] { a, b + n, a + n });
                }
            }
            return mesh;
        }

        static long FloorDiv(long a, long b) => (long)Math.Floor((double)a / b);

        static Path64 Dedupe(Path64 p)
        {
            var r = new Path64();
            foreach (var q in p) if (r.Count == 0 || r[r.Count - 1] != q) r.Add(q);
            while (r.Count > 1 && r[r.Count - 1] == r[0]) r.RemoveAt(r.Count - 1);
            return r;
        }

        /// <summary>Adds a vertex wherever an edge crosses a grid line (x or y a multiple of g).</summary>
        static Path64 Subdivide(Path64 ring, long g)
        {
            var result = new Path64();
            for (int i = 0; i < ring.Count; i++)
            {
                var a = ring[i];
                var b = ring[(i + 1) % ring.Count];
                result.Add(a);
                var cuts = new List<(double t, Point64 p)>();
                AddCrossings(a.X, b.X, g, t => cuts.Add((t, new Point64(Lerp(a.X, b.X, t, true), (long)Math.Round(a.Y + (b.Y - a.Y) * t)))));
                AddCrossings(a.Y, b.Y, g, t => cuts.Add((t, new Point64((long)Math.Round(a.X + (b.X - a.X) * t), Lerp(a.Y, b.Y, t, true)))));
                foreach (var c in cuts.OrderBy(c => c.t))
                {
                    // a crossing within 2 mm of the other grid direction is snapped onto the grid corner,
                    // so it coincides with the corner vertex the cell clipping creates (no hairline cracks)
                    var q = new Point64(Snap(c.p.X, g), Snap(c.p.Y, g));
                    if (q != result[result.Count - 1] && q != b) result.Add(q);
                }
            }
            return Dedupe(result);
        }

        static long Snap(long v, long g)
        {
            long k = (long)Math.Round((double)v / g) * g;
            return Math.Abs(v - k) <= 2 ? k : v;
        }

        static long Lerp(long a, long b, double t, bool snap) => (long)Math.Round(a + (b - a) * t);

        static void AddCrossings(long a, long b, long g, Action<double> add)
        {
            if (a == b) return;
            long lo = Math.Min(a, b), hi = Math.Max(a, b);
            for (long k = FloorDiv(lo, g) + 1; k * g < hi; k++)
            {
                double t = (double)(k * g - a) / (b - a);
                if (t > 0 && t < 1) add(t);
            }
        }

        static Paths64 Intersect(Paths64 subject, Path64 rect)
        {
            var c = new Clipper64 { PreserveCollinear = true };
            c.AddSubject(subject);
            c.AddClip(new Paths64 { rect });
            var sol = new Paths64();
            c.Execute(ClipType.Intersection, FillRule.NonZero, sol);
            return sol;
        }

        static void Triangulate(Paths64 piece, long ox, long oy, Func<Point64, int> V, List<int[]> tris)
        {
            // local float coordinates keep LibTess precise; output vertices are mapped back to the exact inputs
            var tess = new Tess();
            var inputs = new List<Point64>();
            foreach (var path in piece)
            {
                var contour = new ContourVertex[path.Count];
                for (int i = 0; i < path.Count; i++)
                {
                    contour[i].Position = new LibTessDotNet.Vec3(path[i].X - ox, path[i].Y - oy, 0);
                    inputs.Add(path[i]);
                }
                tess.AddContour(contour, ContourOrientation.Original);
            }
            tess.Tessellate(WindingRule.Positive, ElementType.Polygons, 3);
            var map = new int[tess.VertexCount];
            for (int i = 0; i < tess.VertexCount; i++)
            {
                var pos = tess.Vertices[i].Position;
                long x = (long)Math.Round(pos.X) + ox, y = (long)Math.Round(pos.Y) + oy;
                // snap to the nearest original vertex (LibTess may add a vertex only at a self-intersection)
                var best = new Point64(x, y);
                long bestD = long.MaxValue;
                foreach (var q in inputs)
                {
                    long d = Math.Abs(q.X - x) + Math.Abs(q.Y - y);
                    if (d < bestD) { bestD = d; best = q; }
                }
                map[i] = V(bestD <= 1 ? best : new Point64(x, y));
            }
            for (int i = 0; i < tess.ElementCount; i++)
            {
                int a = map[tess.Elements[i * 3]], b = map[tess.Elements[i * 3 + 1]], c = map[tess.Elements[i * 3 + 2]];
                if (a < 0 || b < 0 || c < 0 || a == b || b == c || a == c) continue;
                tris.Add(new[] { a, b, c });
            }
        }

        static void FillFromNearest(List<Point64> xy, double[] z, List<int> known)
        {
            for (int i = 0; i < xy.Count; i++)
            {
                if (!double.IsNaN(z[i]) && !double.IsInfinity(z[i])) continue;
                double best = double.MaxValue; double val = 0;
                foreach (int k in known)
                {
                    double dx = xy[k].X - xy[i].X, dy = xy[k].Y - xy[i].Y;
                    double d = dx * dx + dy * dy;
                    if (d < best) { best = d; val = z[k]; }
                }
                z[i] = val;
            }
        }
    }
}
