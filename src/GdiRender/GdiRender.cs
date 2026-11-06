using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Data;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using PCBMiniFactory.Core;

namespace GdiRender
{
    
    class ColoredPolyLines
    {
        public IReadOnlyList<Polyline> PolyLines { get; set; }
        public Color Color { get; set; }
    }
    public partial class GdiRenderControl: UserControl
    {
        List<ColoredPolyLines> _coloredPolyLines;
        float _scale;
        private MouseEventArgs _mouseLocation;
        private float _mouseX;
        private float _mouseY;
        private float _centerX;
        private float _centerY;
        private MouseEventArgs _mouseDragStart;

        public GdiRenderControl()
        {
            InitializeComponent();
            _coloredPolyLines = new List<ColoredPolyLines>();
            MouseWheel += GdiRenderControl_MouseWheel;
            MouseMove += GdiRenderControl_MouseMove;
            MouseDown += GdiRenderControl_MouseDown;
            MouseUp += GdiRenderControl_MouseUp;
            KeyDown += GdiRenderControl_KeyDown;
            KeyUp += GdiRenderControl_KeyUp;
            Load += GdiRenderControl_Load;
            _scale = 10;
            
        }

        private void GdiRenderControl_KeyUp(object sender, KeyEventArgs e)
        {
            Refresh();
        }

        private void GdiRenderControl_KeyDown(object sender, KeyEventArgs e)
        {
            Refresh();
        }

        private void GdiRenderControl_Load(object sender, EventArgs e)
        {
            _centerX = Width / _scale * 0.5f;
            _centerY = Height / _scale * 0.5f;
        }

        private void GdiRenderControl_MouseUp(object sender, MouseEventArgs e)
        {
            if(_mouseDragStart != null)
            {
                _centerX -= GetDragDX();
                _centerY -= GetDragDY();
            }
            _mouseDragStart = null;
        }

        private float GetDragDX()
        {
            if (_mouseDragStart == null)
                return 0;
            return XFromPixels(_mouseLocation.X) - XFromPixels(_mouseDragStart.X);
        }

        private float GetDragDY()
        {
            if (_mouseDragStart == null)
                return 0;
            return YFromPixels(_mouseLocation.Y) - YFromPixels(_mouseDragStart.Y);
        }

        private void GdiRenderControl_MouseDown(object sender, MouseEventArgs e)
        {
            _mouseDragStart = e;
        }

        private void GdiRenderControl_MouseMove(object sender, MouseEventArgs e)
        {
            var g = CreateGraphics();
            _mouseLocation = e;
            _mouseX = XFromPixels(e.X);
            _mouseY = YFromPixels(e.Y);
            if (_mouseDragStart != null)
                Refresh();
            DrawMouseCoordinates(g);
        }

        private void DrawMouseCoordinates(Graphics g)
        {
            var rectW = 100;
            var rectH = 40;
            var infoX = Width - rectW;
            g.FillRectangle(Brushes.Black, infoX, 0, rectW, rectH);
            g.DrawString("X: " + _mouseX.ToString(), Font, Brushes.Gray, infoX, 0);
            g.DrawString("Y: " + _mouseY.ToString(), Font, Brushes.Gray, infoX, Font.Height);
        }

        private void GdiRenderControl_MouseWheel(object sender, MouseEventArgs e)
        {
            float step = 0.75f;
            if (e.Delta > 0)
                _scale /= step;
            else
                _scale *= step;
            _centerX = _mouseX - (e.X - Width / 2) / _scale;
            _centerY = _mouseY + (e.Y - Height / 2) / _scale;

            Refresh();
        }

        public void AddPolylines(IReadOnlyList<Polyline> polyLines, Color color)
        {
            _coloredPolyLines.Add(new ColoredPolyLines() { PolyLines = polyLines, Color = color });
        }

        private void GdiRender_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.ResetTransform();
            g.TranslateTransform(0, this.Height);
            g.ScaleTransform(1, -1);

            g.Clear(Color.Black);
            Point2D tmpPoint;
            DrawAxisAndMesh(g);
            foreach (var lines in _coloredPolyLines)
            {
                var pen = new Pen(lines.Color);
                int w = Convert.ToInt32(0.1 * _scale);
                if (w < 1) w = 1;
                if (ModifierKeys.HasFlag(Keys.Control))
                {
                    w = 1;
                }
                pen.Width = w;
                pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                foreach (var polyLine in lines.PolyLines)
                {

                    if (polyLine.Points.Count == 0) continue;
                    tmpPoint = polyLine.Points[0];
                    foreach (var v in polyLine.Points.Skip(1))
                    {
                        DrawLine(tmpPoint, v, g, pen);
                        tmpPoint = v;
                    }
                }
            }

            g.ResetTransform();
            DrawMouseCoordinates(g);
        }

        private void DrawAxisAndMesh(Graphics g)
        {
            
            double gittersize = 200;
            double gitterStep = 10;
            int br = 20;
            for(double x = gitterStep; x <= gittersize; x += gitterStep)
            {
                DrawLine(new Point2D(x, 0), new Point2D(x, gittersize), g,  new Pen(Color.FromArgb(br, br, br)));
            }

            for (double y = gitterStep; y <= gittersize; y += gitterStep)
            {
                DrawLine(new Point2D(0, y), new Point2D(gittersize, y), g, new Pen(Color.FromArgb(br, br, br)));
            }

            double max = 1E4;
            DrawLine(new Point2D(0, 0), new Point2D(max, 0), g, Pens.Red);
            DrawLine(new Point2D(0, 0), new Point2D(0, max), g, Pens.Green);
        }

        private void DrawLine(Point2D from, Point2D to, Graphics g, Pen pen)
        {
            g.DrawLine(pen, XToPixels(from), YToPixels(from), XToPixels(to), YToPixels(to));
        }

        private float XFromPixels(int xPixel)
        {
            return _centerX + (xPixel - Width / 2) / _scale;
        }

        private float YFromPixels(int yPixel)
        {
            return  _centerY - (yPixel - Height / 2) / _scale;
        }


        private float YToPixels(Point2D from)
        {
            var y =  _scale * ((float)from.Y - _centerY) + Height / 2;
            if (_mouseDragStart != null)
                y -= _mouseLocation.Y - _mouseDragStart.Y;
            return y;
        }

        private float XToPixels(Point2D from)
        {
            var x = _scale * ((float)from.X - _centerX) + Width / 2;
            if (_mouseDragStart != null)
                x += _mouseLocation.X - _mouseDragStart.X;
            return x;
        }

        private void GdiRender_Resize(object sender, EventArgs e)
        {
            Refresh();
        }
    }
}

