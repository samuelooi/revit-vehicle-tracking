using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using VehicleTracking.Core;

namespace VehicleTracking.Revit
{
    class FloorFilter : ISelectionFilter
    {
        public bool AllowElement(Element e) => e is Floor;
        public bool AllowReference(Reference r, XYZ p) => false;
    }

    /// <summary>Samples the top surface of a set of floors with vertical rays.</summary>
    public class FloorSurface
    {
        readonly List<Face> _faces = new List<Face>();
        readonly double _zLo, _zHi;
        public int FloorCount { get; }
        public List<ElementId> FloorIds { get; }

        public FloorSurface(Document doc, IList<Floor> floors)
        {
            FloorCount = floors.Count;
            FloorIds = floors.Select(f => f.Id).ToList();
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var f in floors)
            {
                foreach (var r in HostObjectUtils.GetTopFaces(f))
                    if (f.GetGeometryObjectFromReference(r) is Face face) _faces.Add(face);
                var bb = f.get_BoundingBox(null);
                if (bb != null) { lo = Math.Min(lo, bb.Min.Z); hi = Math.Max(hi, bb.Max.Z); }
            }
            _zLo = lo - 1;
            _zHi = hi + 1;
        }

        public bool IsEmpty => _faces.Count == 0;

        /// <summary>Highest floor top at (x, y) in metres, or NaN if there is no floor there.</summary>
        public double ElevationAt(double xM, double yM)
        {
            double x = xM * PathPicker.FeetPerMetre, y = yM * PathPicker.FeetPerMetre;
            var ray = Line.CreateBound(new XYZ(x, y, _zLo), new XYZ(x, y, _zHi));
            double best = double.NaN;
            foreach (var face in _faces)
            {
                if (face.Intersect(ray, out IntersectionResultArray hits) != SetComparisonResult.Overlap || hits == null) continue;
                foreach (IntersectionResult h in hits)
                {
                    double z = h.XYZPoint.Z / PathPicker.FeetPerMetre;
                    if (double.IsNaN(best) || z > best) best = z;
                }
            }
            return best;
        }

        public static FloorSurface FromIds(Document doc, IEnumerable<long> ids)
        {
            var floors = ids.Select(i => doc.GetElement(Ids.From(i))).OfType<Floor>().ToList();
            return floors.Count == 0 ? null : new FloorSurface(doc, floors);
        }

