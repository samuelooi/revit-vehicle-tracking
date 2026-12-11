using System;
using System.Collections.Generic;
using System.Linq;

namespace VehicleTracking.Core
{
    /// <summary>Full-lock turning circle of a vehicle (steady state), centred on the origin, turning left.</summary>
    public class TurningCircle
    {
        public Vehicle Vehicle;
        public double CentrelineRadius;      // front axle centre
        public double OuterBodyRadius;       // wall to wall
        public double InnerBodyRadius;
        public double OuterFrontTyreRadius;  // kerb to kerb
        public double InnerRearTyreRadius;
        public VehicleState Pose;            // a representative pose on the circle

        /// <summary>
        /// Turning radii the AASHTO way: drive in straight, then turn 180° at full lock (front axle on the
        /// centreline radius), and measure the extremes during the turn. Long semitrailers never settle onto
        /// a full circle (they would jack-knife), so a 180° turn is the meaningful template for every vehicle.
        /// </summary>
        public static TurningCircle Compute(Vehicle v, double turnDeg = 180)
        {
            v.Validate();
            double rc = v.MinCentrelineRadiusM;
            double approach = v.OverallLengthMm / 1000.0 * 1.5 + 5;
            var path = new List<Vec2>();
            int na = (int)Math.Ceiling(approach / 0.05);
            for (int i = 0; i <= na; i++) path.Add(new Vec2(-approach + approach * i / na, -rc));
            double turn = turnDeg * Math.PI / 180;
            int n = (int)Math.Ceiling(rc * turn / 0.05);
            for (int i = 1; i <= n; i++)
            {
                double a = -Math.PI / 2 + turn * i / n;
                path.Add(new Vec2(Math.Cos(a) * rc, Math.Sin(a) * rc));
            }
            // exit straight: trailers keep cutting in after the front axle has finished turning
            var endDir = new Vec2(-Math.Sin(-Math.PI / 2 + turn), Math.Cos(-Math.PI / 2 + turn));
            var endPt = path[path.Count - 1];
            for (int i = 1; i <= na; i++) path.Add(endPt + endDir * (approach * i / na));
            var r = Simulator.Run(v, path, new SimulationSettings { CheckSteeringRate = false, OutlineIntervalM = 0, SteeringToleranceDeg = 5 });
            // only geometry inside the turn sector counts (not the approach or exit legs)
            double a0 = -Math.PI / 2, a1 = a0 + turn;
            bool InSector(Vec2 p) { double a = Math.Atan2(p.Y, p.X); if (a < a0 - 1e-9) a += 2 * Math.PI; return a >= a0 - 1e-9 && a <= a1 + 1e-9; }
            int start = 0;

            var tc = new TurningCircle { Vehicle = v, CentrelineRadius = rc, InnerBodyRadius = double.MaxValue, InnerRearTyreRadius = double.MaxValue };
            var o = Vec2.Zero;
            for (int i = start; i < r.States.Count; i++)
            {
                var s = r.States[i];
                for (int k = 0; k < v.Units.Count; k++)
                {
                    var body = Simulator.BodyPolygon(v, k, s.Units[k]);
                    foreach (var p in body) if (InSector(p)) tc.OuterBodyRadius = Math.Max(tc.OuterBodyRadius, p.Length);
                    if (body.Any(InSector)) tc.InnerBodyRadius = Math.Min(tc.InnerBodyRadius, DistanceToPolygon(o, body));

                    var wheels = Simulator.WheelPolygons(v, k, s.Units[k], s.SteeringDeg);
                    if (k == 0)
                        foreach (var p in wheels[0].Concat(wheels[1])) if (InSector(p)) tc.OuterFrontTyreRadius = Math.Max(tc.OuterFrontTyreRadius, p.Length);
                    foreach (var wpoly in wheels.Skip(k == 0 ? 2 : 0))
                        if (wpoly.Any(InSector)) tc.InnerRearTyreRadius = Math.Min(tc.InnerRearTyreRadius, DistanceToPolygon(o, wpoly));
                }
            }
            int arcEnd = Math.Min(r.States.Count - 1, na + n);
            tc.Pose = r.States[arcEnd];
            tc.TurnDeg = turnDeg;
            return tc;
        }

        public double TurnDeg;

        static double DistanceToPolygon(Vec2 p, List<Vec2> poly)
        {
            if (Inside(p, poly)) return 0;
            double d = double.MaxValue;
            for (int i = 0; i < poly.Count; i++)
                d = Math.Min(d, PolylineUtils.DistanceToSegment(p, poly[i], poly[(i + 1) % poly.Count]));
            return d;
        }

        static bool Inside(Vec2 p, List<Vec2> poly)
        {
            bool c = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y) &&
                    p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X) c = !c;
            return c;
        }
    }

    /// <summary>Tangent arc (fillet) between an entry line and an exit line, for drawing turning paths.</summary>
    public class FilletPath
    {
        public Vec2 Start, TangentIn, ArcMid, TangentOut, End, Centre, Corner;
        public double Radius, TurnAngleDeg;
        public bool EntryTooShort, ExitTooShort;

        /// <param name="entryA">Entry line: the end the vehicle comes from.</param>
        /// <param name="entryB">Entry line: the end nearer the corner.</param>
        /// <param name="exitA">Exit line: the end nearer the corner.</param>
        /// <param name="exitB">Exit line: the end the vehicle leaves towards.</param>
        public static FilletPath Compute(Vec2 entryA, Vec2 entryB, Vec2 exitA, Vec2 exitB, double radius)
        {
            var d1 = (entryB - entryA).Normalized();
            var d2 = (exitB - exitA).Normalized();
            double cross = Vec2.Cross(d1, d2);
            if (Math.Abs(cross) < 1e-6) throw new ArgumentException("The two lines are parallel - there is no corner to turn.");

            // intersection of the two (infinite) lines
            double t = Vec2.Cross(exitA - entryA, d2) / cross;
            var corner = entryA + d1 * t;
            double theta = Vec2.SignedAngle(d1, d2);
            if (Math.Abs(theta) > Math.PI * 0.97) throw new ArgumentException("The exit line doubles back on the entry line - use two turns.");

            double tangentLen = radius * Math.Tan(Math.Abs(theta) / 2);
            var t1 = corner - d1 * tangentLen;
            var t2 = corner + d2 * tangentLen;
            var normal = d1.Perp * Math.Sign(theta);
            var centre = t1 + normal * radius;
            var mid = centre + ((t1 + t2) / 2 - centre).Normalized() * radius;
            if (Math.Abs(theta) < 1e-3) mid = (t1 + t2) / 2;

            return new FilletPath
            {
                Start = entryA, TangentIn = t1, ArcMid = mid, TangentOut = t2, End = exitB, Centre = centre, Corner = corner,
                Radius = radius, TurnAngleDeg = theta * 180 / Math.PI,
                EntryTooShort = Vec2.Dot(t1 - entryA, d1) < 0,
                ExitTooShort = Vec2.Dot(exitB - t2, d2) < 0,
            };
        }
    }
}
