using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using PCBMiniFactory.Core;

namespace GdiRender
{
    /// <summary>
    /// Zeigt Linienzüge und Bohrungen in Millimetern. Mausrad zoomt um den Mauszeiger, Ziehen verschiebt,
    /// Doppelklick passt die Ansicht wieder ein.
    /// </summary>
    public partial class GdiRenderControl : UserControl
    {
        private sealed class Layer
        {
            public IReadOnlyList<Polyline> Lines = Array.Empty<Polyline>();
            public IReadOnlyList<Drill> Holes = Array.Empty<Drill>();
            public Color Color;
            public float WidthMm;
        }

        private readonly List<Layer> _layers = new List<Layer>();
        private float _scale = 10;
        private double _centerX;
        private double _centerY;
        private Point? _dragStart;
        private double _dragCenterX;
        private double _dragCenterY;
        private Point2D _mouse;
        private Bounds2D _fitBounds = Bounds2D.Empty;

        public GdiRenderControl()
        {
            InitializeComponent();
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(24, 26, 30);
            MouseWheel += OnWheel;
            MouseMove += OnMove;
            MouseDown += (s, e) => { _dragStart = e.Location; _dragCenterX = _centerX; _dragCenterY = _centerY; Cursor = Cursors.SizeAll; };
            MouseUp += (s, e) => { _dragStart = null; Cursor = Cursors.Default; };
            DoubleClick += (s, e) => ZoomToFit();
        }

        private readonly List<(string Text, Color Color)> _legend = new List<(string, Color)>();

        /// <summary>Text, der angezeigt wird, solange nichts zu sehen ist.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public string EmptyText { get; set; } = "";

        public void ClearLayers()
        {
            _layers.Clear();
            _legend.Clear();
            Invalidate();
        }

        /// <summary>Eintrag der Legende oben links.</summary>
        public void AddLegend(string text, Color color)
        {
            _legend.Add((text, color));
            Invalidate();
        }

        /// <summary>Fügt Linienzüge hinzu. Eine Breite in mm zeigt die Linie in echter Breite, 0 als feine Linie.</summary>
        public void AddPolylines(IReadOnlyList<Polyline> polyLines, Color color, float widthMm = 0)
        {
            _layers.Add(new Layer { Lines = polyLines ?? Array.Empty<Polyline>(), Color = color, WidthMm = widthMm });
            Invalidate();
        }

        public void AddHoles(IReadOnlyList<Drill> holes, Color color)
        {
            _layers.Add(new Layer { Holes = holes ?? Array.Empty<Drill>(), Color = color });
            Invalidate();
        }

        /// <summary>Passt die Ansicht auf den Bereich ein und merkt ihn sich für den Doppelklick.</summary>
        public void ZoomToFit(Bounds2D bounds)
        {
            _fitBounds = bounds;
            ZoomToFit();
        }

        public void ZoomToFit()
        {
            if (_fitBounds.IsEmpty || Width < 10 || Height < 10) { Invalidate(); return; }
            double w = Math.Max(_fitBounds.Width, 1), h = Math.Max(_fitBounds.Height, 1);
            _scale = (float)Math.Min((Width - 60) / w, (Height - 60) / h);
            if (_scale <= 0) _scale = 1;
            _centerX = _fitBounds.Center.X;
            _centerY = _fitBounds.Center.Y;
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ZoomToFit();
        }

        private void OnWheel(object sender, MouseEventArgs e)
        {
            Point2D before = ToWorld(e.Location);
            _scale *= e.Delta > 0 ? 1.25f : 0.8f;
            _scale = Math.Clamp(_scale, 0.2f, 5000f);
            Point2D after = ToWorld(e.Location);
            _centerX += before.X - after.X;
            _centerY += before.Y - after.Y;
            Invalidate();
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            if (_dragStart is Point start)
            {
                _centerX = _dragCenterX - (e.X - start.X) / _scale;
                _centerY = _dragCenterY + (e.Y - start.Y) / _scale;
            }
            _mouse = ToWorld(e.Location);
            Invalidate();
        }

        private Point2D ToWorld(Point p) =>
            new Point2D(_centerX + (p.X - Width / 2.0) / _scale, _centerY - (p.Y - Height / 2.0) / _scale);

        private PointF ToScreen(Point2D p) =>
            new PointF((float)((p.X - _centerX) * _scale + Width / 2.0), (float)(Height / 2.0 - (p.Y - _centerY) * _scale));

        private void GdiRender_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            DrawGrid(g);

