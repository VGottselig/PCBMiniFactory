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
            public IReadOnlyList<Polygon> Areas = Array.Empty<Polygon>();
            public Color Color;
            public float WidthMm;
            public bool Movable;
            public bool Toolpath;
        }

        /// <summary>Eine Bewegung für die Wiedergabe: mit Werkzeug (Laser an, Spindel im Material) oder Leerfahrt.</summary>
        public readonly record struct PlaybackMove(Point2D From, Point2D To, bool Working);

        private IReadOnlyList<PlaybackMove> _playback;
        private int _playbackPosition;
        private Color _playbackColor;
        private float _playbackWidth;

        /// <summary>Bewegungen zum Abspielen. Solange die Position vor dem Ende liegt, werden die Bahnen blass gezeigt.</summary>
        public void SetPlayback(IReadOnlyList<PlaybackMove> moves, Color color, float widthMm)
        {
            _playback = moves;
            _playbackColor = color;
            _playbackWidth = widthMm;
            _playbackPosition = moves?.Count ?? 0;
            Invalidate();
        }

        /// <summary>Wie viele Bewegungen schon ausgeführt gezeigt werden.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int PlaybackPosition
        {
            get => _playbackPosition;
            set { _playbackPosition = Math.Clamp(value, 0, _playback?.Count ?? 0); Invalidate(); }
        }

        private bool PlaybackActive => _playback != null && _playbackPosition < _playback.Count;

        private Bounds2D _movableBounds = Bounds2D.Empty;
        private Point2D? _moveStart;
        private double _moveX;
        private double _moveY;

        /// <summary>
        /// Die Platine wurde gezogen und abgelegt; Wert ist die Verschiebung in mm. Die verschiebbaren Ebenen bleiben
        /// verschoben gezeichnet, bis <see cref="ClearLayers"/> sie mit den neu berechneten Daten ersetzt.
        /// </summary>
        public event EventHandler<Point2D> BoardMoved;

        /// <summary>Bereich, an dem die Platine gegriffen werden kann. Leer: Ziehen verschiebt nur die Ansicht.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Bounds2D MovableBounds
        {
            get => _movableBounds;
            set { _movableBounds = value; Invalidate(); }
        }

        /// <summary>Maus beim Zeichnen: Position in mm, gedrückte Umschalttasten und wie viele mm ein Pixel ist.</summary>
        public sealed class EditMouseEventArgs : EventArgs
        {
            public EditMouseEventArgs(Point2D position, Keys modifiers, double millimetersPerPixel)
            {
                Position = position;
                Modifiers = modifiers;
                MillimetersPerPixel = millimetersPerPixel;
            }

            public Point2D Position { get; }
            public Keys Modifiers { get; }
            public double MillimetersPerPixel { get; }
        }

        /// <summary>
        /// Zeichenmodus: Die linke Maustaste meldet <see cref="EditDown"/>, <see cref="EditDrag"/> und <see cref="EditUp"/>,
        /// statt das Motiv zu verschieben. Ziehen mit der rechten oder mittleren Taste verschiebt die Ansicht.
        /// </summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool EditMode
        {
            get => _editMode;
            set { if (_editMode == value) return; _editMode = value; _editing = false; Cursor = value ? Cursors.Cross : Cursors.Default; Invalidate(); }
        }

        public event EventHandler<EditMouseEventArgs> EditDown;

        /// <summary>Linksklick ohne Ziehen, wenn weder gezeichnet noch das Motiv verschoben wird.</summary>
        public event EventHandler<EditMouseEventArgs> Clicked;

        public event EventHandler<EditMouseEventArgs> EditDrag;
        public event EventHandler<EditMouseEventArgs> EditUp;

        /// <summary>Im Zeichenmodus: Die Maus bewegt sich ohne gedrückte Taste.</summary>
        public event EventHandler<EditMouseEventArgs> EditHover;

        private static readonly Color LimitColor = Color.FromArgb(255, 150, 40);
        private Bounds2D? _limits;

        /// <summary>Erlaubter Bereich in mm: Außerhalb wird abgedunkelt. null: keine Grenze. Bleibt bei <see cref="ClearLayers"/>.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Bounds2D? Limits
        {
            get => _limits;
            set { if (_limits == value) return; _limits = value; Invalidate(); }
        }

        private void DrawLimits(Graphics g)
        {
            if (_limits is not Bounds2D b) return;
            PointF a = ToScreen(new Point2D(b.MinX, b.MaxY)), c = ToScreen(new Point2D(b.MaxX, b.MinY));
            // Stark vergrößert lägen die Ecken weit außerhalb dessen, was GDI+ zeichnen kann.
            float x0 = Math.Clamp(a.X, -10, Width + 10), y0 = Math.Clamp(a.Y, -10, Height + 10);
            float x1 = Math.Clamp(c.X, -10, Width + 10), y1 = Math.Clamp(c.Y, -10, Height + 10);
            var inside = new RectangleF(x0, y0, x1 - x0, y1 - y0);
            using (var outside = new Region(ClientRectangle))
            using (var shade = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
            using (var pen = new Pen(LimitColor, 2f))
            {
                outside.Exclude(inside);
                g.FillRegion(shade, outside);
                g.DrawRectangle(pen, inside.X, inside.Y, inside.Width, inside.Height);
            }
        }

        private bool _editMode;
        private bool _editing;
        private IReadOnlyList<Polyline> _overlayLines = Array.Empty<Polyline>();
        private IReadOnlyList<Polygon> _overlayAreas = Array.Empty<Polygon>();
        private Color _overlayColor;

        /// <summary>Wird über allem gezeichnet, z. B. die Form beim Aufziehen oder die Auswahl. Bleibt bei <see cref="ClearLayers"/>.</summary>
        public void SetOverlay(IReadOnlyList<Polyline> lines, IReadOnlyList<Polygon> areas, Color color)
        {
            _overlayLines = lines ?? Array.Empty<Polyline>();
            _overlayAreas = areas ?? Array.Empty<Polygon>();
            _overlayColor = color;
            Invalidate();
        }

        private static readonly Color HeadColor = Color.FromArgb(255, 176, 32);
        private Point2D? _head;

        /// <summary>Wo der Kopf der Maschine gerade steht, in mm. null: nicht bekannt. Bleibt bei <see cref="ClearLayers"/>.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public Point2D? HeadPosition
        {
            get => _head;
            set { if (_head == value) return; _head = value; Invalidate(); }
        }

        private readonly List<(Bitmap Image, Bounds2D Bounds)> _backgrounds = new List<(Bitmap, Bounds2D)>();

        /// <summary>Bild unter allem anderen, z. B. ein Foto des Betts. Bleibt bei <see cref="ClearLayers"/>; null nimmt es weg.</summary>
        /// <param name="bounds">Wo das Bild liegt, in mm.</param>
        public void SetBackground(Bitmap image, Bounds2D bounds)
        {
            _backgrounds.Clear();
            if (image != null) _backgrounds.Add((image, bounds));
            Invalidate();
        }

        /// <summary>Legt ein weiteres Bild über die bisherigen Hintergründe, z. B. eine Nahaufnahme.</summary>
        public void AddBackground(Bitmap image, Bounds2D bounds)
        {
            _backgrounds.Add((image, bounds));
            Invalidate();
        }

        /// <summary>Zeichnet nur den sichtbaren Ausschnitt; das ganze Bild wäre stark vergrößert viel zu langsam.</summary>
        private void DrawBackground(Graphics g)
        {
            if (_backgrounds.Count == 0) return;
            foreach (var (image, bounds) in _backgrounds) DrawBackground(g, image, bounds);
            if (_backgroundBrightness >= 1) return;
            using (var veil = new SolidBrush(Color.FromArgb((int)Math.Round(255 * (1 - _backgroundBrightness)), BackColor)))
                g.FillRectangle(veil, ClientRectangle);
        }

        private double _backgroundBrightness = 1;

        /// <summary>0 bis 1. Kleiner als 1 dunkelt die Hintergrundbilder ab, damit Bahnen auf hellem Material sichtbar bleiben.</summary>
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public double BackgroundBrightness
        {
            get => _backgroundBrightness;
            set { _backgroundBrightness = Math.Clamp(value, 0, 1); Invalidate(); }
        }

        private void DrawBackground(Graphics g, Bitmap image, Bounds2D b)
        {
            Point2D min = ToWorld(new Point(0, Height)), max = ToWorld(new Point(Width, 0));
            double x0 = Math.Max(min.X, b.MinX), x1 = Math.Min(max.X, b.MaxX), y0 = Math.Max(min.Y, b.MinY), y1 = Math.Min(max.Y, b.MaxY);
            if (x0 >= x1 || y0 >= y1) return;
            double sx = image.Width / b.Width, sy = image.Height / b.Height;
            PointF a = ToScreen(new Point2D(x0, y1)), c = ToScreen(new Point2D(x1, y0));
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(image, new RectangleF(a.X, a.Y, c.X - a.X, c.Y - a.Y),
                new RectangleF((float)((x0 - b.MinX) * sx), (float)((b.MaxY - y1) * sy), (float)((x1 - x0) * sx), (float)((y1 - y0) * sy)), GraphicsUnit.Pixel);
            g.PixelOffsetMode = PixelOffsetMode.Default;
        }

        /// <summary>Fadenkreuz am Kopf; außerhalb der Ansicht ein Punkt am Rand in seiner Richtung.</summary>
        private void DrawHead(Graphics g)
        {
            if (_head is not Point2D head) return;
            PointF at = ToScreen(head);
            var visible = new PointF(Math.Clamp(at.X, 8, Math.Max(8, Width - 8)), Math.Clamp(at.Y, 8, Math.Max(8, Height - 8)));
            using (var pen = new Pen(HeadColor, 2f))
            using (var fill = new SolidBrush(HeadColor))
            {
                if (visible != at)
                {
                    g.FillEllipse(fill, visible.X - 6, visible.Y - 6, 12, 12);
                    return;
                }
                g.DrawEllipse(pen, at.X - 8, at.Y - 8, 16, 16);
                g.DrawLine(pen, at.X - 14, at.Y, at.X + 14, at.Y);
                g.DrawLine(pen, at.X, at.Y - 14, at.X, at.Y + 14);
            }
        }

        private EditMouseEventArgs EditArgs(Point location) => new EditMouseEventArgs(ToWorld(location), ModifierKeys, 1.0 / _scale);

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
            MouseDown += OnDown;
            MouseUp += OnUp;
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
            _moveX = _moveY = 0;
            _movableBounds = Bounds2D.Empty;
            _playback = null;
            Invalidate();
        }

        /// <summary>Eintrag der Legende oben links.</summary>
        public void AddLegend(string text, Color color)
        {
            _legend.Add((text, color));
            Invalidate();
        }

        /// <summary>Fügt Linienzüge hinzu. Eine Breite in mm zeigt die Linie in echter Breite, 0 als feine Linie.</summary>
        /// <param name="movable">Gehört zur Platine und wandert beim Ziehen mit.</param>
        /// <param name="toolpath">Werkzeugbahnen: beim Abspielen blass.</param>
        public void AddPolylines(IReadOnlyList<Polyline> polyLines, Color color, float widthMm = 0, bool movable = false, bool toolpath = false)
        {
            _layers.Add(new Layer { Lines = polyLines ?? Array.Empty<Polyline>(), Color = color, WidthMm = widthMm, Movable = movable, Toolpath = toolpath });
            Invalidate();
        }

        /// <summary>Fügt gefüllte Flächen hinzu. Löcher entstehen dort, wo sich eine gerade Zahl von Polygonen überdeckt.</summary>
        /// <param name="movable">Gehört zum Motiv und wandert beim Ziehen mit.</param>
        public void AddAreas(IReadOnlyList<Polygon> polygons, Color color, bool movable = false)
        {
            _layers.Add(new Layer { Areas = polygons ?? Array.Empty<Polygon>(), Color = color, Movable = movable });
            Invalidate();
        }

        public void AddHoles(IReadOnlyList<Drill> holes, Color color, bool movable = false, bool toolpath = false)
        {
            _layers.Add(new Layer { Holes = holes ?? Array.Empty<Drill>(), Color = color, Movable = movable, Toolpath = toolpath });
            Invalidate();
        }

        private bool OverBoard(Point2D p) =>
            !_movableBounds.IsEmpty && p.X >= _movableBounds.MinX + _moveX && p.X <= _movableBounds.MaxX + _moveX
            && p.Y >= _movableBounds.MinY + _moveY && p.Y <= _movableBounds.MaxY + _moveY;

        private void OnDown(object sender, MouseEventArgs e)
        {
            Focus();
            Point2D world = ToWorld(e.Location);
            if (_editMode && e.Button == MouseButtons.Left)
            {
                _editing = true;
                EditDown?.Invoke(this, EditArgs(e.Location));
                return;
            }
            if (!_editMode && e.Button == MouseButtons.Left && OverBoard(world))
            {
                // Platine greifen; die bisherige Verschiebung bleibt der Ausgangspunkt.
                _moveStart = new Point2D(world.X - _moveX, world.Y - _moveY);
                Cursor = Cursors.SizeAll;
                return;
            }
            _dragStart = e.Location;
            _dragCenterX = _centerX;
            _dragCenterY = _centerY;
            Cursor = Cursors.SizeAll;
        }

        private void OnUp(object sender, MouseEventArgs e)
        {
            if (_editing && e.Button == MouseButtons.Left)
            {
                _editing = false;
                EditUp?.Invoke(this, EditArgs(e.Location));
                return;
            }
            if (_moveStart != null)
            {
                _moveStart = null;
                Cursor = Cursors.Default;
                if (Math.Abs(_moveX) > 1e-6 || Math.Abs(_moveY) > 1e-6)
                    BoardMoved?.Invoke(this, new Point2D(_moveX, _moveY));
                return;
            }
            if (_dragStart is Point start && e.Button == MouseButtons.Left && Math.Abs(e.X - start.X) < 4 && Math.Abs(e.Y - start.Y) < 4)
                Clicked?.Invoke(this, EditArgs(e.Location));
            _dragStart = null;
            Cursor = _editMode ? Cursors.Cross : Cursors.Default;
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
            _mouse = ToWorld(e.Location);
            if (_editing)
            {
                EditDrag?.Invoke(this, EditArgs(e.Location));
            }
            else if (_moveStart is Point2D grab)
            {
                // Auf 0,1 mm gerastert, damit die Werte im Formular glatt bleiben.
                _moveX = Math.Round(_mouse.X - grab.X, 1);
                _moveY = Math.Round(_mouse.Y - grab.Y, 1);
            }
            else if (_dragStart is Point start)
            {
                _centerX = _dragCenterX - (e.X - start.X) / _scale;
                _centerY = _dragCenterY + (e.Y - start.Y) / _scale;
            }
            else if (!_editMode)
            {
                Cursor = OverBoard(_mouse) ? Cursors.Hand : Cursors.Default;
            }
            else
            {
                EditHover?.Invoke(this, EditArgs(e.Location));
            }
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
            DrawBackground(g);
            DrawGrid(g);

            foreach (var layer in _layers)
            {
                if (layer.Areas.Count > 0)
                    DrawAreas(g, layer);
                float width = layer.WidthMm > 0 ? Math.Max(1f, layer.WidthMm * _scale) : 1f;
                var color = PlaybackActive && layer.Toolpath ? Color.FromArgb(45, layer.Color) : layer.Color;
                using (var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    foreach (var line in layer.Lines)
                    {
                        if (line.Points.Count < 2) continue;
                        var points = new PointF[line.Points.Count];
                        for (int i = 0; i < points.Length; i++) points[i] = layer.Movable ? ToScreen(Moved(line.Points[i])) : ToScreen(line.Points[i]);
                        g.DrawLines(pen, points);
                    }
                }
                if (layer.Holes.Count > 0)
                    DrawHoles(g, layer);
            }

            if (PlaybackActive)
                DrawPlayback(g);

            DrawLimits(g);
            DrawOverlay(g);
            DrawHead(g);

            if (!_movableBounds.IsEmpty)
                DrawGrabArea(g);

            if (_layers.Count == 0 && EmptyText.Length > 0 && _backgrounds.Count == 0)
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

        private void DrawOverlay(Graphics g)
        {
            if (_overlayAreas.Count > 0)
            {
                using (var path = new GraphicsPath(FillMode.Alternate))
                using (var brush = new SolidBrush(Color.FromArgb(90, _overlayColor)))
                {
                    foreach (var polygon in _overlayAreas)
                        if (polygon.Points.Count >= 3) path.AddPolygon(polygon.Points.Select(ToScreen).ToArray());
                    g.FillPath(brush, path);
                }
            }
            using (var shadow = new Pen(Color.FromArgb(130, 0, 0, 0), 3.5f))
            using (var pen = new Pen(_overlayColor, 1.5f) { DashStyle = DashStyle.Dash })
            {
                // Dunkler Saum, damit die Linien auch auf einem hellen Foto zu sehen sind.
                if (_backgrounds.Count > 0)
                    foreach (var line in _overlayLines)
                        if (line.Points.Count >= 2) g.DrawLines(shadow, line.Points.Select(ToScreen).ToArray());
                foreach (var line in _overlayLines)
                    if (line.Points.Count >= 2) g.DrawLines(pen, line.Points.Select(ToScreen).ToArray());
            }
        }

        private Point2D Moved(Point2D p) => new Point2D(p.X + _moveX, p.Y + _moveY);

        /// <summary>Bisher gefahrene Bewegungen: mit Werkzeug in echter Breite, Leerfahrten gestrichelt, dazu die Werkzeugposition.</summary>
        private void DrawPlayback(Graphics g)
        {
            float width = _playbackWidth > 0 ? Math.Max(1f, _playbackWidth * _scale) : 2f;
            using (var work = new Pen(_playbackColor, width) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var travel = new Pen(Color.FromArgb(150, 160, 170, 185), 1f) { DashStyle = DashStyle.Dash })
            {
                for (int i = 0; i < _playbackPosition; i++)
                {
                    var m = _playback[i];
                    PointF a = ToScreen(Moved(m.From)), b = ToScreen(Moved(m.To));
                    if (m.Working) g.DrawLine(work, a, b);
                    else g.DrawLine(travel, a, b);
                }
            }
            if (_playbackPosition > 0)
            {
                var last = _playback[_playbackPosition - 1];
                PointF p = ToScreen(Moved(last.To));
                float r = Math.Max(5f, width / 2 + 3);
                using (var marker = new Pen(last.Working ? Color.FromArgb(255, 80, 80) : Color.FromArgb(230, 230, 230), 2f))
                {
                    g.DrawEllipse(marker, p.X - r, p.Y - r, 2 * r, 2 * r);
                    g.DrawLine(marker, p.X - r - 4, p.Y, p.X + r + 4, p.Y);
                    g.DrawLine(marker, p.X, p.Y - r - 4, p.X, p.Y + r + 4);
                }
            }
        }

        /// <summary>Gestrichelter Rahmen um die Platine: Hier kann sie gegriffen werden.</summary>
        private void DrawGrabArea(Graphics g)
        {
            PointF a = ToScreen(Moved(new Point2D(_movableBounds.MinX, _movableBounds.MaxY)));
            PointF b = ToScreen(Moved(new Point2D(_movableBounds.MaxX, _movableBounds.MinY)));
            using (var pen = new Pen(Color.FromArgb(_moveStart != null ? 230 : 120, 120, 170, 255), 1f) { DashStyle = DashStyle.Dash })
                g.DrawRectangle(pen, a.X, a.Y, b.X - a.X, b.Y - a.Y);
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

        private void DrawAreas(Graphics g, Layer layer)
        {
            using (var path = new GraphicsPath(FillMode.Alternate))
            using (var brush = new SolidBrush(layer.Color))
            {
                foreach (var polygon in layer.Areas)
                {
                    if (polygon.Points.Count < 3) continue;
                    path.AddPolygon(polygon.Points.Select(p => ToScreen(layer.Movable ? Moved(p) : p)).ToArray());
                }
                g.FillPath(brush, path);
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
                    PointF c = ToScreen(layer.Movable ? Moved(hole.Center) : hole.Center);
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
            using (var pen = new Pen(Color.FromArgb(_backgrounds.Count == 0 ? 255 : 90, 36, 39, 45)))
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
