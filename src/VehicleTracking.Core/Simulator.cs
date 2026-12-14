using System;
using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;

namespace VehicleTracking.Core
{
    /// <summary>
    /// Forward: the path is the centre of the front (steered) axle, vehicle driving forwards.
    /// Reverse: the path is the centre of the rear axle, vehicle driving backwards (rigid vehicles only).
    /// Mixed:   the path is the centre of the rear axle; the vehicle starts forwards and changes
    ///          direction at every cusp (where the path doubles back on itself).
    /// </summary>
    public enum DriveDirection { Forward, Reverse, Mixed }

    public class SimulationSettings
    {
        /// <summary>Integration step along the path, metres.</summary>
        public double StepM { get; set; } = 0.05;

        /// <summary>Design speed, used for the steering-rate (lock-to-lock) check.</summary>
        public double SpeedKmh { get; set; } = 10;

        /// <summary>Spacing of the vehicle outlines drawn along the path, metres. 0 = start, end and reversing points only.</summary>
        public double OutlineIntervalM { get; set; } = 5;

        public DriveDirection Direction { get; set; } = DriveDirection.Forward;

        /// <summary>Mixed mode only: start the manoeuvre reversing.</summary>
        public bool StartReversing { get; set; } = false;

        public bool CheckSteeringRate { get; set; } = true;
        public bool IncludeWheelsInEnvelope { get; set; } = false;

        /// <summary>Tolerance added to the steering lock before a violation is reported, degrees.</summary>
        public double SteeringToleranceDeg { get; set; } = 0.5;

        /// <summary>A path vertex that turns by more than this is treated as a reversing point (Mixed mode).</summary>
        public double CuspAngleDeg { get; set; } = 120;
    }

    public class UnitState
    {
        /// <summary>Front axle centre (unit 0) or kingpin (trailers).</summary>
        public Vec2 Front;
        /// <summary>Effective rear axle centre.</summary>
        public Vec2 Rear;
        /// <summary>Unit heading (rear → front), unit vector.</summary>
        public Vec2 Heading;
    }

    public class VehicleState
    {
        public double Distance;
        public UnitState[] Units;
        /// <summary>Front axle centreline steering angle, degrees (+ = left).</summary>
        public double SteeringDeg;
        /// <summary>Articulation angle between unit i-1 and unit i (index 0 unused), degrees.</summary>
        public double[] ArticulationDeg;
        public bool Reversing;
        /// <summary>Index of the forward/reverse leg this pose belongs to.</summary>
        public int Segment;
    }

    public enum ViolationKind { SteeringLock, SteeringRate, Articulation, ReversingPoint, GroundContact }

    public class Violation
    {
        public ViolationKind Kind;
        public double StartDistance;
        public double EndDistance;
        public Vec2 Location;
        public double WorstValue;
        public double Limit;
        public string UnitName;
        public int StartIndex;
        public int EndIndex;

        public override string ToString()
        {
            string what;
            switch (Kind)
            {
                case ViolationKind.SteeringLock: what = $"Steering lock exceeded: {WorstValue:0.0}° > {Limit:0.0}°"; break;
                case ViolationKind.SteeringRate: what = $"Steering too fast for speed: {WorstValue:0.0}°/s > {Limit:0.0}°/s"; break;
                case ViolationKind.ReversingPoint:
                    return $"Reversing point at {StartDistance:0.0} m: the path changes heading by {WorstValue:0}° - the vehicle cannot pivot on the spot";
                case ViolationKind.GroundContact:
                    what = $"{UnitName} grounds on the floor: {WorstValue:0} mm into the underside clearance"; break;
                default: what = $"Jack-knife ({UnitName}): {WorstValue:0.0}° > {Limit:0.0}°"; break;
            }
            return $"{what} between {StartDistance:0.0} m and {EndDistance:0.0} m";
        }
    }

    public class SweptPathResult
    {
        public Vehicle Vehicle;
        public SimulationSettings Settings;
        public List<Vec2> Path = new List<Vec2>();
        public List<VehicleState> States = new List<VehicleState>();

        /// <summary>Boundary rings of the swept body envelope (outer rings anticlockwise, holes clockwise).</summary>
        public List<List<Vec2>> Envelope = new List<List<Vec2>>();

        /// <summary>Paths traced by the outside edge of each tyre.</summary>
        public List<Polyline2> WheelTracks = new List<Polyline2>();

