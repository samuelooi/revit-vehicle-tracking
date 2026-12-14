using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using VehicleTracking.Core;

// Headless checks of the swept-path engine + SVG previews (no Revit needed).
static class Program
{
    static int failures;

    static void Check(bool ok, string msg)
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + msg);
        if (!ok) failures++;
    }

    static bool TryRun(Action a) { try { a(); return true; } catch { return false; } }

    static List<Vec2> Turn(double approach, double radius, double angleDeg, double exit, bool left = true)
    {
        var pts = new List<Vec2>();
        for (double x = 0; x <= approach; x += 0.05) pts.Add(new Vec2(x, 0));
        double sign = left ? 1 : -1;
        var c = new Vec2(approach, sign * radius);
        double a = angleDeg * Math.PI / 180;
        int n = (int)Math.Ceiling(radius * a / 0.05);
        for (int i = 1; i <= n; i++)
        {
            double t = a * i / n;
            pts.Add(c + new Vec2(Math.Sin(t), -sign * Math.Cos(t)) * radius);
        }
        var end = pts[pts.Count - 1];
        var dir = new Vec2(Math.Cos(a), sign * Math.Sin(a));
        for (double d = 0.05; d <= exit; d += 0.05) pts.Add(end + dir * d);
        return pts;
    }

    static int Main(string[] args)
    {
        string outDir = args.Length > 0 ? args[0] : "out";
        Directory.CreateDirectory(outDir);
        var lib = VehicleLibrary.CreateDefault();
        string libPath = Path.Combine(outDir, "Vehicles.xml");
        lib.Save(libPath);
        lib = VehicleLibrary.Load(libPath);
        Check(lib.Vehicles.Count == 41, $"built-in library has 41 vehicles ({lib.Vehicles.Count})");
        Check(lib.Vehicles.Count(v => v.Library == "Singapore (SG)") == 12 && lib.Vehicles.Count(v => v.Library == "AASHTO 2001 (US)") == 20, "12 Singapore + 20 AASHTO vehicles");
        Check(lib.LibraryNames().First() == "Singapore (SG)", "Singapore listed first");

        var car = lib.Vehicles.First(v => v.Name == "AASHTO 2001 P");
        var su = lib.Vehicles.First(v => v.Name == "AASHTO 2001 SU");
        var wb = lib.Vehicles.First(v => v.Name == "AASHTO 2001 WB-62");

        Console.WriteLine("Straight drive");
        {
            var path = new List<Vec2> { new Vec2(0, 0), new Vec2(30, 0) };
            var r = Simulator.Run(car, path, new SimulationSettings());
            Check(r.MaxSteeringDeg < 0.01, $"no steering on a straight ({r.MaxSteeringDeg:0.000}°)");
            Check(r.Violations.Count == 0, "no violations");
            double expected = (30 + car.OverallLengthMm / 1000 - car.Units[0].FrontOverhang / 1000 * 0 ) ; // rough
            double width = r.Envelope[0].Max(p => p.Y) - r.Envelope[0].Min(p => p.Y);
            Check(Math.Abs(width - 2.13) < 0.01, $"envelope width equals body width ({width:0.000} m)");
            Check(r.Envelope.Count == 1, "single envelope ring");
        }

        Console.WriteLine("Steady-state circle matches the analytical bicycle model");
        {
            // long arc so the rear axle settles onto its steady-state radius sqrt(R² - L²)
            double R = 12, L = su.Units[0].Wheelbase / 1000;
            var path = Turn(15, R, 300, 0);
            var r = Simulator.Run(su, path, new SimulationSettings { CheckSteeringRate = false });
            var s = r.States[r.States.Count - 1];
            var c = new Vec2(15, R);
            double rearR = Vec2.Distance(s.Units[0].Rear, c);
            double expectedRear = Math.Sqrt(R * R - L * L);
            Check(Math.Abs(rearR - expectedRear) < 0.05, $"rear axle radius {rearR:0.000} m vs analytic {expectedRear:0.000} m");
            double expectedSteer = Math.Asin(L / R) * 180 / Math.PI;
            Check(Math.Abs(Math.Abs(s.SteeringDeg) - expectedSteer) < 0.3, $"steering {s.SteeringDeg:0.00}° vs analytic {expectedSteer:0.00}°");
            Check(r.Violations.Count == 0, "no lock violation at R=12 m (min radius " + su.MinCentrelineRadiusM.ToString("0.00") + " m)");
            Svg(r, Path.Combine(outDir, "su9_circle.svg"));
        }

        Console.WriteLine("Too-tight turn is flagged");
        {
            var path = Turn(15, 6, 90, 15, left: false);
            var r = Simulator.Run(su, path, new SimulationSettings());
            Check(r.Violations.Any(x => x.Kind == ViolationKind.SteeringLock), "steering-lock violation reported");
            foreach (var v in r.Violations) Console.WriteLine("        " + v);
            Svg(r, Path.Combine(outDir, "su9_tight.svg"));
        }

        Console.WriteLine("Articulated 90° right turn");
        {
            var path = Turn(30, 15, 90, 35, left: false);
            var r = Simulator.Run(wb, path, new SimulationSettings { OutlineIntervalM = 6, SpeedKmh = 5 });
            Check(r.MaxArticulationDeg > 20 && r.MaxArticulationDeg < 70, $"articulation {r.MaxArticulationDeg:0.0}°");
            // off-tracking: inner rear trailer tyre track should cut well inside the front-axle path
            var trailerInner = r.WheelTracks.First(t => t.Tag == "Semitrailer Rear R").Points;
            var c = new Vec2(30, -15);
            double minR = trailerInner.Min(p => Vec2.Distance(p, c));
            Check(minR < 15 - 3, $"trailer off-tracks inside the turn (min radius {minR:0.00} m)");
            Check(r.Envelope.Count >= 1 && r.EnvelopeArea > 0, $"envelope area {r.EnvelopeArea:0.0} m²");
            foreach (var v in r.Violations) Console.WriteLine("        " + v);
            Svg(r, Path.Combine(outDir, "wb19_right_turn.svg"));
        }

        Console.WriteLine("Reverse into a bay");
        {
            var path = Turn(8, 7, 90, 6, left: true);
            var r = Simulator.Run(car, path, new SimulationSettings { Direction = DriveDirection.Reverse, OutlineIntervalM = 3 });
            var s = r.States[r.States.Count - 1];
            Check(Vec2.Dot(s.Units[0].Heading, new Vec2(0, -1)) > 0.99, "car ends facing away from travel (nose out)");
            Check(r.MaxSteeringDeg > 20, $"steering used {r.MaxSteeringDeg:0.0}°");
            Svg(r, Path.Combine(outDir, "car_reverse.svg"));
        }

        Console.WriteLine("3D swept volume");
        {
            var path = Turn(30, 15, 90, 35, left: false);
            var r = Simulator.Run(wb, path, new SimulationSettings());
            double area = r.EnvelopeArea;
            var flat = EnvelopeMesher.Build(r.Envelope, 4, 0.5, (x, y) => 0);
            Check(flat.IsWatertight(), $"flat volume is closed ({flat.Triangles.Count} triangles)");
            Check(Math.Abs(flat.Volume() - area * 4) < area * 4 * 0.002, $"flat volume {flat.Volume():0.0} m³ = area × 4 ({area * 4:0.0})");
            // ramp: flat to x=35, then rising 1:10 in -y direction past y=-10; floor only under part of the path
            Func<double, double, double> ramp = (x, y) => y > 40 ? double.NaN : (y < -10 ? (-10 - y) * 0.1 : 0);
            var m = EnvelopeMesher.Build(r.Envelope, 4, 0.5, ramp);
            Check(m.IsWatertight(), $"ramp volume is closed ({m.Triangles.Count} triangles)");
            Check(Math.Abs(m.Volume() - area * 4) < area * 4 * 0.002, $"ramp volume {m.Volume():0.0} m³ (vertical extrusion keeps area × height)");
            Check(m.MaxZ > 5.5, $"top follows the ramp up to {m.MaxZ:0.00} m");
            WriteObj(m, Path.Combine(outDir, "ramp_volume.obj"));
        }

        Console.WriteLine("Forward then reverse into a bay (mixed manoeuvre)");
        {
            // rear-axle path: east 12 m, then back west and curve south into a bay
            var path = new List<Vec2>();
            for (int i = 0; i <= 240; i++) path.Add(new Vec2(i * 0.05, 0));
            var back = Turn(0, 6.5, 90, 5, left: true).Select(p => new Vec2(12 - p.X, -p.Y)).ToList(); // mirrored: heads west, curves south
            path.AddRange(back.Skip(1));
            var r = Simulator.Run(car, path, new SimulationSettings { Direction = DriveDirection.Mixed, OutlineIntervalM = 3 });
            Check(r.ReversingPoints.Count == 1, $"one reversing point found ({r.ReversingPoints.Count})");
            Check(!r.Violations.Any(v => v.Kind == ViolationKind.ReversingPoint), "heading is continuous through the reversing point");
            var end = r.States[r.States.Count - 1];
            Check(end.Reversing && Vec2.Dot(end.Units[0].Heading, new Vec2(0, 1)) > 0.98, "car ends reversed into the bay, nose facing out (north)");
            Check(r.States[10].Reversing == false, "starts driving forwards");
            foreach (var v in r.Violations) Console.WriteLine("        " + v);
            Svg(r, Path.Combine(outDir, "car_mixed.svg"));
        }

        Console.WriteLine("Ramp check");
        {
            var path = new List<Vec2> { new Vec2(-10, 0), new Vec2(40, 0) };
            Func<double, double, double> Ramp(double grade) => (x, y) => x < 10 ? 0 : x < 20 ? (x - 10) * grade : 10 * grade;
            var steep = Simulator.Run(car, path, new SimulationSettings());
            var rep = RampCheck.Run(steep, Ramp(0.25));
            Check(Math.Abs(rep.MaxGradePercent - 25) < 0.5, $"max gradient {rep.MaxGradePercent:0.0}% on a 1:4 ramp");
            Check(rep.GroundContacts > 0, "car grounds at the 25% grade breaks");
            foreach (var v in steep.Violations) Console.WriteLine("        " + v);
            var gentle = Simulator.Run(car, path, new SimulationSettings());
            var rep2 = RampCheck.Run(gentle, Ramp(0.10));
            Check(rep2.GroundContacts == 0, $"no grounding on a 1:10 ramp (max {rep2.MaxGradePercent:0.0}%)");
        }

        Console.WriteLine("Turning circle");
        {
            var tc = TurningCircle.Compute(car);
            double L = 3.35, Rc = car.MinCentrelineRadiusM, Rr = Math.Sqrt(Rc * Rc - L * L);
            double inner = Rr - 1.83 / 2 - 0.1;
            double outer = Math.Sqrt(Math.Pow(L + 0.91, 2) + Math.Pow(Rr + 2.13 / 2, 2));
            Check(Math.Abs(tc.InnerRearTyreRadius - inner) < 0.02, $"inner rear tyre radius {tc.InnerRearTyreRadius:0.000} vs {inner:0.000} m");
            Check(Math.Abs(tc.OuterBodyRadius - outer) < 0.02, $"wall-to-wall radius {tc.OuterBodyRadius:0.000} vs {outer:0.000} m");
            var tw = TurningCircle.Compute(wb);
            Check(tw.InnerBodyRadius < tw.CentrelineRadius && tw.OuterBodyRadius > tw.CentrelineRadius,
                $"WB-19: inner {tw.InnerBodyRadius:0.00} m, outer {tw.OuterBodyRadius:0.00} m, kerb-to-kerb {tw.OuterFrontTyreRadius:0.00} m");
        }

        Console.WriteLine("Turn path helper and clearance buffer");
        {
            var f = FilletPath.Compute(new Vec2(0, 0), new Vec2(10, 0), new Vec2(10, 0), new Vec2(10, 10), 5);
            Check(Vec2.Distance(f.TangentIn, new Vec2(5, 0)) < 1e-9 && Vec2.Distance(f.TangentOut, new Vec2(10, 5)) < 1e-9 &&
                  Vec2.Distance(f.Centre, new Vec2(5, 5)) < 1e-9, "fillet tangent points and centre");
            var r = Simulator.Run(car, new List<Vec2> { new Vec2(0, 0), new Vec2(20, 0) }, new SimulationSettings());
            var grown = r.OffsetEnvelope(0.3);
            double a0 = r.EnvelopeArea, a1 = grown.Sum(x => PolylineUtils.SignedArea(x));
            double expected = a0 + 0.3 * PolylineUtils.Length(r.Envelope[0].Concat(new[] { r.Envelope[0][0] }).ToList()) + Math.PI * 0.09;
            Check(Math.Abs(a1 - expected) < 0.15, $"300 mm buffer area {a1:0.00} m² vs {expected:0.00} m²");
        }

        Console.WriteLine("Library store (Library window logic)");
        {
            string dir = Path.Combine(Path.GetTempPath(), "vt-store-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string user = Path.Combine(dir, "Vehicles.xml"), office = Path.Combine(dir, "Office.xml");
            var st = new LibraryStore(user, null);
            int builtIns = st.Entries.Count;
            Check(builtIns == 41 && st.Entries.All(e => e.Source == VehicleSource.BuiltIn && !e.Editable), $"fresh library: {builtIns} built-ins, all read-only");

            var sgRcv = st.Entries.First(e => e.Vehicle.Name == "SG Refuse collection vehicle");
            var dup = st.Duplicate(sgRcv);
            Check(dup.Editable && dup.Vehicle.Name == "SG Refuse collection vehicle (copy)" && dup.Vehicle.Library == "Custom", "duplicate: editable copy in Custom");
            var dup2 = st.Duplicate(sgRcv);
            Check(dup2.Vehicle.Name == "SG Refuse collection vehicle (3)", $"second duplicate gets a unique name ({dup2.Vehicle.Name})");
            dup.Vehicle.Units[0].Wheelbase += 10;
            Check(sgRcv.Vehicle.Units[0].Wheelbase != dup.Vehicle.Units[0].Wheelbase, "duplicate is a deep copy");

            dup2.Vehicle.Name = dup.Vehicle.Name;
            Check(st.Problems(dup2).Any(p => p.Contains("already called")), "duplicate names are reported");
            Check(!TryRun(st.Save), "save refuses while a vehicle has problems");
            st.Delete(dup2);

            var art = st.AddNew(true);
            Check(st.Problems(art).Count == 0 && art.Vehicle.IsArticulated, "new articulated template is valid");
            var tcArt = TurningCircle.Compute(art.Vehicle);
            Check(tcArt.OuterBodyRadius > 8 && tcArt.OuterBodyRadius < 16, $"articulated template turns ({tcArt.OuterBodyRadius:0.0} m wall to wall)");
            st.Save();

            var st2 = new LibraryStore(user, null);
            Check(st2.Entries.Count == builtIns + 2 && st2.Entries.Count(e => e.Editable) == 2, "saved and reloaded: 41 built-ins + 2 own vehicles");
            Check(st2.Entries.First(e => e.Vehicle.Name == "SG Refuse collection vehicle").Source == VehicleSource.BuiltIn, "built-in stays built-in after save");

            // a built-in edited by hand in the XML (older versions) is treated as the user's own, and can be reverted
            var ulib = VehicleLibrary.Load(user);
            ulib.Vehicles.First(v => v.Name == "SG Car (LTA 4.8 m lot)").MaxSteeringAngleDeg = 30;
            ulib.Save(user);
            var st3 = new LibraryStore(user, null);
            var car3 = st3.Entries.First(e => e.Vehicle.Name == "SG Car (LTA 4.8 m lot)");
            Check(car3.Editable && st3.CanRevert(car3), "hand-edited built-in becomes editable and revertable");
            st3.Revert(car3);
            Check(car3.Source == VehicleSource.BuiltIn && car3.Vehicle.MaxSteeringAngleDeg != 30, "revert restores the shipped vehicle");

            // office library: read-only, wins on name clash, never copied into the user's file
            var off = LibraryStore.Clone(art.Vehicle); off.Name = "Office fire engine"; off.Library = "";
            LibraryStore.Export(new[] { off }, office);
            var st4 = new LibraryStore(user, office);
            var o = st4.Entries.First(e => e.Vehicle.Name == "Office fire engine");
            Check(o.Source == VehicleSource.Office && !o.Editable && o.Vehicle.Library == "Office", "office vehicle is read-only under 'Office'");
            st4.Save();
            Check(!VehicleLibrary.Load(user).Vehicles.Any(v => v.Name == "Office fire engine"), "office vehicles are not written to the user's file");

            // import
            var imported = new LibraryStore(user, null).Import(office);
            Check(imported.Count == 1 && imported[0].Editable, "import adds vehicles as own vehicles");

            // calibrate the steering lock to a target radius (NEA refuse vehicle: 9 m wall to wall)
            double lockDeg = LibraryStore.SteeringForOuterRadius(sgRcv.Vehicle, 9.0);
            var cal = LibraryStore.Clone(sgRcv.Vehicle); cal.MaxSteeringAngleDeg = lockDeg;
            double rr = TurningCircle.Compute(cal).OuterBodyRadius;
            Check(Math.Abs(rr - 9.0) < 0.05, $"steering for 9.0 m outer radius: {lockDeg:0.0}° gives {rr:0.00} m");
            Check(double.IsNaN(LibraryStore.SteeringForOuterRadius(sgRcv.Vehicle, 2.0)), "impossible radius returns NaN");
            Directory.Delete(dir, true);
        }

        Console.WriteLine("SCDF fire appliances vs Fire Code 2023 Diagram 4.2.2e U-turn radii");
        {
            var lib2 = VehicleLibrary.CreateDefault();
            foreach (var (name, r1, r2, r3) in new[] { ("SG SCDF Pump Ladder", 4.0, 8.0, 8.5), ("SG SCDF CPL 34", 6.5, 10.5, 12.0), ("SG SCDF HLA 90", 7.5, 12.0, 14.8) })
            {
                var v = lib2.Vehicles.First(x => x.Name.StartsWith(name));
                var tc = TurningCircle.Compute(v);
                Check(tc.OuterFrontTyreRadius <= r2 + 0.01 && tc.InnerRearTyreRadius >= r1 - 0.01 && tc.OuterBodyRadius <= r3 + 0.01,
                    $"{v.Name}: tyres {tc.InnerRearTyreRadius:0.00}-{tc.OuterFrontTyreRadius:0.00} m within R1 {r1}-R2 {r2}, body {tc.OuterBodyRadius:0.00} m within R3 {r3}");
            }
        }

        Console.WriteLine("Outline spacing");
        {
            var lib3 = VehicleLibrary.CreateDefault();
            double Auto(string n) => Simulator.AutoOutlineInterval(lib3.Vehicles.First(x => x.Name.StartsWith(n)));
            Check(Auto("SG Car") == 10 && Auto("SG 12 m single-deck") == 18 && Auto("SG SCDF HLA 90") == 23.5,
                $"auto spacing: car {Auto("SG Car")} m, 12 m bus {Auto("SG 12 m single-deck")} m, HLA 90 {Auto("SG SCDF HLA 90")} m");
            var sgCar = lib3.Vehicles.First(x => x.Name.StartsWith("SG Car"));
            var straight = Enumerable.Range(0, 121).Select(i => new Vec2(i * 0.5, 0)).ToList();
            int n5 = Simulator.Run(sgCar, straight, new SimulationSettings { OutlineIntervalM = 5 }).Outlines.Count;
            int nAuto = Simulator.Run(sgCar, straight, new SimulationSettings { OutlineIntervalM = Simulator.AutoOutlineInterval(sgCar) }).Outlines.Count;
            Check(nAuto < n5 && nAuto == 7, $"60 m car path: {n5} outlines at the old 5 m, {nAuto} with auto spacing");
        }

        Console.WriteLine(failures == 0 ? "ALL PASSED" : $"{failures} FAILURE(S)");
        return failures == 0 ? 0 : 1;
    }

    static void WriteObj(TriangleMesh m, string file)
    {
        var sb = new StringBuilder();
        foreach (var v in m.Vertices) sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "v {0} {1} {2}", v.X, v.Y, v.Z));
        foreach (var t in m.Triangles) sb.AppendLine($"f {t[0] + 1} {t[1] + 1} {t[2] + 1}");
        File.WriteAllText(file, sb.ToString());
    }

    static void Svg(SweptPathResult r, string file)
    {
        var all = r.Envelope.SelectMany(x => x).Concat(r.Path).ToList();
        double minX = all.Min(p => p.X) - 2, maxX = all.Max(p => p.X) + 2;
        double minY = all.Min(p => p.Y) - 2, maxY = all.Max(p => p.Y) + 2;
        double s = 900 / Math.Max(maxX - minX, maxY - minY);
        string P(Vec2 p) => string.Format(CultureInfo.InvariantCulture, "{0:0.0},{1:0.0}", (p.X - minX) * s, (maxY - p.Y) * s);
        string Poly(IEnumerable<Vec2> pts, bool closed, string style) =>
            $"<{(closed ? "polygon" : "polyline")} points=\"{string.Join(" ", pts.Select(P))}\" style=\"{style}\"/>";

        var sb = new StringBuilder();
        sb.AppendLine($"<svg xmlns='http://www.w3.org/2000/svg' width='{(maxX - minX) * s:0}' height='{(maxY - minY) * s:0}'><rect width='100%' height='100%' fill='white'/>");
        foreach (var ring in r.Envelope)
            sb.AppendLine(Poly(PolylineUtils.Simplify(ring, 0.005, true), true, "fill:#f4a26133;stroke:#e76f51;stroke-width:2"));
        foreach (var t in r.WheelTracks)
            sb.AppendLine(Poly(PolylineUtils.Simplify(t.Points, 0.005), false, "fill:none;stroke:#2a9d8f;stroke-width:1.2"));
        foreach (var o in r.Outlines)
            foreach (var pl in o)
                sb.AppendLine(Poly(pl.Points, pl.Closed, "fill:none;stroke:#264653;stroke-width:0.8"));
        sb.AppendLine(Poly(PolylineUtils.Simplify(r.Path, 0.005), false, "fill:none;stroke:#888;stroke-dasharray:6 4;stroke-width:1"));
        foreach (var v in r.Violations)
            sb.AppendLine(Poly(r.Path.Skip(v.StartIndex).Take(v.EndIndex - v.StartIndex + 1), false, "fill:none;stroke:red;stroke-width:4"));
        sb.AppendLine("</svg>");
        File.WriteAllText(file, sb.ToString());
    }
}
