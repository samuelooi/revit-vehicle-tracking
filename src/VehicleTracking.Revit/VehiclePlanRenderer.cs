using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using VehicleTracking.Core;

namespace VehicleTracking.Revit
{
    /// <summary>Draws a dimensioned plan of a vehicle (front to the right) into a rectangle. Used by the Library window.</summary>
    public static class VehiclePlanRenderer
    {
        static readonly Color Ink = Color.FromArgb(38, 70, 83);
        static readonly Color Dim = Color.FromArgb(110, 120, 128);
        static readonly Color[] Fill = { Color.FromArgb(214, 236, 233), Color.FromArgb(232, 236, 240), Color.FromArgb(246, 226, 214) };
        static readonly Color Accent = Color.FromArgb(42, 157, 143);

        public static void Draw(Graphics g, Rectangle area, Vehicle v, Font font)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            List<Polyline2> lines;
            VehicleState s;
            try
            {
                v.Validate();
                s = Simulator.StraightPose(v);
                lines = Simulator.OutlineAt(v, s);
            }
            catch (Exception ex)
            {
                using (var b = new SolidBrush(Dim))
                    g.DrawString("Cannot draw this vehicle yet:\n" + ex.Message, font, b, area, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
                return;
            }

            var bodies = Enumerable.Range(0, v.Units.Count).Select(k => Simulator.BodyPolygon(v, k, s.Units[k])).ToList();
            var all = lines.SelectMany(l => l.Points).ToList();
            double minX = all.Min(p => p.X), maxX = all.Max(p => p.X), minY = all.Min(p => p.Y), maxY = all.Max(p => p.Y);

            float rowH = font.Height * 1.9f;
            float padTop = rowH * 1.3f, padBottom = rowH * v.Units.Count + 6, padLeft = 16, padRight = font.Height * 3.2f;
            double sx = (area.Width - padLeft - padRight) / Math.Max(0.1, maxX - minX);
            double sy = (area.Height - padTop - padBottom) / Math.Max(0.1, maxY - minY);
            double sc = Math.Max(1, Math.Min(sx, sy));
            float ox = (float)(area.Left + padLeft + ((area.Width - padLeft - padRight) - (maxX - minX) * sc) / 2);
            float oy = (float)(area.Top + padTop + ((area.Height - padTop - padBottom) - (maxY - minY) * sc) / 2);
            PointF P(Vec2 p) => new PointF(ox + (float)((p.X - minX) * sc), oy + (float)((maxY - p.Y) * sc));

            // ground line under the vehicle body is not useful in plan; draw bodies, wheels, axles
            for (int k = 0; k < bodies.Count; k++)
            {
                var pts = bodies[k].Select(P).ToArray();
                using (var b = new SolidBrush(Fill[Math.Min(k, Fill.Length - 1)])) g.FillPolygon(b, pts);
            }
            using (var axle = new Pen(Dim, 1f) { DashStyle = DashStyle.Dash })
            using (var outline = new Pen(Ink, 1.6f))
            using (var wheel = new SolidBrush(Ink))
            using (var arrow = new Pen(Accent, 2f))
            {
                foreach (var l in lines)
                {
                    var pts = l.Points.Select(P).ToArray();
                    switch (l.Tag)
                    {
                        case "Body": g.DrawPolygon(outline, pts); break;
                        case "Wheel": g.FillPolygon(wheel, pts); break;
                        case "Arrow": g.DrawLines(arrow, pts); break;
                        default: if (pts.Length > 1) g.DrawLines(axle, pts); break;
                    }
                }
                // hitch points
                for (int k = 1; k < v.Units.Count; k++)
                {
                    var h = P(s.Units[k].Front);
                    g.FillEllipse(Brushes.White, h.X - 4, h.Y - 4, 8, 8);
                    g.DrawEllipse(outline, h.X - 4, h.Y - 4, 8, 8);
                }
            }

            using (var dimPen = new Pen(Dim, 1f))
            using (var text = new SolidBrush(Ink))
            {
                double bodyMinX = bodies.Min(b => b.Min(p => p.X)), bodyMaxX = bodies.Max(b => b.Max(p => p.X));
                double bodyMaxY = bodies.Max(b => b.Max(p => p.Y)), bodyMinY = bodies.Min(b => b.Min(p => p.Y));

                // overall length, above
                float yTop = P(new Vec2(0, bodyMaxY)).Y - rowH * 0.7f;
                DimH(g, dimPen, text, font, P(new Vec2(bodyMinX, 0)).X, P(new Vec2(bodyMaxX, 0)).X, yTop,
                    $"Overall length {(bodyMaxX - bodyMinX):0.00} m", bold: true);

                // width, at the front
                float xR = P(new Vec2(bodyMaxX, 0)).X + font.Height * 0.9f;
                double w0 = v.Units.Max(u => u.BodyWidth) / 1000.0;
                DimV(g, dimPen, text, font, xR, P(new Vec2(0, bodyMaxY)).Y, P(new Vec2(0, bodyMinY)).Y, $"{w0:0.00}");

                // per unit: front overhang | wheelbase | rear overhang
                float y = P(new Vec2(0, bodyMinY)).Y + rowH * 0.75f;
                for (int k = 0; k < v.Units.Count; k++)
                {
                    var u = v.Units[k];
                    var us = s.Units[k];
                    double xf = us.Front.X + u.FrontOverhang / 1000.0, xa = us.Front.X, xb = us.Rear.X, xr = us.Rear.X - u.RearOverhang / 1000.0;
                    string refName = k == 0 ? "front axle" : "hitch";
                    if (u.FrontOverhang > 1) DimH(g, dimPen, text, font, P(new Vec2(xa, 0)).X, P(new Vec2(xf, 0)).X, y, $"{u.FrontOverhang / 1000:0.00}", tip: $"front overhang (from {refName})");
                    DimH(g, dimPen, text, font, P(new Vec2(xb, 0)).X, P(new Vec2(xa, 0)).X, y, $"{(k == 0 ? "WB" : u.Name)} {u.Wheelbase / 1000:0.00}");
                    if (u.RearOverhang > 1) DimH(g, dimPen, text, font, P(new Vec2(xr, 0)).X, P(new Vec2(xb, 0)).X, y, $"{u.RearOverhang / 1000:0.00}");
                    y += rowH;
                }
            }
        }