        /// <summary>Vehicle outlines at the requested interval (body, wheels, axles).</summary>
        public List<List<Polyline2>> Outlines = new List<List<Polyline2>>();

        public List<Violation> Violations = new List<Violation>();

        /// <summary>State indices where the vehicle changes direction.</summary>
        public List<int> ReversingPoints = new List<int>();

        public double PathLength => States.Count == 0 ? 0 : States[States.Count - 1].Distance;
        public double MaxSteeringDeg => States.Count == 0 ? 0 : States.Max(s => Math.Abs(s.SteeringDeg));
        public double MaxArticulationDeg => States.Count == 0 ? 0 : States.Max(s => s.ArticulationDeg.Length > 1 ? s.ArticulationDeg.Skip(1).Max(Math.Abs) : 0);
        public double MaxSteeringRateDegPerSec;
        public double SteeringRateLimitDegPerSec;
        public double EnvelopeArea => Envelope.Sum(r => PolylineUtils.SignedArea(r));

        /// <summary>Ramp check results (NaN when no floor surface was given).</summary>
        public double MaxGradePercent = double.NaN;
        public Vec2 MaxGradeLocation;

        /// <summary>The envelope grown by a clearance (metres, round corners).</summary>
        public List<List<Vec2>> OffsetEnvelope(double clearanceM)
        {
            if (clearanceM <= 0) return Envelope.Select(r => r.ToList()).ToList();
            const double scale = 1000.0;
            var paths = new Paths64();
            foreach (var ring in Envelope)
            {
                var p = new Path64();
                foreach (var q in ring) p.Add(new Point64((long)Math.Round(q.X * scale), (long)Math.Round(q.Y * scale)));
                paths.Add(p);
            }
            var grown = Clipper.InflatePaths(paths, clearanceM * scale, JoinType.Round, EndType.Polygon, 2.0, 5.0);
            grown = Clipper.SimplifyPaths(grown, 2.0);
            var result = grown.Where(p => p.Count >= 3)
                .Select(p => p.Select(q => new Vec2(q.X / scale, q.Y / scale)).ToList())
                .Where(r => Math.Abs(PolylineUtils.SignedArea(r)) > 0.01).ToList();
            result.Sort((a, b) => Math.Abs(PolylineUtils.SignedArea(b)).CompareTo(Math.Abs(PolylineUtils.SignedArea(a))));
            return result;
        }
    }

    /// <summary>
    /// Kinematic swept-path simulation using the bicycle (single-track) model.
    /// Forward: the front-axle centre follows the path exactly and every following axle tracks it
    /// as a tractrix (no tyre slip), the same principle used by AutoTURN / Vehicle Tracking.
    /// Reverse / Mixed: the rear axle follows the path; with no lateral slip its heading is the path tangent.
    /// </summary>
    public static class Simulator
    {
        const double Mm = 0.001;

        public static SweptPathResult Run(Vehicle vehicle, IReadOnlyList<Vec2> path, SimulationSettings settings)
        {
            vehicle.Validate();
            var raw = PolylineUtils.Dedupe(path);
            if (raw.Count < 2 || PolylineUtils.Length(raw) < settings.StepM)
                throw new ArgumentException("The path is too short.");

            // split at reversing points (Mixed only) and resample each leg separately
            var legs = settings.Direction == DriveDirection.Mixed
                ? SplitAtCusps(raw, settings.CuspAngleDeg)
                : new List<List<Vec2>> { raw };

            var pts = new List<Vec2>();
            var legOf = new List<int>();
            var reversing = new List<bool>();
            for (int l = 0; l < legs.Count; l++)
            {
                var leg = PolylineUtils.Resample(legs[l], settings.StepM);
                bool rev;
                switch (settings.Direction)
                {
                    case DriveDirection.Forward: rev = false; break;
                    case DriveDirection.Reverse: rev = true; break;
                    default: rev = settings.StartReversing ^ (l % 2 == 1); break;
                }
                if (rev && vehicle.IsArticulated)
                    throw new NotSupportedException("Reversing is only supported for rigid (single-unit) vehicles.");
                for (int i = l == 0 ? 0 : 1; i < leg.Count; i++)
                {
                    pts.Add(leg[i]);
                    legOf.Add(l);
                    reversing.Add(rev);
                }
                // the joint point belongs to both legs; it was added for the previous leg
            }
            if (pts.Count < 2) throw new ArgumentException("The path is too short.");

            var result = new SweptPathResult { Vehicle = vehicle, Settings = settings, Path = pts };

            if (settings.Direction == DriveDirection.Forward) SimulateFrontReference(vehicle, pts, result);
            else SimulateRearReference(vehicle, pts, legOf, reversing, result);

            for (int i = 1; i < result.States.Count; i++)
                if (result.States[i].Segment != result.States[i - 1].Segment) result.ReversingPoints.Add(i - 1);

            ComputeSteering(result);
            FindViolations(result);
            BuildEnvelope(result);
            BuildWheelTracks(result);
            BuildOutlines(result);
            return result;
        }

