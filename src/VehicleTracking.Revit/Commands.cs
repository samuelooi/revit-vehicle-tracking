using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using VehicleTracking.Core;
using DialogResult = System.Windows.Forms.DialogResult;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;
using TaskDialogIcon = Autodesk.Revit.UI.TaskDialogIcon;

namespace VehicleTracking.Revit
{
    static class Common
    {
        public const string Title = "Vehicle Tracking";

        public static bool IsVtGroup(Group g) => g?.GroupType != null &&
            (g.GroupType.Name.StartsWith(App.GroupPrefix) || g.GroupType.Name.StartsWith(App.TurningCirclePrefix));

        public static bool IsVtVolume(Element e) => e is DirectShape d && d.ApplicationId == SweptVolumeBuilder.AppId;

        /// <summary>A 2D swept path / turning circle made as a Generic Model element.</summary>
        public static bool IsVtModelPath(Element e) => e is DirectShape d && d.ApplicationId == SweptPathDrawer.PathAppId;

        /// <summary>A swept path or turning circle in either output (detail group or Generic Model element).</summary>
        public static bool IsVtPath(Element e) => (e is Group g && IsVtGroup(g)) || IsVtModelPath(e);

        /// <summary>The name that links a swept path, its 3D volume and its settings.</summary>
        public static string LinkOf(Element e) => e is Group g ? g.GroupType.Name : (e as DirectShape)?.ApplicationDataId;

        public static bool CheckPlanOrDrafting(View view)
        {
            if (view is ViewPlan || view is ViewDrafting) return true;
            TaskDialog.Show(Title, "Open a plan view (floor, site, area or ceiling plan) or a drafting view first.");
            return false;
        }

        public static VehicleLibrary Library()
        {
            try { return App.LoadLibrary(); }
            catch (Exception ex)
            {
                TaskDialog.Show(Title, $"Could not read the vehicle library:\n{App.LibraryPath}\n\n{ex.Message}");
                return null;
            }
        }

        /// <summary>Asks for floors when the options say so. Returns null for a flat volume.</summary>
        public static FloorSurface FloorsFor(UIDocument uidoc, SweptPathOptions o, List<string> notes)
        {
            if (!(o.CreateVolume && o.FollowFloors)) return null;
            var surface = FloorSurface.Pick(uidoc);
            if (surface == null || surface.IsEmpty)
            {
                notes.Add("No floors were selected, so the volume was extruded flat and the ramp check was skipped.");
                return null;
            }
            return surface;
        }
    }

    // =====================================================================================

    [Transaction(TransactionMode.Manual)]
    public class SweptPathCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var uidoc = data.Application.ActiveUIDocument;
            if (uidoc == null) return Result.Cancelled;
            var view = uidoc.Document.ActiveView;
            if (!Common.CheckPlanOrDrafting(view)) return Result.Cancelled;
            var library = Common.Library();
            if (library == null) return Result.Failed;

            if (!Ask(library, SweptPathOptions.Last, null, view is ViewPlan, out var vehicle, out var options)) return Result.Cancelled;

