using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Serialization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;
using VehicleTracking.Core;

namespace VehicleTracking.Revit
{
    /// <summary>Everything needed to re-run a swept path; stored on its group and 3D volume.</summary>
    public class RunRecord
    {
        public SweptPathOptions Options;
        public Vehicle Vehicle;
        public List<long> PathIds = new List<long>();
        public double StartX, StartY, StartZ;
        public List<long> FloorIds = new List<long>();
        public long ViewId;

        static readonly Guid SchemaGuid = new Guid("8f0c6a51-2b7e-4f6e-9d55-3c1a7b9e2d41");
        const string Field = "Xml";

        static Schema GetSchema()
        {
            var s = Schema.Lookup(SchemaGuid);
            if (s != null) return s;
            var b = new SchemaBuilder(SchemaGuid);
            b.SetSchemaName("VehicleTrackingRun");
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.SetVendorId("VTRK");
            b.AddSimpleField(Field, typeof(string));
            return b.Finish();
        }

        public void SaveTo(Element e)
        {
            var ser = new XmlSerializer(typeof(RunRecord));
            using (var w = new StringWriter())
            {
                ser.Serialize(w, this);
                var entity = new Entity(GetSchema());
                entity.Set(Field, w.ToString());
                e.SetEntity(entity);
            }
        }

        public static RunRecord LoadFrom(Element e)
        {
            var schema = Schema.Lookup(SchemaGuid);
            if (schema == null || e == null) return null;
            var entity = e.GetEntity(schema);
            if (entity == null || !entity.IsValid()) return null;
            string xml = entity.Get<string>(Field);
            if (string.IsNullOrEmpty(xml)) return null;
            try { using (var r = new StringReader(xml)) return (RunRecord)new XmlSerializer(typeof(RunRecord)).Deserialize(r); }
            catch { return null; }
        }
    }

    /// <summary>Runs a swept path end to end: simulate, check, draw, build the 3D volume, store the record, report.</summary>
    public static class Runner
    {
        public const string Title = "Vehicle Tracking";

        public static Result Execute(UIDocument uidoc, View view, Vehicle vehicle, SweptPathOptions options,
            PickedPath path, FloorSurface surface, ICollection<ElementId> toDelete, List<string> notes)
        {
            var doc = uidoc.Document;
            SweptPathResult result;
            RampCheck.Report ramp = null;
            try
            {
                var settings = new SimulationSettings
                {
                    SpeedKmh = options.SpeedKmh,
                    OutlineIntervalM = options.OutlineSpacingAuto ? Simulator.AutoOutlineInterval(vehicle) : options.OutlineIntervalM,
                    Direction = options.Direction,
                    StartReversing = options.StartReversing,
                    CheckSteeringRate = options.CheckSteeringRate,
                    IncludeWheelsInEnvelope = options.IncludeWheelsInEnvelope,
                };
                result = Simulator.Run(vehicle, PathPicker.ToMetres(path.Points), settings);
                if (surface != null) ramp = RampCheck.Run(result, surface.ElevationAt);
            }
            catch (Exception ex)
            {
                TaskDialog.Show(Title, "The swept path could not be calculated:\n" + ex.Message);
                return Result.Failed;
            }

            var clearanceRings = options.ClearanceMm > 0 ? result.OffsetEnvelope(options.ClearanceMm / 1000.0) : result.Envelope;
            double height = options.VolumeHeightM;
            if (options.UseVehicleHeight)
            {
                if (vehicle.MaxBodyHeightMm > 0) height = (vehicle.MaxBodyHeightMm + options.ClearanceMm) / 1000.0;
                else notes.Add("The vehicle has no height in the library, so the fixed volume height was used.");
            }

            var record = new RunRecord
            {
                Options = options, Vehicle = vehicle, ViewId = Ids.Value(view.Id),
                PathIds = path.CurveIds.Select(Ids.Value).ToList(),
                StartX = path.Start.X, StartY = path.Start.Y, StartZ = path.Start.Z,
                FloorIds = surface?.FloorIds.Select(Ids.Value).ToList() ?? new List<long>(),
            };

            bool asModel = options.OutputAsModel && view is ViewPlan;
            var drawer = new SweptPathDrawer(doc, view, path.Elevation, asModel,
                asModel && surface != null ? (Func<double, double, double>)surface.ElevationAt : null);
            Element group;
            ElementId volumeId = null;
            string volumeText = null;
            using (var t = new Transaction(doc, "Vehicle Tracking - Swept Path"))
            {
                t.Start();
                var opts = t.GetFailureHandlingOptions();
                opts.SetFailuresPreprocessor(new WarningSwallower());
                t.SetFailureHandlingOptions(opts);

                if (toDelete != null && toDelete.Count > 0)
                {
                    var typeIds = toDelete.Select(doc.GetElement).OfType<Group>().Select(g => g.GroupType.Id).ToList();
                    doc.Delete(toDelete.Where(id => doc.GetElement(id) != null).ToList());
                    foreach (var id in typeIds)
                        if (doc.GetElement(id) is GroupType gt && gt.Groups.Size == 0) doc.Delete(id);
                }

                string link = SweptPathDrawer.UniqueLinkName(doc, $"{App.GroupPrefix} - {vehicle.Name}");
                group = drawer.Draw(result, options, clearanceRings, link);
                if (group != null) record.SaveTo(group);

                if (options.CreateVolume && view is ViewPlan)
                {
                    try
                    {
                        string status = result.Violations.Count == 0 ? "PASS" : $"{result.Violations.Count} issue(s)";
                        string comment = $"{link} | {vehicle.Name} | {status} | height {height:0.0#} m" +
                                         (options.ClearanceMm > 0 ? $" | clearance {options.ClearanceMm:0} mm" : "");
                        var vol = SweptVolumeBuilder.Create(doc, result, clearanceRings, height, path.Elevation, surface, link, comment);
                        volumeId = vol.Id;
                        volumeText = vol.Description;
                        notes.AddRange(vol.Warnings);
                        record.SaveTo(doc.GetElement(volumeId));
                    }
                    catch (Exception ex)
                    {
                        notes.Add("The 3D swept volume could not be created: " + ex.Message);
                    }
                }
                t.Commit();
            }
            var sel = new List<ElementId>();
            if (group != null) sel.Add(group.Id);
            if (volumeId != null) sel.Add(volumeId);
            uidoc.Selection.SetElementIds(sel);

            ShowReport(result, ramp, options, volumeText, notes.Concat(drawer.Warnings).ToList());
            return Result.Succeeded;
        }