        /// <summary>Splits a polyline at vertices where it doubles back (turn angle above the threshold).</summary>
        public static List<List<Vec2>> SplitAtCusps(List<Vec2> pts, double cuspAngleDeg)
        {
            var legs = new List<List<Vec2>>();
            var cur = new List<Vec2> { pts[0] };
            double limit = cuspAngleDeg * Math.PI / 180;
            for (int i = 1; i < pts.Count; i++)
            {
                cur.Add(pts[i]);
                if (i < pts.Count - 1)
                {
                    var a = pts[i] - pts[i - 1];
                    var b = pts[i + 1] - pts[i];
                    if (Math.Abs(Vec2.SignedAngle(a, b)) > limit)
                    {
                        legs.Add(cur);
                        cur = new List<Vec2> { pts[i] };
                    }
                }
            }
            legs.Add(cur);
            return legs.Where(l => l.Count >= 2 && PolylineUtils.Length(l) > 1e-6).ToList();
        }

        // ------------------------------------------------------------------ kinematics

        static Vec2 InitialDirection(IReadOnlyList<Vec2> pts, double lookAheadM)
        {
            var p0 = pts[0];
            for (int i = 1; i < pts.Count; i++)
                if (Vec2.Distance(p0, pts[i]) >= lookAheadM) return (pts[i] - p0).Normalized();
            return (pts[pts.Count - 1] - p0).Normalized();
        }

        static void SimulateFrontReference(Vehicle v, List<Vec2> pts, SweptPathResult result)
        {
            int nu = v.Units.Count;
            var h0 = InitialDirection(pts, 0.5);

            // initial pose: whole train straight, aligned with the start of the path
            var front = new Vec2[nu];
            var rear = new Vec2[nu];
            front[0] = pts[0];
            rear[0] = front[0] - h0 * (v.Units[0].Wheelbase * Mm);
            for (int k = 1; k < nu; k++)
            {
                front[k] = rear[k - 1] - h0 * (v.Units[k - 1].HitchOffset * Mm);
                rear[k] = front[k] - h0 * (v.Units[k].Wheelbase * Mm);
            }
            double dist = 0;
            result.States.Add(MakeState(0, front, rear, false, 0));

            const int substeps = 10; // integrate the tractrix at ds/10 for accuracy
            for (int i = 1; i < pts.Count; i++)
            {
                for (int sub = 1; sub <= substeps; sub++)
                {
                    front[0] = pts[i - 1] + (pts[i] - pts[i - 1]) * ((double)sub / substeps);
                    DragTrailers(v, front, rear, 0);
                }
                dist += Vec2.Distance(pts[i - 1], pts[i]);
                result.States.Add(MakeState(dist, front, rear, false, 0));
            }
        }

        /// <summary>Tractrix step for every unit from startUnit on: each axle is dragged towards its leading point.</summary>
        static void DragTrailers(Vehicle v, Vec2[] front, Vec2[] rear, int startUnit)
        {
            for (int k = startUnit; k < front.Length; k++)
            {
                if (k > 0)
                {
                    var prevHeading = (front[k - 1] - rear[k - 1]).Normalized();
                    front[k] = rear[k - 1] - prevHeading * (v.Units[k - 1].HitchOffset * Mm);
                }
                double L = v.Units[k].Wheelbase * Mm;
                var dir = (front[k] - rear[k]).Normalized();
                rear[k] = front[k] - dir * L;
            }
        }

