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
    /// <summary>Ein Objekt der Zeichnung in der Liste des Laserschritts.</summary>
    public sealed class ObjectRow : INotifyPropertyChanged
    {
        private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

        private readonly Action<ObjectRow, SvgObjectWork> _choose;
        private SvgObjectWork _work;
        private string _values;

        public ObjectRow(int index, DrawingPath path, double scale, Action<ObjectRow, SvgObjectWork> choose)
        {
            Index = index;
            _choose = choose;
            IsFill = path.IsFill;
            int parts = path.Subpaths.Count;
            string kind = path.IsFill ? "Fläche" : path.Subpaths.All(DrawingPath.IsClosed) ? "Linie" : "Offene Linie";
            Title = (index + 1) + ". " + kind + (parts > 1 ? ", " + parts + " Teile" : "");
            var b = Bounds2D.Of(path.Subpaths.SelectMany(l => l.Points));
            Size = (b.Width * scale).ToString("0.0", De) + " × " + (b.Height * scale).ToString("0.0", De) + " mm";
            try { Swatch = new SolidColorBrush((Color)ColorConverter.ConvertFromString(path.Color)); }
            catch (FormatException) { Swatch = Brushes.Transparent; }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>In der Reihenfolge von <see cref="SvgObjectWork"/>.</summary>
        public static IReadOnlyList<string> WorkNames { get; } = Enum.GetValues<SvgObjectWork>()
            .Select(w => typeof(SvgObjectWork).GetField(w.ToString()).GetCustomAttribute<DescriptionAttribute>().Description).ToList();

        public IReadOnlyList<string> Works => WorkNames;
        public int Index { get; }
        public bool IsFill { get; }
        public string Title { get; }
        public string Size { get; }
        public Brush Swatch { get; }
        public string AutomationName => Title + ", " + Size;
        public string ComboName => "Bearbeitung " + Title;

        public SvgObjectWork Work => _work;

        /// <summary>Auswahl im Feld; beim Ändern entscheidet die Liste, für welche Objekte sie gilt.</summary>
        public int Choice
        {
            get => (int)_work;
            set { if (value >= 0 && value != (int)_work) _choose(this, (SvgObjectWork)value); }
        }

        /// <summary>Mit welchen Werten gelasert wird.</summary>
        public string Values => _values;

        public void Show(SvgObjectWork work, string values)
        {
            (_work, _values) = (work, values);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Choice)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Values)));
        }
    }

    /// <summary>Alle Objekte der Zeichnung mit ihrer Bearbeitung.</summary>
    public partial class ObjectList : UserControl
    {
        private readonly IReadOnlyList<ObjectRow> _rows;
        private bool _selecting;

        public ObjectList(VectorDrawing drawing, double scale)
        {
            InitializeComponent();
            _rows = drawing.Paths.Select((p, i) => new ObjectRow(i, p, scale, Choose)).ToList();
            CountText.Text = _rows.Count + (_rows.Count == 1 ? " Objekt" : " Objekte");
            AllButton.IsEnabled = _rows.Count > 0;
            List.ItemsSource = _rows;
        }

        public IReadOnlyList<ObjectRow> Rows => _rows;

        /// <summary>Nummern der markierten Objekte.</summary>
        public IReadOnlyList<int> Selected => List.SelectedItems.Cast<ObjectRow>().Select(r => r.Index).OrderBy(i => i).ToList();

        public event Action SelectionChanged;

        /// <summary>Neue Bearbeitung für diese Objekte.</summary>
        public event Action<IReadOnlyList<int>, SvgObjectWork> WorkChosen;

        /// <summary>Markiert ein Objekt; mit <paramref name="toggle"/> zusätzlich zu den anderen. -1 hebt die Markierung auf.</summary>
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
            // Wer eine nicht markierte Zeile umstellt, meint nur diese.
            if (!List.SelectedItems.Contains(row)) Select(row.Index, toggle: false);
            WorkChosen?.Invoke(Selected, work);
        }

        /// <summary>Alle Objekte sollen wieder den Vorschlag bekommen.</summary>
        public event Action ResetRequested;

        public bool CanReset { set => ResetButton.IsEnabled = value; }

        private void Reset_Click(object sender, RoutedEventArgs e) => ResetRequested?.Invoke();

        private void All_Click(object sender, RoutedEventArgs e) => List.SelectAll();

        private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Auch die Auswahlfelder in den Zeilen melden ihre Änderung bis hierher.
            if (!_selecting && ReferenceEquals(e.OriginalSource, List)) SelectionChanged?.Invoke();
        }

        /// <summary>
        /// Das Mausrad rollt: erst die Liste, an ihrem Ende die ganze Seite. Es stellt nie die Bearbeitung um, auch wenn ein Auswahlfeld den Fokus hat.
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
