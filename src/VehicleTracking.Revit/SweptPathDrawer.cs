using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using VehicleTracking.Core;

namespace VehicleTracking.Revit
{
    /// <summary>
    /// Writes a swept path into Revit, either as ONE Generic Model element (model curves with their own
    /// subcategories: visible in every plan, section and 3D view) or as detail lines + filled region grouped in one view.
    /// </summary>
    public class SweptPathDrawer
    {
        public const string StyleEnvelope = "VT - Swept Envelope";
        public const string StyleWheels = "VT - Wheel Tracks";
        public const string StyleOutline = "VT - Vehicle Outline";
        public const string StyleViolation = "VT - Violation";
        public const string StyleClearance = "VT - Clearance";
        public const string StyleLabel = "VT - Vehicle Label";
        public const string StylePath = "VT - Path";
        public const string HatchType = "VT - Swept Envelope";
        const string HatchPattern = "VT Swept Hatch";

        /// <summary>ApplicationId of swept-path / turning-circle Generic Model elements (3D volumes use SweptVolumeBuilder.AppId).</summary>
        public const string PathAppId = "VehicleTracking.Path";

        readonly Document _doc;
        readonly View _view;
        readonly double _z;
        readonly double _shortTol;
        readonly bool _model;
        readonly Func<double, double, double> _surface;  // metres -> metres (NaN = none); model mode only
        readonly List<ElementId> _created = new List<ElementId>();
        readonly List<GeometryObject> _geometry = new List<GeometryObject>();
        public List<string> Warnings { get; } = new List<string>();
        public bool ModelMode => _model;

        /// <param name="asModel">true = one Generic Model element; false = detail lines in 'view'.</param>
        /// <param name="surface">Model mode: drape the linework on this floor surface (metres), or null for flat.</param>
        public SweptPathDrawer(Document doc, View view, double elevationFt, bool asModel = false, Func<double, double, double> surface = null)
        {
            _doc = doc;
            _view = view;
            _model = asModel && !(view is ViewDrafting);
            _z = view is ViewDrafting ? 0 : elevationFt;
            _shortTol = doc.Application.ShortCurveTolerance * 1.5;
            _surface = _model ? surface : null;
        }

        // model linework sits 10 mm above the level / floor so the floor does not hide it in plan
        const double LiftM = 0.010;

        XYZ ToXyz(Vec2 p) => ToXyz(p, null);

        XYZ ToXyz(Vec2 p, double? zFt)
        {
            double z = zFt ?? _z;
            if (_model)
            {
                if (zFt == null && _surface != null)
                {
                    double e = _surface(p.X, p.Y);
                    if (!double.IsNaN(e)) z = e * PathPicker.FeetPerMetre;
                }
                z += LiftM * PathPicker.FeetPerMetre;
            }
            return new XYZ(p.X * PathPicker.FeetPerMetre, p.Y * PathPicker.FeetPerMetre, z);
        }