        static void SimulateRearReference(Vehicle v, List<Vec2> pts, List<int> legOf, List<bool> reversing, SweptPathResult result)
        {
            // the rear axle follows the path; rear wheels cannot slip sideways so the unit heading is the path
            // tangent (forwards) or its reverse (backwards). Trailers (forwards only) follow as tractrices.
            int nu = v.Units.Count;
            double L = v.Units[0].Wheelbase * Mm;
            double ds = PolylineUtils.Length(pts) / Math.Max(1, pts.Count - 1);
            int w = Math.Max(1, (int)Math.Round(0.25 / ds));
            var front = new Vec2[nu];
            var rear = new Vec2[nu];
            double dist = 0;

            for (int i = 0; i < pts.Count; i++)
            {
                // central difference, kept inside this leg (the joint point at a cusp is the last point of the earlier leg)
                int leg = legOf[i];
                int lo = i, hi = i;
                while (i - lo < w && lo > 0 && legOf[lo - 1] == leg) lo--;
                // the cusp point is stored with the earlier leg but is also the first point of this one
                if (i - lo < w && lo > 0 && legOf[lo - 1] == leg - 1) lo--;
                while (hi - i < w && hi < pts.Count - 1 && legOf[hi + 1] == leg) hi++;
                int wi = Math.Max(1, Math.Min(i - lo, hi - i));
                int ta = Math.Max(lo, i - wi), tb = Math.Min(hi, i + wi);
                if (ta == tb) { if (tb < pts.Count - 1) tb++; else ta--; }
                var t = (pts[tb] - pts[ta]).Normalized();
                var heading = reversing[i] ? -t : t;

                rear[0] = pts[i];
                front[0] = pts[i] + heading * L;
                if (i == 0)
                {
                    for (int k = 1; k < nu; k++)
                    {
                        front[k] = rear[k - 1] - heading * (v.Units[k - 1].HitchOffset * Mm);
                        rear[k] = front[k] - heading * (v.Units[k].Wheelbase * Mm);
                    }
                }
                else
                {
                    dist += Vec2.Distance(pts[i - 1], pts[i]);
                    DragTrailers(v, front, rear, 1);
                }
                result.States.Add(MakeState(dist, front, rear, reversing[i], leg));
            }
        }

        /// <summary>The whole vehicle standing straight, front axle centre at the origin, facing +X (for previews).</summary>
        public static VehicleState StraightPose(Vehicle v)
        {
            int n = v.Units.Count;
            var front = new Vec2[n];
            var rear = new Vec2[n];
            var h = new Vec2(1, 0);
            front[0] = new Vec2(0, 0);
            rear[0] = front[0] - h * (v.Units[0].Wheelbase * Mm);
            for (int k = 1; k < n; k++)
            {
                front[k] = rear[k - 1] - h * (v.Units[k - 1].HitchOffset * Mm);
                rear[k] = front[k] - h * (v.Units[k].Wheelbase * Mm);
            }
            return MakeState(0, front, rear, false, 0);
        }

        static VehicleState MakeState(double dist, Vec2[] front, Vec2[] rear, bool reversing, int segment)
        {
            int n = front.Length;
            var s = new VehicleState
            {
                Distance = dist, Units = new UnitState[n], ArticulationDeg = new double[n],
                Reversing = reversing, Segment = segment
            };
            for (int k = 0; k < n; k++)
            {
                s.Units[k] = new UnitState { Front = front[k], Rear = rear[k], Heading = (front[k] - rear[k]).Normalized() };
                if (k > 0)
                    s.ArticulationDeg[k] = Vec2.SignedAngle(s.Units[k].Heading, s.Units[k - 1].Heading) * 180 / Math.PI;
            }
            return s;
        }