        public static FloorSurface Pick(UIDocument uidoc)
        {
            IList<Reference> refs;
            try
            {
                refs = uidoc.Selection.PickObjects(ObjectType.Element, new FloorFilter(),
                    "Vehicle Tracking: select the floors / ramps the vehicle drives on, then click Finish");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return null; }
            var floors = refs.Select(r => uidoc.Document.GetElement(r)).OfType<Floor>().ToList();
            return floors.Count == 0 ? null : new FloorSurface(uidoc.Document, floors);
        }
    }

    /// <summary>Creates the 3D swept volume as a Generic Model DirectShape.</summary>
    public static class SweptVolumeBuilder
    {
        public const string AppId = "VehicleTracking";
        const string MaterialName = "VT - Swept Volume";

        public class Outcome
        {
            public ElementId Id;
            public string Description;
            public List<string> Warnings = new List<string>();
        }

        /// <summary>Call inside a transaction.</summary>
        public static Outcome Create(Document doc, SweptPathResult r, List<List<Vec2>> rings, double heightM, double baseElevationFt,
            FloorSurface surface, string linkName, string comment)
        {
            var outcome = new Outcome();
            var matId = GetMaterial(doc);
            IList<GeometryObject> shape;

            if (surface == null)
            {
                // flat: a clean extrusion from the path's level
                var loops = new List<CurveLoop>();
                double z = baseElevationFt;
                foreach (var ring in rings)
                {
                    var loop = ToCurveLoop(doc, PolylineUtils.Simplify(ring, 0.01, true), z);
                    if (loop != null) loops.Add(loop);
                }
                var solid = GeometryCreationUtilities.CreateExtrusionGeometry(loops, XYZ.BasisZ,
                    heightM * PathPicker.FeetPerMetre, new SolidOptions(matId, ElementId.InvalidElementId));
                shape = new List<GeometryObject> { solid };
                outcome.Description = $"Swept volume: Generic Model, {heightM:0.0#} m high from the path level ({solid.Volume * Math.Pow(0.3048, 3):0} m³).";
            }
            else
            {
                double cell = 0.5;
                // keep very large envelopes to a sensible triangle count
                double area = Math.Abs(rings.Sum(x => PolylineUtils.SignedArea(x)));
                if (area / (cell * cell) > 8000) cell = Math.Sqrt(area / 8000);
                var mesh = EnvelopeMesher.Build(rings, heightM, cell, surface.ElevationAt);

                var b = new TessellatedShapeBuilder();
                b.OpenConnectedFaceSet(true);
                double f = PathPicker.FeetPerMetre;
                foreach (var t in mesh.Triangles)
                {
                    var pts = t.Select(i => new XYZ(mesh.Vertices[i].X * f, mesh.Vertices[i].Y * f, mesh.Vertices[i].Z * f)).ToList();
                    b.AddFace(new TessellatedFace(pts, matId));
                }
                b.CloseConnectedFaceSet();
                b.Target = TessellatedShapeBuilderTarget.AnyGeometry;
                b.Fallback = TessellatedShapeBuilderFallback.Mesh;
                b.Build();
                var res = b.GetBuildResult();
                if (res.Outcome == TessellatedShapeBuilderOutcome.Nothing)
                    throw new InvalidOperationException("Revit could not build the swept volume geometry.");
                shape = res.GetGeometricalObjects();

                string kind = res.Outcome == TessellatedShapeBuilderOutcome.Solid ? "solid" : "mesh";
                outcome.Description = $"Swept volume: Generic Model ({kind}), {heightM:0.0#} m above {surface.FloorCount} floor(s), " +
                                      $"underside from {mesh.MinZ:0.00} m to {mesh.MaxZ - heightM:0.00} m.";
                if (mesh.UnsupportedPoints > 0)
                    outcome.Warnings.Add($"{mesh.UnsupportedPoints} of {mesh.SampledPoints} volume points had no selected floor beneath them " +
                                         "(the vehicle overhangs the floor edge). They use the height of the nearest floor point.");
            }

            var ds = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));
            ds.ApplicationId = AppId;
            ds.ApplicationDataId = linkName;
            ds.SetShape(shape);
            ds.SetName($"VT Swept Volume - {r.Vehicle.Name}");
            ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(comment);
            outcome.Id = ds.Id;
            return outcome;
        }

        static CurveLoop ToCurveLoop(Document doc, List<Vec2> ring, double z)
        {
            double tol = doc.Application.ShortCurveTolerance * 1.5;
            var pts = new List<XYZ>();
            foreach (var p in ring)
            {
                var x = new XYZ(p.X * PathPicker.FeetPerMetre, p.Y * PathPicker.FeetPerMetre, z);
                if (pts.Count == 0 || pts[pts.Count - 1].DistanceTo(x) >= tol) pts.Add(x);
            }
            while (pts.Count > 3 && pts[pts.Count - 1].DistanceTo(pts[0]) < tol) pts.RemoveAt(pts.Count - 1);
            if (pts.Count < 3) return null;
            var loop = new CurveLoop();
            for (int i = 0; i < pts.Count; i++) loop.Append(Line.CreateBound(pts[i], pts[(i + 1) % pts.Count]));
            return loop;
        }

        static ElementId GetMaterial(Document doc)
        {
            var m = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>().FirstOrDefault(x => x.Name == MaterialName);
            if (m != null) return m.Id;
            var id = Material.Create(doc, MaterialName);
            var mat = (Material)doc.GetElement(id);
            mat.Color = new Color(231, 111, 81);
            mat.Transparency = 60;
            mat.UseRenderAppearanceForShading = false;
            return id;
        }

        /// <summary>Solids (or meshes) of a swept volume.</summary>
        public static List<GeometryObject> Geometry(Element e)
        {
            var list = new List<GeometryObject>();
            var geo = e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine });
            if (geo == null) return list;
            foreach (var g in geo)
            {
                if (g is Solid s && s.Volume > 1e-9) list.Add(s);
                else if (g is Mesh m) list.Add(m);
                else if (g is GeometryInstance gi)
                    foreach (var x in gi.GetInstanceGeometry())
                        if (x is Solid s2 && s2.Volume > 1e-9) list.Add(s2);
            }
            return list;
        }

        /// <summary>Swept volumes linked to the given swept-path group names (or all, if names is null).</summary>
        public static List<ElementId> Find(Document doc, ICollection<string> names)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Cast<DirectShape>()
                .Where(d => d.ApplicationId == AppId && (names == null || names.Contains(d.ApplicationDataId)))
                .Select(d => d.Id).ToList();
        }
    }
}
