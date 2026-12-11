using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using VehicleTracking.Core;

namespace VehicleTracking.Revit
{
    class CurveElementFilter : ISelectionFilter
    {
        readonly HashSet<ElementId> _exclude;
        readonly bool _linesOnly;
        public CurveElementFilter(HashSet<ElementId> exclude, bool linesOnly = false) { _exclude = exclude; _linesOnly = linesOnly; }
        public bool AllowElement(Element e) =>
            e is CurveElement ce && !_exclude.Contains(e.Id) && (!_linesOnly || ce.GeometryCurve is Line);
        public bool AllowReference(Reference r, XYZ p) => true;
    }

    /// <summary>The path in Revit internal units (feet), ordered from start to end.</summary>
    public class PickedPath
    {
        public List<XYZ> Points = new List<XYZ>();
        public List<ElementId> CurveIds = new List<ElementId>();
        public List<string> Warnings = new List<string>();
        public double Elevation => Points.Count > 0 ? Points[0].Z : 0;
        public XYZ Start => Points.Count > 0 ? Points[0] : null;
    }

    /// <summary>ElementId &lt;-&gt; long across Revit 2021-2026 APIs.</summary>
    public static class Ids
    {
        public static long Value(ElementId id)
        {
#if NETFRAMEWORK
#pragma warning disable CS0618
            return id.IntegerValue;
#pragma warning restore CS0618
#else
            return id.Value;
#endif
        }

        public static ElementId From(long v)
        {
#if NETFRAMEWORK
#pragma warning disable CS0618
            return new ElementId((int)v);
#pragma warning restore CS0618
#else
            return new ElementId(v);
#endif
        }
    }

    public static class PathPicker
    {
        public const double FeetPerMetre = 1 / 0.3048;
        const double SampleFt = 0.05 * FeetPerMetre;   // sample curves every 50 mm
        const double GapWarnFt = 0.05 * FeetPerMetre;  // warn if segments are > 50 mm apart

        /// <summary>Lets the user pick curve elements one after another. Returns null if nothing was picked.</summary>
        public static PickedPath Pick(UIDocument uidoc)
        {
            var doc = uidoc.Document;
            var picks = new List<CurveElement>();
            XYZ firstPickPoint = null;
            var used = new HashSet<ElementId>();
            while (true)
            {
                string prompt = picks.Count == 0
                    ? "Vehicle Tracking: pick the FIRST path line near the end where the vehicle starts"
                    : $"Vehicle Tracking: pick path line #{picks.Count + 1} (Esc to finish)";
                Reference r;
                try { r = uidoc.Selection.PickObject(ObjectType.Element, new CurveElementFilter(used), prompt); }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { break; }
                if (!(doc.GetElement(r) is CurveElement ce)) continue;
                if (picks.Count == 0) firstPickPoint = r.GlobalPoint;
                used.Add(ce.Id);
                picks.Add(ce);
                uidoc.Selection.SetElementIds(used.ToList());
            }
            uidoc.Selection.SetElementIds(new List<ElementId>());
            if (picks.Count == 0) return null;
            // with one curve the pick point says where it starts; with several, connectivity decides
            return Build(picks, picks.Count == 1 ? firstPickPoint : null);
        }

        /// <summary>Rebuilds a path from stored curve ids (used by Update).</summary>
        public static PickedPath FromIds(Document doc, IList<long> ids, XYZ startHint, out string error)
        {
            error = null;
            var curves = new List<CurveElement>();
            foreach (var id in ids)
            {
                if (!(doc.GetElement(Ids.From(id)) is CurveElement ce))
                {
                    error = $"Path line {id} no longer exists. Run Swept Path again and pick the path.";
                    return null;
                }
                curves.Add(ce);
            }
            return Build(curves, startHint);
        }

        /// <summary>Chains curves end to end. startHint (optional) picks which end of the first curve is the start.</summary>
        public static PickedPath Build(IList<CurveElement> curves, XYZ startHint)
        {
            var result = new PickedPath();
            XYZ current = null;
            for (int i = 0; i < curves.Count; i++)
            {
                var pts = Sample(curves[i].GeometryCurve);
                XYZ a = pts[0], b = pts[pts.Count - 1];
                if (i == 0)
                {
                    bool reverse;
                    if (startHint != null) reverse = Flat(startHint, b) < Flat(startHint, a);
                    else if (curves.Count > 1)
                    {
                        // the start is the end NOT connected to the second curve
                        var next = curves[1].GeometryCurve;
                        double da = Math.Min(Flat(a, next.GetEndPoint(0)), Flat(a, next.GetEndPoint(1)));
                        double db = Math.Min(Flat(b, next.GetEndPoint(0)), Flat(b, next.GetEndPoint(1)));
                        reverse = da < db;
                    }
                    else reverse = false;
                    if (reverse) pts.Reverse();
                }
                else
                {
                    if (Flat(current, pts[pts.Count - 1]) < Flat(current, pts[0])) pts.Reverse();
                    double gap = Flat(current, pts[0]);
                    if (gap > GapWarnFt)
                        result.Warnings.Add($"Gap of {gap / FeetPerMetre * 1000:0} mm before path line #{i + 1} - it was bridged with a straight segment.");
                }
                foreach (var p in pts)
                    if (result.Points.Count == 0 || Flat(result.Points[result.Points.Count - 1], p) > 1e-6)
                        result.Points.Add(p);
                current = result.Points[result.Points.Count - 1];
                result.CurveIds.Add(curves[i].Id);
            }
            return result;
        }

        public static double Flat(XYZ a, XYZ b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        /// <summary>Samples any curve type at ~50 mm spacing.</summary>
        static List<XYZ> Sample(Curve c)
        {
            if (c is Line) return new List<XYZ> { c.GetEndPoint(0), c.GetEndPoint(1) };
            int n = Math.Max(2, (int)Math.Ceiling(c.Length / SampleFt));
            var list = new List<XYZ>(n + 1);
            for (int i = 0; i <= n; i++) list.Add(c.Evaluate((double)i / n, true));
            return list;
        }

        public static List<Vec2> ToMetres(IEnumerable<XYZ> pts) =>
            pts.Select(p => new Vec2(p.X / FeetPerMetre, p.Y / FeetPerMetre)).ToList();

        public static Vec2 ToVec(XYZ p) => new Vec2(p.X / FeetPerMetre, p.Y / FeetPerMetre);
        public static XYZ ToXyz(Vec2 p, double zFt) => new XYZ(p.X * FeetPerMetre, p.Y * FeetPerMetre, zFt);
    }
}