        static void ComputeSteering(SweptPathResult r)
        {
            // steering angle = angle between the unit heading and the direction the front wheels roll.
            // a symmetric difference over ±0.25 m (inside one leg) gives an unbiased tangent on arcs.
            var states = r.States;
            int last = states.Count - 1;
            double ds = r.PathLength / Math.Max(1, last);
            int w = Math.Max(1, (int)Math.Round(0.25 / Math.Max(1e-6, ds)));
            for (int i = 0; i <= last; i++)
            {
                int seg = states[i].Segment;
                int lo = i, hi = i;
                while (i - lo < w && lo > 0 && states[lo - 1].Segment == seg) lo--;
                while (hi - i < w && hi < last && states[hi + 1].Segment == seg) hi++;
                int wi = Math.Max(1, Math.Min(i - lo, hi - i)); // symmetric; one step at the ends of a leg
                int a = Math.Max(lo, i - wi), b = Math.Min(hi, i + wi);
                if (a == b) { states[i].SteeringDeg = i > 0 ? states[i - 1].SteeringDeg : 0; continue; }
                var travel = (states[b].Units[0].Front - states[a].Units[0].Front).Normalized();
                if (states[i].Reversing) travel = -travel;   // wheels point opposite to the direction of travel
                if (travel.LengthSquared < 0.5) { states[i].SteeringDeg = i > 0 ? states[i - 1].SteeringDeg : 0; continue; }
                states[i].SteeringDeg = Vec2.SignedAngle(states[i].Units[0].Heading, travel) * 180 / Math.PI;
            }
            // the very first pose is defined as straight-ahead in front-axle mode
            if (r.Settings.Direction == DriveDirection.Forward && states.Count > 0) states[0].SteeringDeg = 0;
        }

        // ------------------------------------------------------------------ checks

        static void FindViolations(SweptPathResult r)
        {
            var v = r.Vehicle;
            double lockLimit = v.MaxSteeringAngleDeg + r.Settings.SteeringToleranceDeg;
            Collect(r, ViolationKind.SteeringLock, i => Math.Abs(r.States[i].SteeringDeg), lockLimit, v.MaxSteeringAngleDeg, null);

            // steering rate: full lock-to-lock (2 × max angle) in LockToLockTimeSec. Not checked across a
            // reversing point, where the vehicle stops and the driver can steer while stationary.
            double speed = Math.Max(0.1, r.Settings.SpeedKmh / 3.6);
            double rateLimit = 2 * v.MaxSteeringAngleDeg / Math.Max(0.1, v.LockToLockTimeSec);
            r.SteeringRateLimitDegPerSec = rateLimit;
            double ds = r.PathLength / Math.Max(1, r.States.Count - 1);
            int w = Math.Max(1, (int)Math.Round(0.5 / Math.Max(1e-6, ds)));
            var rates = new double[r.States.Count];
            for (int i = 0; i < r.States.Count; i++)
            {
                int seg = r.States[i].Segment;
                int a = i, b = i;
                while (i - a < w && a > 0 && r.States[a - 1].Segment == seg) a--;
                while (b - i < w && b < r.States.Count - 1 && r.States[b + 1].Segment == seg) b++;
                if (b == a) continue;
                double dDelta = r.States[b].SteeringDeg - r.States[a].SteeringDeg;
                double dt = (r.States[b].Distance - r.States[a].Distance) / speed;
                if (dt > 1e-9) rates[i] = Math.Abs(dDelta / dt);
            }
            r.MaxSteeringRateDegPerSec = rates.Length == 0 ? 0 : rates.Max();
            if (r.Settings.CheckSteeringRate)
                Collect(r, ViolationKind.SteeringRate, i => rates[i], rateLimit * 1.05, rateLimit, null);

            for (int k = 1; k < v.Units.Count; k++)
            {
                int kk = k;
                Collect(r, ViolationKind.Articulation, i => Math.Abs(r.States[i].ArticulationDeg[kk]),
                    v.Units[k].MaxArticulationDeg, v.Units[k].MaxArticulationDeg, v.Units[k].Name);
            }

            // at a reversing point the heading must carry on unchanged (the path has to double back on itself)
            foreach (int i in r.ReversingPoints)
            {
                if (i + 1 >= r.States.Count) continue;
                double jump = Math.Abs(Vec2.SignedAngle(r.States[i].Units[0].Heading, r.States[i + 1].Units[0].Heading)) * 180 / Math.PI;
                if (jump > 5)
                    r.Violations.Add(new Violation
                    {
                        Kind = ViolationKind.ReversingPoint, StartIndex = i, EndIndex = i + 1,
                        StartDistance = r.States[i].Distance, EndDistance = r.States[i].Distance,
                        Location = r.States[i].Units[0].Rear, WorstValue = jump, Limit = 5
                    });
            }
        }

        internal static void Collect(SweptPathResult r, ViolationKind kind, Func<int, double> value, double threshold, double limit, string unit)
        {
            Violation cur = null;
            for (int i = 0; i < r.States.Count; i++)
            {
                double val = value(i);
                if (val > threshold)
                {
                    if (cur == null)
                    {
                        cur = new Violation { Kind = kind, StartIndex = i, StartDistance = r.States[i].Distance, Limit = limit, UnitName = unit };
                        r.Violations.Add(cur);
                    }
                    if (val > cur.WorstValue)
                    {
                        cur.WorstValue = val;
                        cur.Location = r.States[i].Units[0].Front;
                    }
                    cur.EndIndex = i;
                    cur.EndDistance = r.States[i].Distance;
                }
                else cur = null;
            }
        }