        static void DimH(Graphics g, Pen pen, Brush text, Font font, float x1, float x2, float y, string label, bool bold = false, string tip = null)
        {
            if (x2 < x1) { var t = x1; x1 = x2; x2 = t; }
            if (x2 - x1 < 2) return;
            g.DrawLine(pen, x1, y, x2, y);
            foreach (var x in new[] { x1, x2 })
            {
                g.DrawLine(pen, x - 3, y + 3, x + 3, y - 3);          // architectural tick
                g.DrawLine(pen, x, y - 5, x, y + 5);
            }
            using (var f = bold ? new Font(font, FontStyle.Bold) : null)
            {
                var ff = f ?? font;
                var size = g.MeasureString(label, ff);
                if (size.Width > x2 - x1 - 4 && !bold) { label = label.Split(' ').Last(); size = g.MeasureString(label, ff); }
                g.DrawString(label, ff, text, (x1 + x2) / 2 - size.Width / 2, y - size.Height - 1);
            }
        }

        static void DimV(Graphics g, Pen pen, Brush text, Font font, float x, float y1, float y2, string label)
        {
            if (y2 < y1) { var t = y1; y1 = y2; y2 = t; }
            g.DrawLine(pen, x, y1, x, y2);
            foreach (var y in new[] { y1, y2 })
            {
                g.DrawLine(pen, x - 3, y + 3, x + 3, y - 3);
                g.DrawLine(pen, x - 5, y, x + 5, y);
            }
            var size = g.MeasureString(label, font);
            g.DrawString(label, font, text, x + 4, (y1 + y2) / 2 - size.Height / 2);
        }
    }
}