            foreach (var layer in _layers)
            {
                float width = layer.WidthMm > 0 ? Math.Max(1f, layer.WidthMm * _scale) : 1f;
                using (var pen = new Pen(layer.Color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    foreach (var line in layer.Lines)
                    {
                        if (line.Points.Count < 2) continue;
                        var points = new PointF[line.Points.Count];
                        for (int i = 0; i < points.Length; i++) points[i] = ToScreen(line.Points[i]);
                        g.DrawLines(pen, points);
                    }
                }
                if (layer.Holes.Count > 0)
                    DrawHoles(g, layer);
            }

            if (_layers.Count == 0 && EmptyText.Length > 0)
            {
                using (var font = new Font(Font.FontFamily, 13f))
                using (var brush = new SolidBrush(Color.FromArgb(150, 155, 165)))
                {
                    var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString(EmptyText, font, brush, ClientRectangle, format);
                }
            }
            else
            {
                DrawCoordinates(g);
                DrawLegend(g);
            }
        }

        private void DrawLegend(Graphics g)
        {
            if (_legend.Count == 0) return;
            float lineHeight = Font.Height + 6;
            float width = _legend.Max(l => g.MeasureString(l.Text, Font).Width) + 40;
            var box = new RectangleF(12, 12, width, _legend.Count * lineHeight + 10);
            using (var background = new SolidBrush(Color.FromArgb(215, 34, 38, 44)))
            using (var text = new SolidBrush(Color.FromArgb(214, 218, 224)))
            {
                g.FillRectangle(background, box);
                for (int i = 0; i < _legend.Count; i++)
                {
                    float y = box.Y + 5 + i * lineHeight;
                    using (var swatch = new SolidBrush(_legend[i].Color))
                        g.FillRectangle(swatch, box.X + 10, y + lineHeight / 2 - 3, 16, 4);
                    g.DrawString(_legend[i].Text, Font, text, box.X + 32, y + 2);
                }
            }
        }

        private void DrawHoles(Graphics g, Layer layer)
        {
            using (var pen = new Pen(layer.Color, 1.5f))
            using (var fill = new SolidBrush(Color.FromArgb(70, layer.Color)))
            {
                foreach (var hole in layer.Holes)
                {
                    // Ohne bekannten Durchmesser (Passlöcher) wird ein Kreis von 1,5 mm gezeigt.
                    double diameter = hole.Diameter > 0 ? hole.Diameter : 1.5;
                    float r = Math.Max(2f, (float)(diameter / 2 * _scale));
                    PointF c = ToScreen(hole.Center);
                    g.FillEllipse(fill, c.X - r, c.Y - r, 2 * r, 2 * r);
                    g.DrawEllipse(pen, c.X - r, c.Y - r, 2 * r, 2 * r);
                    if (hole.Diameter <= 0)
                    {
                        g.DrawLine(pen, c.X - r * 1.6f, c.Y, c.X + r * 1.6f, c.Y);
                        g.DrawLine(pen, c.X, c.Y - r * 1.6f, c.X, c.Y + r * 1.6f);
                    }
                }
            }
        }

        private void DrawGrid(Graphics g)
        {
            // Rasterweite passend zum Zoom: 1, 5, 10, 50 … mm, mindestens 25 Pixel.
            double step = 1;
            foreach (var candidate in new[] { 0.1, 0.5, 1, 5, 10, 50, 100, 500 })
            {
                step = candidate;
                if (candidate * _scale >= 25) break;
            }
            Point2D min = ToWorld(new Point(0, Height)), max = ToWorld(new Point(Width, 0));
            using (var pen = new Pen(Color.FromArgb(36, 39, 45)))
            {
                for (double x = Math.Floor(min.X / step) * step; x <= max.X; x += step)
                {
                    float sx = ToScreen(new Point2D(x, 0)).X;
                    g.DrawLine(pen, sx, 0, sx, Height);
                }
                for (double y = Math.Floor(min.Y / step) * step; y <= max.Y; y += step)
                {
                    float sy = ToScreen(new Point2D(0, y)).Y;
                    g.DrawLine(pen, 0, sy, Width, sy);
                }
            }
            PointF origin = ToScreen(new Point2D(0, 0));
            using (var xAxis = new Pen(Color.FromArgb(160, 200, 70, 70), 1.5f))
            using (var yAxis = new Pen(Color.FromArgb(160, 70, 180, 90), 1.5f))
            {
                g.DrawLine(xAxis, origin.X, origin.Y, Width, origin.Y);
                g.DrawLine(yAxis, origin.X, origin.Y, origin.X, 0);
            }
        }

        private void DrawCoordinates(Graphics g)
        {
            var de = CultureInfo.GetCultureInfo("de-DE");
            string text = "X " + _mouse.X.ToString("0.00", de) + "   Y " + _mouse.Y.ToString("0.00", de) + " mm";
            using (var brush = new SolidBrush(Color.FromArgb(150, 155, 165)))
            {
                SizeF size = g.MeasureString(text, Font);
                g.DrawString(text, Font, brush, Width - size.Width - 10, Height - size.Height - 8);
            }
        }

        private void GdiRender_Resize(object sender, EventArgs e)
        {
            Invalidate();
        }
    }
}