        // ------------------------------------------------------------------ geometry

        public static List<Vec2> BodyPolygon(Vehicle v, int unit, UnitState s)
        {
            var u = v.Units[unit];
            var h = s.Heading;
            var n = h.Perp;
            var f = s.Front + h * (u.FrontOverhang * Mm);
            var b = s.Rear - h * (u.RearOverhang * Mm);
            double hw = u.BodyWidth * Mm / 2;
            return new List<Vec2> { f + n * hw, b + n * hw, b - n * hw, f - n * hw }; // anticlockwise
        }

        static List<Vec2> Rect(Vec2 centre, Vec2 dir, double length, double width)
        {
            var n = dir.Perp;
            double hl = length / 2, hw = width / 2;
            return new List<Vec2>
            {
                centre + dir * hl + n * hw, centre - dir * hl + n * hw,
                centre - dir * hl - n * hw, centre + dir * hl - n * hw
            };
        }

        /// <summary>Wheel rectangles for a unit (steered front wheels rotated by the steering angle).</summary>
        public static List<List<Vec2>> WheelPolygons(Vehicle v, int unit, UnitState s, double steeringDeg)
        {
            var u = v.Units[unit];
            var list = new List<List<Vec2>>();
            var h = s.Heading;
            var n = h.Perp;
            double ht = u.TrackWidth * Mm / 2;
            double dia = u.TyreDiameter * Mm;
            if (unit == 0)
            {
                var wheelDir = h.Rotate(steeringDeg * Math.PI / 180);
                list.Add(Rect(s.Front + n * ht, wheelDir, dia, u.FrontTyreWidth * Mm));
                list.Add(Rect(s.Front - n * ht, wheelDir, dia, u.FrontTyreWidth * Mm));
            }
            list.Add(Rect(s.Rear + n * ht, h, dia, u.RearTyreWidth * Mm));
            list.Add(Rect(s.Rear - n * ht, h, dia, u.RearTyreWidth * Mm));
            return list;
        }

        static void BuildEnvelope(SweptPathResult r)
        {
            const double scale = 1000.0; // integer mm for Clipper
            var v = r.Vehicle;
            double ds = r.PathLength / Math.Max(1, r.States.Count - 1);
            int stride = Math.Max(1, (int)Math.Round(0.2 / Math.Max(1e-6, ds)));
            var subject = new Paths64();

            void AddHull(IEnumerable<Vec2> points)
            {
                var hull = PolylineUtils.ConvexHull(points);
                if (hull.Count < 3) return;
                var p = new Path64(hull.Count);
                foreach (var q in hull) p.Add(new Point64((long)Math.Round(q.X * scale), (long)Math.Round(q.Y * scale)));
                subject.Add(p);
            }

            // sample indices: regular stride plus every reversing point
            var idx = new SortedSet<int>();
            for (int i = 0; i < r.States.Count; i += stride) idx.Add(i);
            idx.Add(r.States.Count - 1);
            foreach (int i in r.ReversingPoints) idx.Add(i);

            for (int k = 0; k < v.Units.Count; k++)
            {
                List<Vec2> prevBody = null;
                List<List<Vec2>> prevWheels = null;
                foreach (int i in idx)
                {
                    var s = r.States[i];
                    var body = BodyPolygon(v, k, s.Units[k]);
                    // hull of consecutive poses fills the gap between samples (exact for pure translation)
                    AddHull(prevBody == null ? body : body.Concat(prevBody));
                    prevBody = body;

                    if (r.Settings.IncludeWheelsInEnvelope)
                    {
                        var wheels = WheelPolygons(v, k, s.Units[k], s.SteeringDeg);
                        for (int w = 0; w < wheels.Count; w++)
                            AddHull(prevWheels == null ? wheels[w] : wheels[w].Concat(prevWheels[w]));
                        prevWheels = wheels;
                    }
                }
            }

            var union = Clipper.Union(subject, FillRule.NonZero);
            union = Clipper.SimplifyPaths(union, 2.0); // 2 mm
            foreach (var path in union)
            {
                if (path.Count < 3) continue;
                var ring = path.Select(p => new Vec2(p.X / scale, p.Y / scale)).ToList();
                if (Math.Abs(PolylineUtils.SignedArea(ring)) < 0.01) continue; // drop slivers < 0.01 m²
                r.Envelope.Add(ring);
            }
            // outer rings first
            r.Envelope.Sort((a, b) => Math.Abs(PolylineUtils.SignedArea(b)).CompareTo(Math.Abs(PolylineUtils.SignedArea(a))));
        }