            var path = PathPicker.Pick(uidoc);
            if (path == null) return Result.Cancelled;
            return Run(uidoc, view, vehicle, options, path, null);
        }

        internal static bool Ask(VehicleLibrary library, SweptPathOptions initial, Vehicle ensure, bool allow3D,
            out Vehicle vehicle, out SweptPathOptions options)
        {
            vehicle = null; options = null;
            using (var dlg = new SweptPathDialog(library, initial, allow3D))
            {
                if (ensure != null) dlg.EnsureVehicle(ensure);
                if (dlg.ShowDialog() != DialogResult.OK) return false;
                vehicle = dlg.SelectedVehicle;
                options = dlg.Options;
                SweptPathOptions.Last = options;
                return true;
            }
        }

        internal static Result Run(UIDocument uidoc, View view, Vehicle vehicle, SweptPathOptions options, PickedPath path,
            ICollection<ElementId> toDelete, FloorSurface surface = null, bool askFloors = true)
        {
            var notes = new List<string>(path.Warnings);
            if (askFloors) surface = Common.FloorsFor(uidoc, options, notes);
            return Runner.Execute(uidoc, view, vehicle, options, path, surface, toDelete, notes);
        }
    }

    // =====================================================================================

    [Transaction(TransactionMode.Manual)]
    public class UpdateSweptPathCommand : IExternalCommand
    {
        class VtFilter : ISelectionFilter
        {
            public bool AllowElement(Element e) => Common.IsVtPath(e) || Common.IsVtVolume(e);
            public bool AllowReference(Reference r, XYZ p) => false;
        }

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var uidoc = data.Application.ActiveUIDocument;
            if (uidoc == null) return Result.Cancelled;
            var doc = uidoc.Document;

            var target = uidoc.Selection.GetElementIds().Select(doc.GetElement)
                .FirstOrDefault(e => Common.IsVtPath(e) || Common.IsVtVolume(e));
            if (target == null)
            {
                try { target = doc.GetElement(uidoc.Selection.PickObject(ObjectType.Element, new VtFilter(), "Vehicle Tracking: pick the swept path (or its 3D volume) to update")); }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            }

            var record = RunRecord.LoadFrom(target);
            string link = Common.LinkOf(target);
            if (record == null)
            {
                // a group without a record may still have a volume with one, and vice versa
                var other = FindLinked(doc, link).Select(doc.GetElement).FirstOrDefault(e => RunRecord.LoadFrom(e) != null);
                record = other != null ? RunRecord.LoadFrom(other) : null;
            }
            if (record == null)
            {
                TaskDialog.Show(Common.Title, "This swept path was made by an earlier version and has no stored settings.\n" +
                                              "Delete it with Clear Swept Paths and run Swept Path again.");
                return Result.Cancelled;
            }

            var view = doc.GetElement(Ids.From(record.ViewId)) as View ?? doc.ActiveView;
            var path = PathPicker.FromIds(doc, record.PathIds, new XYZ(record.StartX, record.StartY, record.StartZ), out string err);
            if (path == null) { TaskDialog.Show(Common.Title, err); return Result.Failed; }

            var library = Common.Library();
            if (library == null) return Result.Failed;
            if (!SweptPathCommand.Ask(library, record.Options, record.Vehicle, view is ViewPlan, out var vehicle, out var options))
                return Result.Cancelled;

            // keep the same floors unless the floor option was switched on now
            FloorSurface surface = null;
            bool askFloors = true;
            if (options.CreateVolume && options.FollowFloors && record.FloorIds.Count > 0)
            {
                surface = FloorSurface.FromIds(doc, record.FloorIds);
                askFloors = surface == null;
            }
            return SweptPathCommand.Run(uidoc, view, vehicle, options, path, FindLinked(doc, link), surface, askFloors);
        }

        /// <summary>The group and 3D volume(s) that belong to one swept path.</summary>
        internal static List<ElementId> FindLinked(Document doc, string link)
        {
            var ids = new FilteredElementCollector(doc).OfClass(typeof(Group)).Cast<Group>()
                .Where(g => g.GroupType.Name == link).Select(g => g.Id).ToList();
            ids.AddRange(SweptVolumeBuilder.Find(doc, new HashSet<string> { link }));
            ids.AddRange(new FilteredElementCollector(doc).OfClass(typeof(DirectShape))
                .Where(e => Common.IsVtModelPath(e) && ((DirectShape)e).ApplicationDataId == link).Select(e => e.Id));
            return ids;
        }
    }

    // =====================================================================================

    [Transaction(TransactionMode.Manual)]
    public class TurnPathCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var uidoc = data.Application.ActiveUIDocument;
            if (uidoc == null) return Result.Cancelled;
            var doc = uidoc.Document;
            var view = doc.ActiveView;
            if (!Common.CheckPlanOrDrafting(view)) return Result.Cancelled;
            var library = Common.Library();
            if (library == null) return Result.Failed;

            Vehicle vehicle; double radius;
            using (var dlg = new VehiclePickerForm(library, SweptPathOptions.Last.VehicleName, true,
                "Turn Path", "Draws a path for the front axle: entry line → arc → exit line.\nThe radius is measured to the front axle centre."))
            {
                if (dlg.ShowDialog() != DialogResult.OK) return Result.Cancelled;
                vehicle = dlg.SelectedVehicle;
                radius = dlg.RadiusM;
            }

            CurveElement entry, exit;
            try
            {
                var f = new CurveElementFilter(new HashSet<ElementId>(), linesOnly: true);
                entry = (CurveElement)doc.GetElement(uidoc.Selection.PickObject(ObjectType.Element, f, "Vehicle Tracking: pick the ENTRY line (straight line the vehicle drives in along)"));
                f = new CurveElementFilter(new HashSet<ElementId> { entry.Id }, linesOnly: true);
                exit = (CurveElement)doc.GetElement(uidoc.Selection.PickObject(ObjectType.Element, f, "Vehicle Tracking: pick the EXIT line (straight line the vehicle drives out along)"));
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }

            var e0 = entry.GeometryCurve.GetEndPoint(0); var e1 = entry.GeometryCurve.GetEndPoint(1);
            var x0 = exit.GeometryCurve.GetEndPoint(0); var x1 = exit.GeometryCurve.GetEndPoint(1);
            double z = e0.Z;

            // corner = intersection of the two infinite lines; order each line's ends relative to it
            FilletPath fp;
            try
            {
                var probe = FilletPath.Compute(PathPicker.ToVec(e0), PathPicker.ToVec(e1), PathPicker.ToVec(x0), PathPicker.ToVec(x1), radius);
                var c = probe.Corner;
                Vec2 ea = PathPicker.ToVec(e0), eb = PathPicker.ToVec(e1), xa = PathPicker.ToVec(x0), xb = PathPicker.ToVec(x1);
                if (Vec2.Distance(ea, c) < Vec2.Distance(eb, c)) { var t = ea; ea = eb; eb = t; }  // ea = far end
                if (Vec2.Distance(xa, c) > Vec2.Distance(xb, c)) { var t = xa; xa = xb; xb = t; }  // xb = far end
                fp = FilletPath.Compute(ea, eb, xa, xb, radius);
            }
            catch (ArgumentException ex) { TaskDialog.Show(Common.Title, ex.Message); return Result.Cancelled; }

            var notes = new List<string>();
            var created = new List<CurveElement>();
            using (var t = new Transaction(doc, "Vehicle Tracking - Turn Path"))
            {
                t.Start();
                var style = SweptPathDrawer.GetLineStyle(doc, SweptPathDrawer.StylePath, new Color(0, 112, 192), 3);
                CurveElement Add(Curve c)
                {
                    CurveElement ce = entry is DetailCurve
                        ? (CurveElement)doc.Create.NewDetailCurve(view, c)
                        : doc.Create.NewModelCurve(c, ((ModelCurve)entry).SketchPlane);
                    ce.LineStyle = style;
                    created.Add(ce);
                    return ce;
                }
                XYZ P(Vec2 v) => PathPicker.ToXyz(v, z);
                double tol = doc.Application.ShortCurveTolerance * 2;

                if (fp.EntryTooShort) notes.Add("The entry line is shorter than the arc needs - the path starts at the start of the arc.");
                else if (P(fp.Start).DistanceTo(P(fp.TangentIn)) > tol) Add(Line.CreateBound(P(fp.Start), P(fp.TangentIn)));
                Add(Arc.Create(P(fp.TangentIn), P(fp.TangentOut), P(fp.ArcMid)));
                if (fp.ExitTooShort) notes.Add("The exit line is shorter than the arc needs - the path ends at the end of the arc.");
                else if (P(fp.TangentOut).DistanceTo(P(fp.End)) > tol) Add(Line.CreateBound(P(fp.TangentOut), P(fp.End)));
                t.Commit();
            }
            uidoc.Selection.SetElementIds(created.Select(c => c.Id).ToList());

            var td = new TaskDialog(Common.Title)
            {
                MainInstruction = $"Turn path drawn: {Math.Abs(fp.TurnAngleDeg):0}° turn, radius {radius:0.00} m",
                MainContent = (radius < vehicle.MinCentrelineRadiusM - 0.01
                                  ? $"Warning: {radius:0.00} m is tighter than {vehicle.Name}'s minimum of {vehicle.MinCentrelineRadiusM:0.00} m.\n" : "") +
                              "The new path lines use line style \"VT - Path\". Drag the original lines and run Turn Path again to try other geometry." +
                              (notes.Count > 0 ? "\n\n" + string.Join("\n", notes) : ""),
            };
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, $"Run Swept Path on it now ({vehicle.Name})");
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Done");
            if (td.Show() != TaskDialogResult.CommandLink1) return Result.Succeeded;

            var initial = SweptPathOptions.Last;
            initial.VehicleName = vehicle.Name;
            if (!SweptPathCommand.Ask(library, initial, null, view is ViewPlan, out var v2, out var options)) return Result.Succeeded;
            var path = PathPicker.Build(created, PathPicker.ToXyz(fp.EntryTooShort ? fp.TangentIn : fp.Start, z));
            return SweptPathCommand.Run(uidoc, view, v2, options, path, null);
        }
    }

    // =====================================================================================

    [Transaction(TransactionMode.Manual)]
    public class TurningCircleCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var uidoc = data.Application.ActiveUIDocument;
            if (uidoc == null) return Result.Cancelled;
            var doc = uidoc.Document;
            var view = doc.ActiveView;
            if (!Common.CheckPlanOrDrafting(view)) return Result.Cancelled;
            var library = Common.Library();
            if (library == null) return Result.Failed;

            Vehicle vehicle;
            using (var dlg = new VehiclePickerForm(library, SweptPathOptions.Last.VehicleName, false,
                "Turning Circle", "Draws the vehicle's full-lock turning circle (wall to wall and kerb to kerb) at a point you pick."))
            {
                if (dlg.ShowDialog() != DialogResult.OK) return Result.Cancelled;
                vehicle = dlg.SelectedVehicle;
            }

            XYZ at;
            try { at = uidoc.Selection.PickPoint("Vehicle Tracking: pick the centre of the turning circle"); }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException)
            {
                TaskDialog.Show(Common.Title, "This view has no work plane to pick a point on. Set a work plane (Architecture > Set) and try again.");
                return Result.Cancelled;
            }

            TurningCircle tc;
            try { tc = TurningCircle.Compute(vehicle); }
            catch (Exception ex) { TaskDialog.Show(Common.Title, ex.Message); return Result.Failed; }

            var c = PathPicker.ToVec(at);
            Vec2 Sh(Vec2 p) => p + c;
            using (var t = new Transaction(doc, "Vehicle Tracking - Turning Circle"))
            {
                t.Start();
                bool asModel = SweptPathOptions.Last.OutputAsModel && view is ViewPlan;
                var d = new SweptPathDrawer(doc, view, at.Z, asModel);
                var env = d.GetLineStyle(SweptPathDrawer.StyleEnvelope, new Color(231, 111, 81), 5);
                var whl = d.GetLineStyle(SweptPathDrawer.StyleWheels, new Color(42, 157, 143), 2);
                var outl = d.GetLineStyle(SweptPathDrawer.StyleOutline, new Color(38, 70, 83), 1);

                d.DrawCircle(c, tc.OuterBodyRadius, env);
                if (tc.InnerBodyRadius > 0.05) d.DrawCircle(c, tc.InnerBodyRadius, env);
                d.DrawCircle(c, tc.OuterFrontTyreRadius, whl);
                if (tc.InnerRearTyreRadius > 0.05) d.DrawCircle(c, tc.InnerRearTyreRadius, whl);
                d.DrawCircle(c, tc.CentrelineRadius, outl);
                d.DrawPolyline(new[] { c + new Vec2(-0.3, 0), c + new Vec2(0.3, 0) }, false, outl);
                d.DrawPolyline(new[] { c + new Vec2(0, -0.3), c + new Vec2(0, 0.3) }, false, outl);
                foreach (var pl in Simulator.OutlineAt(vehicle, tc.Pose))
                    d.DrawPolyline(pl.Points.Select(Sh).ToList(), pl.Closed, outl);

                string text =
                    $"{vehicle.Name} - turning radii, 180° turn at full lock ({vehicle.MaxSteeringAngleDeg:0.0}°, AASHTO method)\n" +
                    $"Wall to wall (body) radius: {tc.OuterBodyRadius:0.00} m (Ø {2 * tc.OuterBodyRadius:0.00} m)\n" +
                    $"Kerb to kerb (outer front tyre) radius: {tc.OuterFrontTyreRadius:0.00} m (Ø {2 * tc.OuterFrontTyreRadius:0.00} m)\n" +
                    $"Inner body radius: {tc.InnerBodyRadius:0.00} m\n" +
                    $"Inner rear tyre radius: {tc.InnerRearTyreRadius:0.00} m\n" +
                    $"Front axle centreline radius: {tc.CentrelineRadius:0.00} m";
                d.AddText(c + new Vec2(tc.OuterBodyRadius + 1.0, tc.OuterBodyRadius * 0.5), text);
                if (SweptPathOptions.Last.LabelVehicles)
                    d.DrawVehicleLabel(vehicle, tc.Pose, d.GetLineStyle(SweptPathDrawer.StyleLabel, new Color(38, 70, 83), 1), c);
                string link = SweptPathDrawer.UniqueLinkName(doc, $"{App.TurningCirclePrefix} - {vehicle.Name}");
                var g = d.Finish(link, link, $"{vehicle.Name} | {vehicle.Library} | turning circle");
                t.Commit();
                if (g != null) uidoc.Selection.SetElementIds(new List<ElementId> { g.Id });
            }
            return Result.Succeeded;
        }
    }

    // =====================================================================================

    [Transaction(TransactionMode.Manual)]
    public class CheckClashesCommand : IExternalCommand
    {
        static readonly BuiltInCategory[] Categories =
        {
            BuiltInCategory.OST_Walls, BuiltInCategory.OST_Columns, BuiltInCategory.OST_StructuralColumns,
            BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Floors,
            BuiltInCategory.OST_Roofs, BuiltInCategory.OST_Ceilings, BuiltInCategory.OST_Doors, BuiltInCategory.OST_Windows,
            BuiltInCategory.OST_Stairs, BuiltInCategory.OST_StairsRailing, BuiltInCategory.OST_Ramps,
            BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_SpecialityEquipment, BuiltInCategory.OST_MechanicalEquipment,
            BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_CableTray,
            BuiltInCategory.OST_LightingFixtures, BuiltInCategory.OST_Planting, BuiltInCategory.OST_Site,
        };

        const double MinClashM3 = 0.0005; // ignore touching / sub-litre overlaps

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var uidoc = data.Application.ActiveUIDocument;
            if (uidoc == null) return Result.Cancelled;
            var doc = uidoc.Document;

            // volumes: selected ones, those of selected swept-path groups, or all in the model
            var sel = uidoc.Selection.GetElementIds().Select(doc.GetElement).ToList();
            var links = new HashSet<string>(sel.Where(Common.IsVtPath).Select(Common.LinkOf));
            var volumes = sel.Where(Common.IsVtVolume).Cast<DirectShape>().ToList();
            if (links.Count > 0)
                volumes.AddRange(SweptVolumeBuilder.Find(doc, links).Select(doc.GetElement).Cast<DirectShape>());
            if (volumes.Count == 0)
                volumes = SweptVolumeBuilder.Find(doc, null).Select(doc.GetElement).Cast<DirectShape>().ToList();
            volumes = volumes.GroupBy(v => v.Id).Select(g => g.First()).ToList();
            if (volumes.Count == 0)
            {
                TaskDialog.Show(Common.Title, "There are no 3D swept volumes in this model. Run Swept Path with \"Create 3D swept volume\" ticked first.");
                return Result.Cancelled;
            }

            var exclude = new HashSet<ElementId>(SweptVolumeBuilder.Find(doc, null));
            exclude.UnionWith(new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Where(Common.IsVtModelPath).Select(e => e.Id));
            var clashes = new Dictionary<ElementId, double>(); // element -> overlap m³ (NaN = not measured)
            bool approximate = false;
            double ft3 = Math.Pow(0.3048, 3);

            foreach (var vol in volumes)
            {
                var rec = RunRecord.LoadFrom(vol);
                if (rec != null) foreach (var f in rec.FloorIds) exclude.Add(Ids.From(f));   // the floors it drives on

                var geo = SweptVolumeBuilder.Geometry(vol);
                var solids = geo.OfType<Solid>().ToList();
                var cat = new ElementMulticategoryFilter(Categories.Select(c => c).ToList());
                if (solids.Count > 0)
                {
                    foreach (var solid in solids)
                    {
                        // lift 25 mm so the floor the volume stands on does not count as a clash
                        var test = SolidUtils.CreateTransformed(solid, Transform.CreateTranslation(new XYZ(0, 0, 0.025 / 0.3048)));
                        var found = new FilteredElementCollector(doc).WhereElementIsNotElementType().WherePasses(cat)
                            .WherePasses(new ElementIntersectsSolidFilter(test)).ToElements();
                        foreach (var e in found)
                        {
                            if (exclude.Contains(e.Id)) continue;
                            double v = OverlapVolume(test, e) * ft3;
                            if (!double.IsNaN(v) && v < MinClashM3) continue;
                            clashes[e.Id] = clashes.TryGetValue(e.Id, out var prev) && !double.IsNaN(prev) ? prev + v : v;
                        }
                    }
                }
                else
                {
                    // mesh volume: fall back to bounding boxes
                    approximate = true;
                    var bb = vol.get_BoundingBox(null);
                    if (bb == null) continue;
                    var outline = new Outline(bb.Min + new XYZ(0, 0, 0.025 / 0.3048), bb.Max);
                    foreach (var e in new FilteredElementCollector(doc).WhereElementIsNotElementType().WherePasses(cat)
                                 .WherePasses(new BoundingBoxIntersectsFilter(outline)).ToElements())
                        if (!exclude.Contains(e.Id)) clashes[e.Id] = double.NaN;
                }
            }

            if (clashes.Count == 0)
            {
                TaskDialog.Show(Common.Title, $"No clashes: nothing intrudes into the {volumes.Count} swept volume(s)." +
                    (approximate ? "\n\n(Some volumes are meshes; they were checked by bounding box only.)" : ""));
                return Result.Succeeded;
            }

            var ids = clashes.Keys.ToList();
            uidoc.Selection.SetElementIds(ids);
            var sb = new StringBuilder();
            foreach (var grp in ids.Select(doc.GetElement).GroupBy(e => e.Category?.Name ?? "Other").OrderByDescending(g => g.Count()))
                sb.AppendLine($"{grp.Key}: {grp.Count()}");
            sb.AppendLine();
            foreach (var id in ids.OrderByDescending(i => double.IsNaN(clashes[i]) ? 0 : clashes[i]).Take(12))
            {
                var e = doc.GetElement(id);
                string type = doc.GetElement(e.GetTypeId())?.Name ?? e.Name;
                string v = double.IsNaN(clashes[id]) ? "" : $" - {clashes[id] * 1000:0} litres";
                sb.AppendLine($"• {e.Category?.Name}: {type} [{Ids.Value(id)}]{v}");
            }
            if (ids.Count > 12) sb.AppendLine($"• … and {ids.Count - 12} more");
            if (approximate) sb.AppendLine("\nSome volumes are meshes, so they were checked by bounding box only (may over-report).");
            sb.AppendLine("\nThe clashing elements are selected. Linked models are not checked.");

            var td = new TaskDialog(Common.Title)
            {
                MainInstruction = $"{ids.Count} element(s) clash with the swept volume",
                MainIcon = TaskDialogIcon.TaskDialogIconWarning,
                MainContent = sb.ToString(),
            };
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Isolate the clashes and the swept volumes in this view",
                "Temporary isolate - reset it with the sunglasses icon on the view control bar.");
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Close");
            if (td.Show() == TaskDialogResult.CommandLink1)
            {
                var view = doc.ActiveView;
                using (var t = new Transaction(doc, "Vehicle Tracking - Isolate clashes"))
                {
                    t.Start();
                    try { view.IsolateElementsTemporary(ids.Concat(volumes.Select(v => v.Id)).ToList()); }
                    catch (Exception ex) { TaskDialog.Show(Common.Title, "Could not isolate in this view: " + ex.Message); }
                    t.Commit();
                }
            }
            return Result.Succeeded;
        }

        /// <summary>Overlap volume in ft³, or NaN when Revit cannot compute it.</summary>
        static double OverlapVolume(Solid test, Element e)
        {
            double total = 0;
            bool any = false;
            var geo = e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine });
            if (geo == null) return double.NaN;
            foreach (var s in Solids(geo))
            {
                try
                {
                    var x = BooleanOperationsUtils.ExecuteBooleanOperation(test, s, BooleanOperationsType.Intersect);
                    if (x != null) total += x.Volume;
                    any = true;
                }
                catch { /* Revit cannot intersect this pair - keep as a clash */ return double.NaN; }
            }
            return any ? total : double.NaN;
        }

        static IEnumerable<Solid> Solids(GeometryElement geo)
        {
            foreach (var g in geo)
            {
                if (g is Solid s && s.Volume > 1e-9) yield return s;
                else if (g is GeometryInstance gi)
                    foreach (var x in Solids(gi.GetInstanceGeometry())) yield return x;
            }
        }
    }

    // =====================================================================================

    [Transaction(TransactionMode.Manual)]
    public class ClearSweptPathsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var uidoc = data.Application.ActiveUIDocument;
            if (uidoc == null) return Result.Cancelled;
            var doc = uidoc.Document;
            var view = doc.ActiveView;

            var selIds = uidoc.Selection.GetElementIds();
            var selected = selIds.Select(doc.GetElement).Where(Common.IsVtPath).ToList();
            var selectedVolumes = selIds.Select(doc.GetElement).Where(Common.IsVtVolume).Select(d => d.Id).ToList();
            bool useSelection = selected.Count > 0 || selectedVolumes.Count > 0;
            var groups = useSelection
                ? selected
                : new FilteredElementCollector(doc, view.Id).OfClass(typeof(Group)).Cast<Group>().Where(Common.IsVtGroup).Cast<Element>()
                    .Concat(new FilteredElementCollector(doc, view.Id).OfClass(typeof(DirectShape)).Where(Common.IsVtModelPath)).ToList();

            // 3D volumes linked to those paths (+ any selected / visible in this view)
            var names = new HashSet<string>(groups.Select(Common.LinkOf));
            var volumes = new HashSet<ElementId>(SweptVolumeBuilder.Find(doc, names));
            volumes.UnionWith(selectedVolumes);
            if (!useSelection)
                volumes.UnionWith(new FilteredElementCollector(doc, view.Id).OfClass(typeof(DirectShape))
                    .Where(Common.IsVtVolume).Select(d => d.Id));

            if (groups.Count == 0 && volumes.Count == 0)
            {
                TaskDialog.Show(Common.Title, "No swept paths found in the active view.");
                return Result.Cancelled;
            }

            string scope = useSelection ? "selected" : "in this view";
            var answer = TaskDialog.Show(Common.Title,
                $"Delete {groups.Count} swept path(s) / turning circle(s) and {volumes.Count} 3D swept volume(s) {scope}?",
                TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No);
            if (answer != TaskDialogResult.Yes) return Result.Cancelled;

            using (var t = new Transaction(doc, "Vehicle Tracking - Clear Swept Paths"))
            {
                t.Start();
                var typeIds = groups.OfType<Group>().Select(g => g.GroupType.Id).Distinct().ToList();
                if (volumes.Count > 0) doc.Delete(volumes.ToList());
                if (groups.Count > 0) doc.Delete(groups.Select(g => g.Id).ToList());
                foreach (var id in typeIds)
                    if (doc.GetElement(id) is GroupType gt && gt.Groups.Size == 0) doc.Delete(id);
                t.Commit();
            }
            return Result.Succeeded;
        }
    }

    // =====================================================================================

    [Transaction(TransactionMode.ReadOnly)]
    public class VehicleLibraryCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                var lib = App.LoadLibrary(); // creates the default file on first use
                var td = new TaskDialog(Common.Title)
                {
                    MainInstruction = $"{lib.Vehicles.Count} vehicles in the library",
                    MainContent = string.Join("\n", lib.LibraryNames().Select(n => $"• {n}: {lib.Vehicles.Count(v => (string.IsNullOrEmpty(v.Library) ? "Custom" : v.Library) == n)} vehicles")) +
                                  $"\n\nYour library file:\n{App.LibraryPath}\n\nOffice library: {App.SharedLibraryStatus}\n\nDimensions are in millimetres. Changes are picked up the next time you run a command.",
                };
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Open Vehicles.xml for editing");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Open the library folder");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Reset to the default vehicles",
                    "Overwrites Vehicles.xml (a backup copy is kept).");
                switch (td.Show())
                {
                    case TaskDialogResult.CommandLink1:
                        VehicleLibrary.LoadOrCreate(App.LibraryPath).Save(App.LibraryPath); // your own file only (not the office library)
                        Process.Start(new ProcessStartInfo(App.LibraryPath) { UseShellExecute = true });
                        break;
                    case TaskDialogResult.CommandLink2:
                        Process.Start(new ProcessStartInfo(Path.GetDirectoryName(App.LibraryPath)) { UseShellExecute = true });
                        break;
                    case TaskDialogResult.CommandLink3:
                        File.Copy(App.LibraryPath, App.LibraryPath + $".{DateTime.Now:yyyyMMddHHmmss}.bak", true);
                        VehicleLibrary.CreateDefault().Save(App.LibraryPath);
                        break;
                }
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }
    }
}
