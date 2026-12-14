using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using VehicleTracking.Core;

namespace VehicleTracking.Revit
{
    /// <summary>
    /// Turns text into closed outline polylines (letters drawn as lines), so a label can live inside a model
    /// element where text notes cannot. Uses the Windows font engine (GDI+).
    /// </summary>
    public class TextOutline
    {
        /// <summary>Letter outlines in a local frame: text centred on (0,0), reading along +X, Y up. Units: em = 1.</summary>
        public readonly List<List<Vec2>> Figures = new List<List<Vec2>>();
        public double Width, Height;

        /// <summary>One or more lines of text; later lines are drawn at 60% of the first line's size.</summary>
        public static TextOutline Create(params string[] lines)
        {
            var t = new TextOutline();
            var texts = lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            if (texts.Count == 0) return t;
            const float em = 100f;
            using (var gp = new GraphicsPath())
            using (var family = PickFamily())
            using (var format = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                format.Alignment = StringAlignment.Center;   // lines centred on each other
                float y = 0;
                for (int i = 0; i < texts.Count; i++)
                {
                    float size = i == 0 ? em : em * 0.6f;
                    gp.AddString(texts[i], family, (int)FontStyle.Regular, size, new PointF(0, y), format);
                    y += size * 1.15f;
                }
                gp.Flatten(null, 0.4f);
                var pts = gp.PathPoints;
                var types = gp.PathTypes;
                List<Vec2> cur = null;
                for (int i = 0; i < pts.Length; i++)
                {
                    var type = (PathPointType)(types[i] & (byte)PathPointType.PathTypeMask);
                    if (type == PathPointType.Start || cur == null)
                    {
                        if (cur != null && cur.Count >= 3) t.Figures.Add(cur);
                        cur = new List<Vec2>();
                    }
                    cur.Add(new Vec2(pts[i].X / em, -pts[i].Y / em)); // GDI is y-down
                    if ((types[i] & (byte)PathPointType.CloseSubpath) != 0)
                    {
                        if (cur.Count >= 3) t.Figures.Add(cur);
                        cur = null;
                    }
                }
                if (cur != null && cur.Count >= 3) t.Figures.Add(cur);
            }
            if (t.Figures.Count == 0) return t;
            double minX = t.Figures.Min(f => f.Min(p => p.X)), maxX = t.Figures.Max(f => f.Max(p => p.X));
            double minY = t.Figures.Min(f => f.Min(p => p.Y)), maxY = t.Figures.Max(f => f.Max(p => p.Y));
            var c = new Vec2((minX + maxX) / 2, (minY + maxY) / 2);
            // centre, and thin out the flattened curves (1.5% of the letter height: a few mm on a typical label, invisible)
            for (int i = 0; i < t.Figures.Count; i++)
                t.Figures[i] = PolylineUtils.Simplify(t.Figures[i].Select(p => p - c).ToList(), 0.015, true);
            t.Figures.RemoveAll(f => f.Count < 3);
            t.Width = maxX - minX;
            t.Height = maxY - minY;
            return t;
        }

        static FontFamily PickFamily()
        {
            try { return new FontFamily("Arial"); }
            catch { return new FontFamily(System.Drawing.Text.GenericFontFamilies.SansSerif); }
        }

        /// <summary>
        /// Places the outlines inside a box of the given length (along dir) and width, centred at 'centre',
        /// reading along dir but never upside down.
        /// </summary>
        public List<List<Vec2>> Place(Vec2 centre, Vec2 dir, double maxLength, double maxHeight)
        {
            var result = new List<List<Vec2>>();
            if (Figures.Count == 0 || Width <= 0 || Height <= 0) return result;
            double s = Math.Min(maxLength / Width, maxHeight / Height);
            var d = dir.Normalized();
            if (d.X < -1e-9 || (Math.Abs(d.X) <= 1e-9 && d.Y < 0)) d = -d; // keep it readable
            var n = d.Perp;
            foreach (var f in Figures)
                result.Add(f.Select(p => centre + d * (p.X * s) + n * (p.Y * s)).ToList());
            return result;
        }
    }
}
