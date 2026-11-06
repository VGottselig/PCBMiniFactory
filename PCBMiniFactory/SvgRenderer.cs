using ClipperLib;
using Svg;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;

namespace PCBMiniFactory
{
    using Polygons = List<List<IntPoint>>;
    public partial class SvgToPolygonsConverter
    {
        public class SvgRenderer : ISvgRenderer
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
            // Konturen (stroke) werden bewusst nicht uebernommen, nur Fuellflaechen.
            public void DrawPath(Pen pen, GraphicsPath path)
            {
            }
            public void FillPath(Brush brush, GraphicsPath path)
            {
                if(brush is SolidBrush)
                {
                    if (((SolidBrush)brush).Color == Color.Transparent) return;
                }
                //if (brush.Color == Color.Transparent) return;
                if (path.PointCount == 0) return;
                var pathTransformed = (GraphicsPath)path.Clone();
                pathTransformed.Transform(_transform);
                pathTransformed.Transform(_svgToMm);
                pathTransformed.Flatten(new Matrix(), 0.01f);
                var mode = pathTransformed.FillMode;
                if(mode != FillMode.Winding)
                {
                    throw new NotImplementedException();
                }
                var types = pathTransformed.PathData.Types.Select(pp => (PathPointType)pp).ToList();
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
                _svgToMm.Translate(0, -doc.Height);
                doc.Draw(this);

            }
        }

    }
}


