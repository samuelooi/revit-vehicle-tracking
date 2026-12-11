using System;
using System.Collections.Generic;
using System.Linq;

namespace VehicleTracking.Core
{
    /// <summary>
    /// Vertical checks for a swept path on ramps: maximum gradient along the path, and whether the
    /// vehicle's underside (front overhang, rear overhang, between the axles) touches the floor at
    /// grade breaks. Each unit rests on a straight "ground line" through its supports
    /// (front axle or kingpin, and rear axle); the underside is that line plus the clearance.
    /// </summary>
    public static class RampCheck
    {
        const double Mm = 0.001;

        public class Report
        {
            public bool Checked;
            public string SkippedReason;
            public double MaxGradePercent;
            public Vec2 MaxGradeLocation;
            public double MaxGradeDistance;
            public int GroundContacts;
        }

        /// <param name="elevation">Floor height at (x, y) in metres, NaN where there is no floor.</param>
        public static Report Run(SweptPathResult r, Func<double, double, double> elevation)
        {
            var rep = new Report();
            var v = r.Vehicle;
            if (r.States.Count < 2) return rep;

            // cache (vertices repeat a lot along a path)
            var cache = new Dictionary<(long, long), double>();
            double Z(Vec2 p)
            {
                var key = ((long)Math.Round(p.X * 200), (long)Math.Round(p.Y * 200)); // 5 mm cells
                if (!cache.TryGetValue(key, out double z)) cache[key] = z = elevation(p.X, p.Y);
                return z;
            }

            // ---- gradient along the reference path (front axle forwards, rear axle otherwise), over a 2 m base
            double ds = r.PathLength / Math.Max(1, r.States.Count - 1);
            int w = Math.Max(1, (int)Math.Round(1.0 / Math.Max(1e-6, ds)));
            bool frontRef = r.Settings.Direction == DriveDirection.Forward;
            Vec2 Ref(int i) => frontRef ? r.States[i].Units[0].Front : r.States[i].Units[0].Rear;
            int stride = Math.Max(1, (int)Math.Round(0.1 / Math.Max(1e-6, ds)));
            for (int i = 0; i < r.States.Count; i += stride)
            {
                int a = Math.Max(0, i - w), b = Math.Min(r.States.Count - 1, i + w);
                double run = r.States[b].Distance - r.States[a].Distance;
                if (run < 0.5) continue;
                double za = Z(Ref(a)), zb = Z(Ref(b));
                if (double.IsNaN(za) || double.IsNaN(zb)) continue;
                // horizontal run between the two plan points (paths can double back at cusps)
                double plan = Vec2.Distance(Ref(a), Ref(b));
                if (plan < 0.5) continue;
                double g = Math.Abs(zb - za) / plan * 100;
                if (g > rep.MaxGradePercent)
                {
                    rep.MaxGradePercent = g;
                    rep.MaxGradeLocation = Ref(i);
                    rep.MaxGradeDistance = r.States[i].Distance;
                }
            }
            r.MaxGradePercent = rep.MaxGradePercent;
            r.MaxGradeLocation = rep.MaxGradeLocation;
            rep.Checked = true;

            // ---- underside contact
            if (!v.HasClearances)
            {
                rep.SkippedReason = "the vehicle has no underside clearances in the library";
                return rep;
            }

            int nu = v.Units.Count;
            var intrusion = new double[nu][];
            for (int k = 0; k < nu; k++) intrusion[k] = new double[r.States.Count];

            for (int i = 0; i < r.States.Count; i += stride)
            {
                var s = r.States[i];
                double prevA = double.NaN, prevB = double.NaN;
                Vec2 prevPa = default, prevPb = default;
                for (int k = 0; k < nu; k++)
                {
                    var u = v.Units[k];
                    var us = s.Units[k];
                    var h = us.Heading;
                    var n = h.Perp;
                    double L = u.Wheelbase * Mm;

                    // ground heights at the supports
                    double zA, zB = Z(us.Rear);
                    if (k == 0) zA = Z(us.Front);
                    else
                    {
                        // kingpin rides on the previous unit's ground line
                        double t = Project(us.Front, prevPa, prevPb);
                        zA = prevA + (prevB - prevA) * t;
                    }
                    if (double.IsNaN(zA) || double.IsNaN(zB)) break;

                    double GroundLine(double sAlong) => zA + (zB - zA) * (sAlong / L); // sAlong measured backwards from A

                    double worst = 0;
                    void Probe(double sAlong, double clearanceMm)
                    {
                        var centre = us.Front - h * sAlong;
                        double underside = GroundLine(sAlong) + clearanceMm * Mm;
                        foreach (double lat in new[] { -0.5, 0, 0.5 })
                        {
                            var p = centre + n * (lat * u.BodyWidth * Mm);
                            double zf = Z(p);
                            if (double.IsNaN(zf)) continue;
                            worst = Math.Max(worst, zf - underside);
                        }
                    }
                    Probe(-u.FrontOverhang * Mm, u.FrontOverhangClearance);       // front of body
                    Probe(-u.FrontOverhang * Mm * 0.5, u.FrontOverhangClearance);
                    for (int j = 1; j <= 5; j++) Probe(L * j / 6.0, u.UnderbodyClearance); // between the axles
                    Probe(L + u.RearOverhang * Mm * 0.5, u.RearOverhangClearance);
                    Probe(L + u.RearOverhang * Mm, u.RearOverhangClearance);       // back of body
                    intrusion[k][i] = worst * 1000;

                    prevA = zA; prevB = zB; prevPa = us.Front; prevPb = us.Rear;
                }
            }

            // carry each sample over the poses up to the next one so contacts form continuous stretches
            for (int k = 0; k < nu; k++)
                for (int i = 0; i < r.States.Count; i++)
                    if (i % stride != 0) intrusion[k][i] = intrusion[k][i - i % stride];

            int before = r.Violations.Count;
            for (int k = 0; k < nu; k++)
            {
                int kk = k;
                Simulator.Collect(r, ViolationKind.GroundContact, i => intrusion[kk][i], 5, 0, v.Units[k].Name);
            }
            rep.GroundContacts = r.Violations.Count - before;
            return rep;
        }

        /// <summary>Parameter of p projected on the line a→b (0 at a, 1 at b), unclamped.</summary>
        static double Project(Vec2 p, Vec2 a, Vec2 b)
        {
            var ab = b - a;
            double l2 = ab.LengthSquared;
            return l2 < 1e-12 ? 0 : Vec2.Dot(p - a, ab) / l2;
        }
    }
}