        static void ShowReport(SweptPathResult r, RampCheck.Report ramp, SweptPathOptions o, string volumeText, List<string> warnings)
        {
            var v = r.Vehicle;
            var sb = new StringBuilder();
            sb.AppendLine($"Vehicle: {v.Name}");
            string mode = o.Direction == DriveDirection.Forward ? "forward" : o.Direction == DriveDirection.Reverse ? "reverse"
                : $"forward/reverse, {r.ReversingPoints.Count} reversing point(s)";
            sb.AppendLine($"Manoeuvre: {mode}, speed {r.Settings.SpeedKmh:0} km/h");
            sb.AppendLine($"Path length: {r.PathLength:0.00} m");
            sb.AppendLine($"Max steering angle used: {r.MaxSteeringDeg:0.0}° (limit {v.MaxSteeringAngleDeg:0.0}°)");
            sb.AppendLine($"Max steering rate: {r.MaxSteeringRateDegPerSec:0.0}°/s (limit {r.SteeringRateLimitDegPerSec:0.0}°/s)");
            if (v.IsArticulated) sb.AppendLine($"Max articulation: {r.MaxArticulationDeg:0.0}°");
            sb.AppendLine($"Swept area: {r.EnvelopeArea:0.0} m²" + (o.ClearanceMm > 0 ? $" (+ {o.ClearanceMm:0} mm clearance drawn)" : ""));
            if (ramp != null && ramp.Checked)
            {
                string ratio = ramp.MaxGradePercent > 0.01 ? $" (1:{100 / ramp.MaxGradePercent:0.0})" : "";
                sb.AppendLine($"Max gradient along the path: {ramp.MaxGradePercent:0.0}%{ratio} at {ramp.MaxGradeDistance:0.0} m");
                sb.AppendLine(ramp.SkippedReason != null
                    ? $"Underside clearance not checked: {ramp.SkippedReason}."
                    : ramp.GroundContacts == 0 ? "Underside clearance: OK, no grounding at grade changes." : $"Underside clearance: {ramp.GroundContacts} grounding point(s).");
            }
            if (volumeText != null) sb.AppendLine(volumeText);

            var td = new TaskDialog(Title);
            if (r.Violations.Count == 0)
            {
                td.MainInstruction = "Swept path completed - no issues found";
                td.MainIcon = TaskDialogIcon.TaskDialogIconInformation;
            }
            else
            {
                td.MainInstruction = $"Swept path completed with {r.Violations.Count} issue(s)";
                td.MainIcon = TaskDialogIcon.TaskDialogIconWarning;
                sb.AppendLine();
                foreach (var x in r.Violations.Take(8)) sb.AppendLine("• " + x);
                if (r.Violations.Count > 8) sb.AppendLine($"• … and {r.Violations.Count - 8} more");
                sb.AppendLine("Problem areas are marked in red (line style \"VT - Violation\").");
            }
            if (warnings.Count > 0)
            {
                sb.AppendLine();
                foreach (var w in warnings.Distinct()) sb.AppendLine("Note: " + w);
            }
            td.MainContent = sb.ToString();
            td.FooterText = "Kinematic (low-speed, no tyre slip) model. Verify vehicle data against your design standard. " +
                            "Select the result and use Update to re-run after editing the path.";
            td.Show();
        }
    }

    /// <summary>Suppresses harmless warnings (e.g. overlapping lines) so they don't interrupt the user.</summary>
    class WarningSwallower : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
        {
            foreach (var f in a.GetFailureMessages())
                if (f.GetSeverity() == FailureSeverity.Warning) a.DeleteWarning(f);
            return FailureProcessingResult.Continue;
        }
    }
}