        static void BuildWheelTracks(SweptPathResult r)
        {
            var v = r.Vehicle;
            for (int k = 0; k < v.Units.Count; k++)
            {
                var u = v.Units[k];
                double ht = u.TrackWidth * Mm / 2;
                var axles = new List<(string name, bool front, double tyre)>();
                if (k == 0) axles.Add(("Front", true, u.FrontTyreWidth * Mm));
                axles.Add(("Rear", false, u.RearTyreWidth * Mm));
                foreach (var (name, isFront, tyre) in axles)
                {
                    var left = new List<Vec2>();
                    var right = new List<Vec2>();
                    foreach (var s in r.States)
                    {
                        var us = s.Units[k];
                        var c = isFront ? us.Front : us.Rear;
                        var n = us.Heading.Perp;
                        left.Add(c + n * (ht + tyre / 2));
                        right.Add(c - n * (ht + tyre / 2));
                    }
                    r.WheelTracks.Add(new Polyline2(left, false, $"{u.Name} {name} L"));
                    r.WheelTracks.Add(new Polyline2(right, false, $"{u.Name} {name} R"));
                }
            }
        }

        /// <summary>
        /// Default outline spacing: 1.5 x the vehicle's overall length, at least 10 m, rounded up to 0.5 m
        /// (car 10 m, 12 m bus 18 m, 15.6 m aerial appliance 23.5 m), so outlines don't crowd each other.
        /// </summary>
        public static double AutoOutlineInterval(Vehicle v)
        {
            double len = v.OverallLengthMm * Mm;
            return Math.Ceiling(Math.Max(10.0, 1.5 * len) * 2) / 2;
        }

        static void BuildOutlines(SweptPathResult r)
        {
            double ds = r.PathLength / Math.Max(1, r.States.Count - 1);
            var indices = new SortedSet<int> { 0, r.States.Count - 1 };
            foreach (int i in r.ReversingPoints) indices.Add(i);
            double interval = r.Settings.OutlineIntervalM;
            if (interval > 0)
                for (double d = interval; d < r.PathLength - interval * 0.25; d += interval)
                    indices.Add(Math.Min(r.States.Count - 1, (int)Math.Round(d / Math.Max(1e-6, ds))));

            foreach (int i in indices) r.Outlines.Add(OutlineAt(r.Vehicle, r.States[i]));
        }

        public static List<Polyline2> OutlineAt(Vehicle v, VehicleState s)
        {
            var list = new List<Polyline2>();
            for (int k = 0; k < v.Units.Count; k++)
            {
                var us = s.Units[k];
                var u = v.Units[k];
                list.Add(new Polyline2(BodyPolygon(v, k, us), true, "Body"));
                foreach (var w in WheelPolygons(v, k, us, s.SteeringDeg)) list.Add(new Polyline2(w, true, "Wheel"));
                var n = us.Heading.Perp;
                double ht = u.TrackWidth * Mm / 2;
                if (k == 0) list.Add(new Polyline2(new[] { us.Front + n * ht, us.Front - n * ht }, false, "Axle"));
                list.Add(new Polyline2(new[] { us.Rear + n * ht, us.Rear - n * ht }, false, "Axle"));
                // spine from reference point to rear axle (shows articulation)
                list.Add(new Polyline2(new[] { us.Front, us.Rear }, false, "Axle"));
                if (k == 0)
                {
                    // direction arrow on the bonnet
                    var tip = us.Front + us.Heading * (u.FrontOverhang * Mm * 0.8);
                    double a = Math.Min(0.6, u.BodyWidth * Mm * 0.25);
                    list.Add(new Polyline2(new[] { tip - us.Heading * a + n * a, tip, tip - us.Heading * a - n * a }, false, "Arrow"));
                }
            }
            return list;
        }
    }
}