        /// <summary>Draws everything and returns the element made: a Group (detail mode) or a DirectShape (model mode).</summary>
        public Element Draw(SweptPathResult r, SweptPathOptions o, List<List<Vec2>> clearanceRings, string linkName)
        {
            var envStyle = GetLineStyle(StyleEnvelope, new Color(231, 111, 81), 5);
            var wheelStyle = GetLineStyle(StyleWheels, new Color(42, 157, 143), 2);
            var outlineStyle = GetLineStyle(StyleOutline, new Color(38, 70, 83), 1);
            var badStyle = GetLineStyle(StyleViolation, new Color(220, 0, 0), 8);

            // hatch (detail mode only) first so the lines draw on top of it
            if (!_model && o.DrawEnvelope && o.DrawHatch) DrawHatch(r);

            if (o.DrawEnvelope)
                foreach (var ring in r.Envelope)
                    DrawPolyline(PolylineUtils.Simplify(ring, 0.005, true), true, envStyle);

            if (clearanceRings != null && o.ClearanceMm > 0)
            {
                var clrStyle = GetLineStyle(StyleClearance, new Color(244, 162, 97), 1);
                foreach (var ring in clearanceRings)
                    DrawPolyline(PolylineUtils.Simplify(ring, 0.005, true), true, clrStyle);
            }

            if (o.DrawWheelTracks)
                foreach (var t in r.WheelTracks)
                    DrawPolyline(PolylineUtils.Simplify(t.Points, 0.005), false, wheelStyle);

            var outlines = o.DrawOutlines ? r.Outlines
                : r.Outlines.Count > 0 ? new List<List<Polyline2>> { r.Outlines[0], r.Outlines[r.Outlines.Count - 1] } // start and end always
                : new List<List<Polyline2>>();
            foreach (var outline in outlines)
                foreach (var pl in outline)
                    DrawPolyline(pl.Points, pl.Closed, outlineStyle);

            if (o.LabelVehicles)
            {
                var labelStyle = GetLineStyle(StyleLabel, new Color(38, 70, 83), 1);
                var states = OutlineStates(r, o);
                foreach (var s in states) DrawVehicleLabel(r.Vehicle, s, labelStyle);
            }

            // reversing points: a circle round the rear axle where the vehicle stops and changes direction
            foreach (int i in r.ReversingPoints)
                DrawCircle(r.States[i].Units[0].Rear, 0.5, outlineStyle);

            foreach (var v in r.Violations)
            {
                var seg = r.States.Skip(v.StartIndex).Take(v.EndIndex - v.StartIndex + 1).Select(s => s.Units[0].Front).ToList();
                if (seg.Count >= 2 && PolylineUtils.Length(seg) > 0.05)
                    DrawPolyline(PolylineUtils.Simplify(seg, 0.005), false, badStyle);
                DrawCircle(v.Location, 0.75, badStyle);
            }

            return Finish(linkName, $"{App.GroupPrefix} - {r.Vehicle.Name}",
                $"{r.Vehicle.Name} | {r.Vehicle.Library} | swept path");
        }

        /// <summary>The vehicle poses that get an outline (same rule as the simulator).</summary>
        static List<VehicleState> OutlineStates(SweptPathResult r, SweptPathOptions o)
        {
            double ds = r.PathLength / Math.Max(1, r.States.Count - 1);
            var idx = new SortedSet<int> { 0, r.States.Count - 1 };
            foreach (int i in r.ReversingPoints) idx.Add(i);
            if (o.DrawOutlines && r.Settings.OutlineIntervalM > 0)
                for (double d = r.Settings.OutlineIntervalM; d < r.PathLength - r.Settings.OutlineIntervalM * 0.25; d += r.Settings.OutlineIntervalM)
                    idx.Add(Math.Min(r.States.Count - 1, (int)Math.Round(d / Math.Max(1e-6, ds))));
            return idx.Select(i => r.States[i]).ToList();
        }

        TextOutline _labelCache;
        string _labelKey;

        /// <summary>Vehicle name (and its library) written along the body of its longest unit, like AutoTURN.</summary>
        public void DrawVehicleLabel(Vehicle v, VehicleState s, GraphicsStyle style, Vec2 offset = default)
        {
            int k = 0;
            double best = -1;
            for (int i = 0; i < v.Units.Count; i++)
            {
                var ui = v.Units[i];
                double len = ui.Wheelbase + ui.FrontOverhang + ui.RearOverhang;
                if (len > best + 1) { best = len; k = i; }
            }
            var us = s.Units[k];
            var body = Simulator.BodyPolygon(v, k, us);   // f+n, b+n, b-n, f-n
            var centre = (body[0] + body[1] + body[2] + body[3]) / 4 + offset;
            double length = Vec2.Distance(body[0], body[1]), width = Vec2.Distance(body[1], body[2]);

            if (_model)
            {
                string key = v.Name + "|" + v.Library;
                if (_labelKey != key)
                {
                    try { _labelCache = TextOutline.Create(v.Name, v.Library); }
                    catch (Exception ex) { Warnings.Add("Vehicle labels could not be drawn: " + ex.Message); _labelCache = new TextOutline(); }
                    _labelKey = key;
                }
                double? z = null;
                if (_surface != null) { double e = _surface(centre.X, centre.Y); if (!double.IsNaN(e)) z = e * PathPicker.FeetPerMetre; }
                foreach (var fig in _labelCache.Place(centre, us.Heading, length * 0.85, width * 0.55))
                    DrawPolyline(fig, true, style, z ?? _z);
            }
            else
            {
                AddText(centre, $"{v.Name}\n{v.Library}", us.Heading);
            }
        }

