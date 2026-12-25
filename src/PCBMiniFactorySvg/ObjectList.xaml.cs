using PCBMiniFactory.Core;
using PCBMiniFactory.Workflow;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PCBMiniFactorySvg
{
    /// <summary>An object of the drawing in the list of the laser step.</summary>
    public sealed class ObjectRow : INotifyPropertyChanged
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private readonly Action<ObjectRow, SvgObjectWork> _choose;
        private SvgObjectWork _work;
        private string _values;

        public ObjectRow(int index, DrawingPath path, double scale, Action<ObjectRow, SvgObjectWork> choose)
        {
            Index = index;
            _choose = choose;
            IsFill = path.IsFill;
            int parts = path.Subpaths.Count;
            string kind = path.IsFill ? "Area" : path.Subpaths.All(DrawingPath.IsClosed) ? "Line" : "Open line";
            Title = (index + 1) + ". " + kind + (parts > 1 ? ", " + parts + " parts" : "");
            var b = Bounds2D.Of(path.Subpaths.SelectMany(l => l.Points));
            Size = (b.Width * scale).ToString("0.0", Inv) + " × " + (b.Height * scale).ToString("0.0", Inv) + " mm";
            try { Swatch = new SolidColorBrush((Color)ColorConverter.ConvertFromString(path.Color)); }
            catch (FormatException) { Swatch = Brushes.Transparent; }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>In the order of <see cref="SvgObjectWork"/>.</summary>
        public static IReadOnlyList<string> WorkNames { get; } = Enum.GetValues<SvgObjectWork>()
            .Select(w => typeof(SvgObjectWork).GetField(w.ToString()).GetCustomAttribute<DescriptionAttribute>().Description).ToList();

        public IReadOnlyList<string> Works => WorkNames;
        public int Index { get; }
        public bool IsFill { get; }
        public string Title { get; }
        public string Size { get; }
        public Brush Swatch { get; }
        public string AutomationName => Title + ", " + Size;
        public string ComboName => "Operation for " + Title;

        public SvgObjectWork Work => _work;

        /// <summary>Selection in the field; when it changes, the list decides which objects it applies to.</summary>
        public int Choice
        {
            get => (int)_work;
            set { if (value >= 0 && value != (int)_work) _choose(this, (SvgObjectWork)value); }
        }

        /// <summary>The values used for lasering.</summary>
        public string Values => _values;

        public void Show(SvgObjectWork work, string values)
        {
            (_work, _values) = (work, values);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Choice)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Values)));
        }
    }

    /// <summary>All objects of the drawing with their processing.</summary>
    public partial class ObjectList : UserControl
    {
        private readonly IReadOnlyList<ObjectRow> _rows;
        private bool _selecting;

        public ObjectList(VectorDrawing drawing, double scale)
        {
            InitializeComponent();
            _rows = drawing.Paths.Select((p, i) => new ObjectRow(i, p, scale, Choose)).ToList();
            CountText.Text = _rows.Count + (_rows.Count == 1 ? " object" : " objects");
            AllButton.IsEnabled = _rows.Count > 0;
            List.ItemsSource = _rows;
        }

        public IReadOnlyList<ObjectRow> Rows => _rows;

        /// <summary>Numbers of the marked objects.</summary>
        public IReadOnlyList<int> Selected => List.SelectedItems.Cast<ObjectRow>().Select(r => r.Index).OrderBy(i => i).ToList();

        public event Action SelectionChanged;

        /// <summary>New processing for these objects.</summary>
        public event Action<IReadOnlyList<int>, SvgObjectWork> WorkChosen;

        /// <summary>Marks an object; with <paramref name="toggle"/> in addition to the others. -1 clears the marks.</summary>
        public void Select(int index, bool toggle)
        {
            _selecting = true;
            if (!toggle) List.UnselectAll();
            if (index >= 0)
            {
                var row = _rows[index];
                if (toggle && List.SelectedItems.Contains(row)) List.SelectedItems.Remove(row);
                else List.SelectedItems.Add(row);
                List.ScrollIntoView(row);
            }
            _selecting = false;
            SelectionChanged?.Invoke();
        }

        private void Choose(ObjectRow row, SvgObjectWork work)
        {
            // Changing a row that is not marked means only that row.
            if (!List.SelectedItems.Contains(row)) Select(row.Index, toggle: false);
            WorkChosen?.Invoke(Selected, work);
        }

        /// <summary>All objects should get the suggestion again.</summary>
        public event Action ResetRequested;

        public bool CanReset { set => ResetButton.IsEnabled = value; }

        private void Reset_Click(object sender, RoutedEventArgs e) => ResetRequested?.Invoke();

        private void All_Click(object sender, RoutedEventArgs e) => List.SelectAll();

        private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // The drop-downs in the rows report their changes up to here as well.
            if (!_selecting && ReferenceEquals(e.OriginalSource, List)) SelectionChanged?.Invoke();
        }

        /// <summary>
        /// The mouse wheel scrolls: first the list, at its end the whole page. It never changes the processing, even if a drop-down has the focus.
        /// </summary>
        private void List_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            for (var x = e.OriginalSource as DependencyObject; x != null && x != List; x = x is Visual ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
                if (x is ComboBox { IsDropDownOpen: true } or ComboBoxItem) return;
            e.Handled = true;
            var scroll = Find<ScrollViewer>(List);
            if (scroll != null && (e.Delta > 0 ? scroll.VerticalOffset > 0 : scroll.VerticalOffset < scroll.ScrollableHeight))
            {
                if (e.Delta > 0) scroll.LineUp(); else scroll.LineDown();
                return;
            }
            (Parent as UIElement ?? this).RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = this });
        }

        private static T Find<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match) return match;
                if (Find<T>(child) is { } nested) return nested;
            }
            return null;
        }
    }
}
