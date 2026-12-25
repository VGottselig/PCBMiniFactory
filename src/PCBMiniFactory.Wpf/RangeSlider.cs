using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// A slider with two handles for a range "from … to" between <see cref="Minimum"/> and
    /// <see cref="Maximum"/>. Handles can be dragged or moved with the arrow keys (Shift: in steps of ten).
    /// </summary>
    public sealed class RangeSlider : Grid
    {
        private const double ThumbSize = 16;
        private readonly Canvas _canvas = new Canvas { ClipToBounds = false };
        private readonly Rectangle _track = new Rectangle { Height = 4, RadiusX = 2, RadiusY = 2 };
        private readonly Rectangle _range = new Rectangle { Height = 4 };
        private readonly Thumb _lowerThumb;
        private readonly Thumb _upperThumb;
        private double _lower;
        private double _upper;

        /// <summary>During dragging, on every movement.</summary>
        public event EventHandler ValueChanged;

        /// <summary>When a handle was released or moved by key: the moment to save.</summary>
        public event EventHandler ValueCommitted;

        public RangeSlider(double lower, double upper, double minimum = 0, double maximum = 100)
        {
            Minimum = minimum;
            Maximum = maximum;
            _lower = Clamp(lower);
            _upper = Math.Max(_lower, Clamp(upper));
            Height = ThumbSize + 8;
            Margin = new Thickness(ThumbSize / 2, 0, ThumbSize / 2, 0);
            _track.Fill = new SolidColorBrush(Color.FromRgb(0xCD, 0xD1, 0xD7));
            _range.Fill = (Brush)Application.Current.Resources["AccentBrush"];
            _lowerThumb = MakeThumb("Energy band from");
            _upperThumb = MakeThumb("Energy band to");
            _lowerThumb.DragDelta += (s, e) => Drag(true, e.HorizontalChange);
            _upperThumb.DragDelta += (s, e) => Drag(false, e.HorizontalChange);
            _lowerThumb.DragStarted += (s, e) => StartDrag(true);
            _upperThumb.DragStarted += (s, e) => StartDrag(false);
            _lowerThumb.DragCompleted += (s, e) => ValueCommitted?.Invoke(this, EventArgs.Empty);
            _upperThumb.DragCompleted += (s, e) => ValueCommitted?.Invoke(this, EventArgs.Empty);
            _canvas.Children.Add(_track);
            _canvas.Children.Add(_range);
            _canvas.Children.Add(_lowerThumb);
            _canvas.Children.Add(_upperThumb);
            Children.Add(_canvas);
            SizeChanged += (s, e) => Layout();
            // A click on the bar pulls the closer handle there.
            Background = Brushes.Transparent;
            MouseLeftButtonDown += (s, e) =>
            {
                if (e.OriginalSource is Thumb || IsInsideThumb(e.OriginalSource as DependencyObject)) return;
                double v = ToValue(e.GetPosition(_canvas).X);
                Move(Math.Abs(v - _lower) < Math.Abs(v - _upper) || (v < _lower), v);
                ValueChanged?.Invoke(this, EventArgs.Empty);
                ValueCommitted?.Invoke(this, EventArgs.Empty);
            };
        }

        public double Minimum { get; }
        public double Maximum { get; }
        public double Lower => _lower;
        public double Upper => _upper;

        private Thumb MakeThumb(string name)
        {
            var factory = new FrameworkElementFactory(typeof(Ellipse));
            factory.SetValue(Shape.FillProperty, Brushes.White);
            factory.SetValue(Shape.StrokeProperty, Application.Current.Resources["AccentBrush"]);
            factory.SetValue(Shape.StrokeThicknessProperty, 2.0);
            var thumb = new Thumb
            {
                Width = ThumbSize,
                Height = ThumbSize,
                Cursor = Cursors.SizeWE,
                Focusable = true,
                Template = new ControlTemplate(typeof(Thumb)) { VisualTree = factory },
            };
            AutomationProperties.SetName(thumb, name);
            thumb.KeyDown += (s, e) =>
            {
                double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
                double delta = e.Key == Key.Left || e.Key == Key.Down ? -step : e.Key == Key.Right || e.Key == Key.Up ? step : 0;
                if (delta == 0) return;
                if (thumb == _lowerThumb) Move(true, _lower + delta); else Move(false, _upper + delta);
                ValueChanged?.Invoke(this, EventArgs.Empty);
                ValueCommitted?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
            };
            thumb.PreviewMouseLeftButtonDown += (s, e) => thumb.Focus();
            return thumb;
        }

        private bool IsInsideThumb(DependencyObject d)
        {
            for (; d != null; d = VisualTreeHelper.GetParent(d))
                if (d is Thumb) return true;
            return false;
        }

        private double Width0 => Math.Max(1, ActualWidth);

        private double ToX(double value) => (value - Minimum) / (Maximum - Minimum) * Width0;

        private double ToValue(double x) => Clamp(Minimum + x / Width0 * (Maximum - Minimum));

        private double Clamp(double v) => Math.Round(Math.Clamp(v, Minimum, Maximum));

        private double _dragStart;
        private double _dragTotal;

        private void Drag(bool lower, double dx)
        {
            // Round to whole numbers, but carry the fractions over the whole mouse movement.
            _dragTotal += dx / Width0 * (Maximum - Minimum);
            Move(lower, _dragStart + _dragTotal);
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }

        private void StartDrag(bool lower)
        {
            _dragStart = lower ? _lower : _upper;
            _dragTotal = 0;
        }

        /// <summary>Moves a handle; if it meets the other one, it pushes it along.</summary>
        private void Move(bool lower, double value)
        {
            double v = Clamp(value);
            if (lower) { _lower = v; if (_upper < v) _upper = v; }
            else { _upper = v; if (_lower > v) _lower = v; }
            Layout();
        }

        /// <summary>Sets both values from outside.</summary>
        public void Set(double lower, double upper)
        {
            _lower = Clamp(lower);
            _upper = Math.Max(_lower, Clamp(upper));
            Layout();
        }

        private void Layout()
        {
            double y = (ActualHeight - 4) / 2;
            _track.Width = Width0;
            Canvas.SetTop(_track, y);
            double a = ToX(_lower), b = ToX(_upper);
            _range.Width = Math.Max(0, b - a);
            Canvas.SetLeft(_range, a);
            Canvas.SetTop(_range, y);
            double ty = (ActualHeight - ThumbSize) / 2;
            Canvas.SetLeft(_lowerThumb, a - ThumbSize / 2);
            Canvas.SetTop(_lowerThumb, ty);
            Canvas.SetLeft(_upperThumb, b - ThumbSize / 2);
            Canvas.SetTop(_upperThumb, ty);
            _lowerThumb.ToolTip = "from " + _lower + " %";
            _upperThumb.ToolTip = "to " + _upper + " %";
        }
    }
}