        /// <summary>Makes the Group (detail mode) or the Generic Model DirectShape (model mode) from what was drawn.</summary>
        public Element Finish(string linkName, string displayName, string comment)
        {
            if (!_model)
            {
                if (_created.Count == 0) return null;
                var group = _doc.Create.NewGroup(_created);
                group.GroupType.Name = linkName;
                _created.Clear();
                return group;
            }
            if (_geometry.Count == 0) return null;
            var ds = DirectShape.CreateElement(_doc, new ElementId(BuiltInCategory.OST_GenericModel));
            ds.ApplicationId = PathAppId;
            ds.ApplicationDataId = linkName;
            ds.SetShape(_geometry);
            ds.SetName(displayName);
            ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(linkName + " | " + comment);
            _geometry.Clear();
            return ds;
        }

        /// <summary>A unique name used to link the swept path, its 3D volume and its stored settings.</summary>
        public static string UniqueLinkName(Document doc, string baseName)
        {
            var names = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(GroupType)).Select(e => e.Name));
            foreach (var d in new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Cast<DirectShape>())
                if (!string.IsNullOrEmpty(d.ApplicationDataId)) names.Add(d.ApplicationDataId);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string name = $"{baseName} - {stamp}";
            int n = 2;
            while (names.Contains(name)) name = $"{baseName} - {stamp} ({n++})";
            return name;
        }

        public void AddText(Vec2 at, string text, Vec2? along = null)
        {
            if (_model)
            {
                // model mode: the text as letter outlines, 0.3 m high per line
                try
                {
                    var lines = text.Split('\n');
                    var t = TextOutline.Create(lines);
                    var style = GetLineStyle(StyleLabel, new Color(38, 70, 83), 1);
                    double h = 0.3 * (1 + (lines.Length - 1) * 0.69);
                    var dir = along ?? new Vec2(1, 0);
                    // 'at' is the top-left corner for free text, as with a text note
                    var centre = along == null ? at + new Vec2(t.Width / Math.Max(1e-9, t.Height) * h / 2, -h / 2) : at;
                    foreach (var fig in t.Place(centre, dir, 1e9, h)) DrawPolyline(fig, true, style);
                }
                catch (Exception ex) { Warnings.Add("Text could not be drawn: " + ex.Message); }
                return;
            }
            try
            {
                var typeId = _doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
                var opts = new TextNoteOptions(typeId);
                if (along != null)
                {
                    var d = along.Value.Normalized();
                    if (d.X < -1e-9 || (Math.Abs(d.X) <= 1e-9 && d.Y < 0)) d = -d;
                    opts.Rotation = Math.Atan2(d.Y, d.X);
                    opts.HorizontalAlignment = HorizontalTextAlignment.Center;
                }
                var note = TextNote.Create(_doc, _view.Id, ToXyz(at), text, opts);
                _created.Add(note.Id);
            }
            catch (Exception ex) { Warnings.Add("Text could not be placed: " + ex.Message); }
        }

        // ------------------------------------------------------------------ lines

        public void DrawPolyline(IReadOnlyList<Vec2> pts, bool closed, GraphicsStyle style) => DrawPolyline(pts, closed, style, null);

        void DrawPolyline(IReadOnlyList<Vec2> pts, bool closed, GraphicsStyle style, double? zFt)
        {
            var list = pts.ToList();
            if (closed && list.Count > 2) list.Add(list[0]);
            if (list.Count < 2) return;
            XYZ start = ToXyz(list[0], zFt);
            for (int i = 1; i < list.Count; i++)
            {
                var end = ToXyz(list[i], zFt);
                bool last = i == list.Count - 1;
                // merge segments shorter than Revit's tolerance into the next one
                if (start.DistanceTo(end) < _shortTol && !last) continue;
                if (start.DistanceTo(end) < _shortTol) break;
                AddCurve(Line.CreateBound(start, end), style);
                start = end;
            }
        }

        public void DrawCircle(Vec2 c, double radiusM, GraphicsStyle style)
        {
            var centre = ToXyz(c);
            double r = radiusM * PathPicker.FeetPerMetre;
            AddCurve(Arc.Create(centre, r, 0, Math.PI, XYZ.BasisX, XYZ.BasisY), style);
            AddCurve(Arc.Create(centre, r, Math.PI, 2 * Math.PI, XYZ.BasisX, XYZ.BasisY), style);
        }

        void AddCurve(Curve c, GraphicsStyle style)
        {
            try
            {
                if (_model)
                {
                    if (style != null) c.SetGraphicsStyleId(style.Id);
                    _geometry.Add(c);
                    return;
                }
                var dc = _doc.Create.NewDetailCurve(_view, c);
                if (style != null) dc.LineStyle = style;
                _created.Add(dc.Id);
            }
            catch (Exception ex)
            {
                if (Warnings.Count < 5) Warnings.Add("Skipped a line: " + ex.Message);
            }
        }

        /// <summary>Line style for this drawer: a Lines subcategory (detail mode) or a Generic Models subcategory (model mode).</summary>
        public GraphicsStyle GetLineStyle(string name, Color color, int weight) =>
            GetLineStyle(_doc, name, color, weight, _model ? BuiltInCategory.OST_GenericModel : BuiltInCategory.OST_Lines);

        public static GraphicsStyle GetLineStyle(Document doc, string name, Color color, int weight,
            BuiltInCategory parent = BuiltInCategory.OST_Lines)
        {
            var cat = doc.Settings.Categories.get_Item(parent);
            Category sub = null;
            foreach (Category c in cat.SubCategories)
                if (c.Name == name) { sub = c; break; }
            if (sub == null)
            {
                sub = doc.Settings.Categories.NewSubcategory(cat, name);
                sub.LineColor = color;
                sub.SetLineWeight(weight, GraphicsStyleType.Projection);
            }
            return sub.GetGraphicsStyle(GraphicsStyleType.Projection);
        }

        // ------------------------------------------------------------------ hatch (detail mode)

        void DrawHatch(SweptPathResult r)
        {
            try
            {
                var typeId = GetHatchType();
                var loops = new List<CurveLoop>();
                foreach (var ring in r.Envelope)
                {
                    var loop = ToCurveLoop(PolylineUtils.Simplify(ring, 0.01, true));
                    if (loop != null) loops.Add(loop);
                }
                if (loops.Count == 0) return;
                var region = FilledRegion.Create(_doc, typeId, _view.Id, loops);
                // keep the region boundary invisible; the envelope lines provide the edge
                var invisible = new FilteredElementCollector(_doc).OfClass(typeof(GraphicsStyle)).Cast<GraphicsStyle>()
                    .FirstOrDefault(g => g.GraphicsStyleCategory?.Id == new ElementId(BuiltInCategory.OST_InvisibleLines));
                if (invisible != null) region.SetLineStyleId(invisible.Id);
                _created.Add(region.Id);
            }
            catch (Exception ex)
            {
                Warnings.Add("Envelope hatch could not be created (" + ex.Message + "). The envelope lines were still drawn.");
            }
        }

        CurveLoop ToCurveLoop(List<Vec2> ring)
        {
            // drop vertices that would create edges shorter than Revit's tolerance
            var pts = new List<XYZ>();
            foreach (var p in ring)
            {
                var x = ToXyz(p);
                if (pts.Count == 0 || pts[pts.Count - 1].DistanceTo(x) >= _shortTol) pts.Add(x);
            }
            while (pts.Count > 3 && pts[pts.Count - 1].DistanceTo(pts[0]) < _shortTol) pts.RemoveAt(pts.Count - 1);
            if (pts.Count < 3) return null;
            var loop = new CurveLoop();
            for (int i = 0; i < pts.Count; i++) loop.Append(Line.CreateBound(pts[i], pts[(i + 1) % pts.Count]));
            return loop;
        }

        ElementId GetHatchType()
        {
            var existing = new FilteredElementCollector(_doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>().ToList();
            var found = existing.FirstOrDefault(t => t.Name == HatchType);
            if (found != null) return found.Id;

            var pattern = new FilteredElementCollector(_doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
                .FirstOrDefault(f => f.Name == HatchPattern);
            if (pattern == null)
            {
                // 45° drafting hatch at 2.5 mm paper spacing, so model linework underneath stays visible
                var fp = new FillPattern(HatchPattern, FillPatternTarget.Drafting, FillPatternHostOrientation.ToView,
                    Math.PI / 4, 2.5 / 304.8);
                pattern = FillPatternElement.Create(_doc, fp);
            }

            var type = (FilledRegionType)existing.First().Duplicate(HatchType);
            type.ForegroundPatternId = pattern.Id;
            type.ForegroundPatternColor = new Color(231, 111, 81);
            type.BackgroundPatternId = ElementId.InvalidElementId;
            type.IsMasking = false;
            return type.Id;
        }
    }
}
