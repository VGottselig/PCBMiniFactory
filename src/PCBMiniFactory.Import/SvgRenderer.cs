using Svg;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace PCBMiniFactory.Import
{
    public static partial class SvgImporter
    {
        private sealed class SvgRenderer : ISvgRenderer
        {
            private readonly Stack<ISvgBoundable> _boundables = new Stack<ISvgBoundable>();

            private Region _clip;
            private Matrix _transform;
            // Fester Schritt von SVG-Einheiten nach mm mit Y nach oben. Getrennt von _transform, weil die Svg-Bibliothek diese waehrend des Zeichnens setzt.
            private readonly Matrix _svgToMm;
            private SmoothingMode _smoothingMode;
            private List<List<PointF>> _pathList;
            public List<List<PointF>> PathList => _pathList;
            public void SetBoundable(ISvgBoundable boundable)
            {
                _boundables.Push(boundable);
            }
            public ISvgBoundable GetBoundable()
            {
                return _boundables.Peek();
            }
            public ISvgBoundable PopBoundable()
            {
                return _boundables.Pop();
            }

            public float DpiY
            {
                get { return 96; }
            }

            public void DrawImage(Image image, RectangleF destRect, RectangleF srcRect, GraphicsUnit graphicsUnit)
            {
            }
            public void DrawImage(Image image, RectangleF destRect, RectangleF srcRect, GraphicsUnit graphicsUnit, float opacity)
            {
            }

            public void DrawImageUnscaled(Image image, Point location)
            {
            }
            /// <summary>Alle Füllungen und Linien mit Farbe, für <see cref="SvgImporter.Load"/>.</summary>
            public List<PCBMiniFactory.Core.DrawingPath> Paths { get; } = new List<PCBMiniFactory.Core.DrawingPath>();

            // Linien (stroke) gehen nur in Paths ein; PathList enthält wie bisher nur Füllflächen.
            public void DrawPath(Pen pen, GraphicsPath path)
            {
                if (path.PointCount == 0 || pen.Width <= 0) return;
                string color = ColorOf(pen.Brush);
                if (color == null) return;
                var lines = Subpaths(path, closeOnly: false);
                if (lines.Count > 0) Paths.Add(new PCBMiniFactory.Core.DrawingPath(false, color, lines));
            }

            public void FillPath(Brush brush, GraphicsPath path)
            {
                string color = ColorOf(brush);
                if (color == null) return;
                if (path.PointCount == 0) return;
                var lines = Subpaths(path, closeOnly: true);
                if (lines.Count > 0) Paths.Add(new PCBMiniFactory.Core.DrawingPath(true, color, lines, path.FillMode == FillMode.Alternate));

                var pathTransformed = Flattened(path);
                var tmpList = new List<PointF>();
                for(int i = 0; i < pathTransformed.PointCount; i++)
                {
                    var p = pathTransformed.PathPoints[i];
                    var pointtype = (PathPointType)pathTransformed.PathTypes[i];
                    if (pointtype == PathPointType.Start) tmpList = new List<PointF>() { p };
                    if (pointtype.HasFlag(PathPointType.Line)) tmpList.Add(p);
                    if (pointtype.HasFlag(PathPointType.CloseSubpath))
                    {
                        var first = tmpList.First();
                        if(first.X != p.X || first.Y != p.Y)
                        {
                            tmpList.Add(first);
                        }
                        _pathList.Add(tmpList);
                        tmpList = new List<PointF>();
                    }
                }
            }

            /// <summary>Farbe als „#RRGGBB“, null bei unsichtbar. Verläufe und Muster zählen als schwarz.</summary>
            private static string ColorOf(Brush brush)
            {
                if (brush is SolidBrush solid)
                {
                    if (solid.Color.A == 0) return null;
                    return "#" + solid.Color.R.ToString("X2") + solid.Color.G.ToString("X2") + solid.Color.B.ToString("X2");
                }
                return brush == null ? null : "#000000";
            }

            private GraphicsPath Flattened(GraphicsPath path)
            {
                var transformed = (GraphicsPath)path.Clone();
                transformed.Transform(_transform);
                transformed.Transform(_svgToMm);
                transformed.Flatten(new Matrix(), 0.01f);
                return transformed;
            }

            /// <summary>Teilpfade in mm. Geschlossene enden auf ihrem Anfangspunkt; bei Füllungen ist jeder Teilpfad geschlossen.</summary>
            private List<PCBMiniFactory.Core.Polyline> Subpaths(GraphicsPath path, bool closeOnly)
            {
                var result = new List<PCBMiniFactory.Core.Polyline>();
                using var flat = Flattened(path);
                var points = flat.PathPoints;
                var types = flat.PathTypes;
                var current = new List<PCBMiniFactory.Core.Point2D>();
                void Finish(bool close)
                {
                    if (close && current.Count > 2 && current[0] != current[^1]) current.Add(current[0]);
                    if (current.Count >= 2) result.Add(new PCBMiniFactory.Core.Polyline(current));
                    current = new List<PCBMiniFactory.Core.Point2D>();
                }
                for (int i = 0; i < points.Length; i++)
                {
                    var type = (PathPointType)types[i];
                    if ((type & PathPointType.PathTypeMask) == PathPointType.Start && current.Count > 0) Finish(closeOnly);
                    var p = new PCBMiniFactory.Core.Point2D(points[i].X, points[i].Y);
                    if (current.Count == 0 || current[^1] != p) current.Add(p);
                    if (type.HasFlag(PathPointType.CloseSubpath)) Finish(true);
                }
                if (current.Count > 0) Finish(closeOnly);
                return result;
            }

            public Region GetClip()
            {
                return _clip;
            }
            public void RotateTransform(float fAngle, MatrixOrder order = MatrixOrder.Append)
            {
                _transform.Rotate(fAngle, order);
            }
            public void ScaleTransform(float sx, float sy, MatrixOrder order = MatrixOrder.Append)
            {
                _transform.Scale(sx, sy, order);
            }
            public void SetClip(Region region, CombineMode combineMode = CombineMode.Replace)
            {
                switch (combineMode)
                {
                    case CombineMode.Intersect:
                        _clip.Intersect(region);
                        break;
                    case CombineMode.Complement:
                        _clip.Complement(region);
                        break;
                    case CombineMode.Exclude:
                        _clip.Exclude(region);
                        break;
                    case CombineMode.Union:
                        _clip.Union(region);
                        break;
                    case CombineMode.Xor:
                        _clip.Xor(region);
                        break;
                    default:
                        if (_clip != null && _clip != region)
                            _clip.Dispose();
                        _clip = region;
                        break;
                }
            }
            public void TranslateTransform(float dx, float dy, MatrixOrder order = MatrixOrder.Append)
            {
                _transform.Translate(dx, dy, order);
            }

            public SmoothingMode SmoothingMode
            {
                get { return _smoothingMode; }
                set { _smoothingMode = value; }
            }

            public Matrix Transform
            {
                get { return _transform.Clone(); }
                set { _transform = value.Clone(); }
            }

            public void Dispose()
            {
                if (_clip != null)
                    _clip.Dispose();
                if (_transform != null)
                    _transform.Dispose();
                _svgToMm.Dispose();
            }

            public SvgRenderer(string path)
            {

                _pathList = new List<List<PointF>>();
                _smoothingMode = SmoothingMode.Default;
                _clip = new Region(new Rectangle(0, 0, 1, 1));
                var doc = SvgDocument.Open(path);
                float scale =  (float)25.4 / doc.Ppi;
                _transform = new Matrix();
                _svgToMm = new Matrix();
                _svgToMm.Scale(scale, -scale);
                // Höhe in Pixeln, auch wenn die Datei sie in mm oder cm angibt; Height selbst wäre nur die Zahl ohne Einheit.
                _svgToMm.Translate(0, -doc.GetDimensions().Height);
                doc.Draw(this);

            }
        }

    }
}



