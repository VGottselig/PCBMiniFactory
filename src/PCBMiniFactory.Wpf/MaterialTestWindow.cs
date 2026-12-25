using Microsoft.Win32;
using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using PCBMiniFactory.Workflow;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Laser test for a new material: matrix of feed rate × power (engrave) or feed rate × passes
    /// (cut) or lines at different heights (focus). Settings are saved with every change.
    /// </summary>
    public sealed class MaterialTestWindow : Window
    {
        public static string DefaultSettingsPath => System.IO.Path.Combine(MachineLibrary.DefaultRoot, "materialtest.json");

        private readonly MachineProfile _profile;
        private readonly string _settingsPath;
        private readonly LaserMaterialTestStore _store;
        private LaserMaterialTestSettings _settings => _store.Active;
        private readonly ContentControl _formHost = new ContentControl { Focusable = false };
        private readonly Canvas _canvas = new Canvas();
        private readonly TextBlock _info = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
        private readonly Button _save;
        private RangeSlider _band;
        private readonly TextBlock _bandText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MinWidth = 170 };
        private readonly Button _send;
        private readonly DockPanel _bandRow;
        private MaterialTestPlan _plan;
        private GCodeFile _gcode;

        private readonly ConnectionBar _link;
        private readonly SvgMaterial _material;
        private readonly Func<LaserMaterialTestSettings, bool> _place;

        /// <param name="link">Connection of the main window; if it is open, it is used for sending.</param>
        /// <param name="material">The material selected in the drawing, or null; the focus test takes feed rate and power from it.</param>
        /// <param name="place">
        /// Places the test in the drawing; false if the user changes their mind. Position and material thickness then come
        /// from there, and saving, sending and starting happen in the main window. Without it: save and send right here.
        /// </param>
        public MaterialTestWindow(MachineProfile profile, ConnectionBar link = null, string settingsPath = null, Func<LaserMaterialTestSettings, bool> place = null, SvgMaterial material = null)
        {
            _material = material;
            _place = place;
            _link = link;
            _profile = profile ?? MachineProfile.Default;
            _settingsPath = settingsPath ?? DefaultSettingsPath;
            _store = LaserMaterialTestStore.LoadOrDefault(_settingsPath);
            Title = "Laser material test – " + _profile.Name;
            Width = 1100;
            Height = 760;
            MinWidth = 800;
            MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (Brush)Application.Current.Resources["WindowBrush"];

            var left = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _formHost,
                Padding = new Thickness(14),
                Background = (Brush)Application.Current.Resources["PanelBrush"],
            };

            _save = new Button { Content = _place != null ? "Place in drawing" : "Save G-code …", Style = (Style)Application.Current.Resources["PrimaryButton"], Padding = new Thickness(14, 6, 14, 6) };
            _save.Click += (s, e) => { if (_place != null) Place(); else Save(); };
            if (_place != null) _save.ToolTip = "Replaces the drawing with the test. There it can be moved on the photo, measured and started like any artwork.";
            _send = new Button { Content = OctoPrintSender.Caption(_profile) + " …", Style = (Style)Application.Current.Resources["FlatButton"], Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0) };
            _send.Click += async (s, e) => await Send();
            _send.Visibility = _place == null && MachineConnections.IsConfigured(_profile) ? Visibility.Visible : Visibility.Collapsed;
            var close = new Button { Content = "Close", Style = (Style)Application.Current.Resources["FlatButton"], Padding = new Thickness(14, 6, 14, 6), IsCancel = true };
            close.Click += (s, e) => Close();
            var buttons = new DockPanel();
            DockPanel.SetDock(close, Dock.Right);
            buttons.Children.Add(close);
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            actions.Children.Add(_save);
            actions.Children.Add(_send);
            buttons.Children.Add(actions);

            var preview = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x1B, 0x1D, 0x22)),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(16),
                Child = new Viewbox { Child = _canvas, Stretch = Stretch.Uniform },
            };
            AutomationProperties.SetName(preview, "Material test preview");

            // Energy band: one slider with two handles, weak on the left (low power, fast), strong on the right.
            _band = new RangeSlider(_settings.EnergyMin, _settings.EnergyMax) { VerticalAlignment = VerticalAlignment.Center };
            _band.ValueChanged += (s, e) =>
            {
                _settings.EnergyMin = _band.Lower;
                _settings.EnergyMax = _band.Upper;
                Update();
            };
            _band.ValueCommitted += (s, e) => TrySaveSettings();
            var muted = (Brush)Application.Current.Resources["MutedBrush"];
            var bandRow = _bandRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0), ToolTip = "Fields outside the band are not lasered. Energy per millimetre = power ÷ feed rate (cutting: passes ÷ feed rate); the weakest field of the matrix on the left, the strongest on the right." };
            DockPanel.SetDock(_bandText, Dock.Left);
            var weak = new TextBlock { Text = "weak", Foreground = muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) };
            var strong = new TextBlock { Text = "strong", Foreground = muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            DockPanel.SetDock(weak, Dock.Left);
            DockPanel.SetDock(strong, Dock.Right);
            bandRow.Children.Add(_bandText);
            bandRow.Children.Add(weak);
            bandRow.Children.Add(strong);
            bandRow.Children.Add(_band);

            var right = new DockPanel { Margin = new Thickness(14) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            DockPanel.SetDock(_info, Dock.Bottom);
            DockPanel.SetDock(bandRow, Dock.Bottom);
            right.Children.Add(buttons);
            right.Children.Add(_info);
            right.Children.Add(bandRow);
            right.Children.Add(preview);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(right, 1);
            grid.Children.Add(left);
            grid.Children.Add(right);
            Content = grid;

            // A field being edited applies its value when closing and is saved.
            Closing += (s, e) => { System.Windows.Input.Keyboard.ClearFocus(); TrySaveSettings(); };
            BuildForm();
            Update();
        }

        private void BuildForm()
        {
            // Offer only what the machine can do.
            var hidden = new List<string>();
            if (_place != null || _profile.LaserFocusHeight == null) hidden.Add(nameof(LaserMaterialTestSettings.MaterialHeight));
            if (_place != null)
            {
                hidden.Add(nameof(LaserMaterialTestSettings.OffsetX));
                hidden.Add(nameof(LaserMaterialTestSettings.OffsetY));
            }
            bool focus = _settings.Kind == MaterialTestKind.Focus;
            if (focus)
                hidden.AddRange(new[] { nameof(LaserMaterialTestSettings.SpeedCount), nameof(LaserMaterialTestSettings.SpeedMin), nameof(LaserMaterialTestSettings.SpeedMax),
                    nameof(LaserMaterialTestSettings.CellSize), nameof(LaserMaterialTestSettings.Gap) });
            if (focus && _material != null)
                hidden.AddRange(new[] { nameof(LaserMaterialTestSettings.LineFeed), nameof(LaserMaterialTestSettings.LinePower),
                    nameof(LaserMaterialTestSettings.LabelFeed), nameof(LaserMaterialTestSettings.LabelPower) });
            _bandRow.Visibility = focus ? Visibility.Collapsed : Visibility.Visible;
            // The energy band is a slider below the preview.
            hidden.Add(nameof(LaserMaterialTestSettings.EnergyMin));
            hidden.Add(nameof(LaserMaterialTestSettings.EnergyMax));
            _band?.Set(_settings.EnergyMin, _settings.EnergyMax);
            var form = new PropertyForm(_settings, hidden: hidden);
            var shown = _settings;
            form.Changed += (s, e) =>
            {
                if (shown.Kind != _store.Kind)
                {
                    // Kind changed: the values of this kind stay, the saved ones of the other kind appear.
                    var kind = shown.Kind;
                    shown.Kind = _store.Kind;
                    _store.Kind = kind;
                    TrySaveSettings();
                    Dispatcher.BeginInvoke(new Action(() => { BuildForm(); Update(); }));
                    return;
                }
                TrySaveSettings();
                Update();
            };
            _formHost.Content = form;
        }

        private void TrySaveSettings()
        {
            try { _store.Save(_settingsPath); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { _info.Text = "Settings could not be saved: " + ex.Message; }
        }

        private void Update()
        {
            _bandText.Text = "Energy band " + _settings.EnergyMin.ToString("0", Inv) + " – " + _settings.EnergyMax.ToString("0", Inv) + " %";
            _canvas.Children.Clear();
            _plan = null;
            _gcode = null;
            try
            {
                _plan = LaserMaterialTest.Plan(LaserMaterialTest.WithMaterial(_settings, _material), _profile);
                if (_settings.Kind == MaterialTestKind.Focus && _place == null && _profile.LaserFocusHeight == null)
                    throw new InvalidOperationException("As a file, the focus test only works with “Focus height above bed” in the machine profile, otherwise the laser would stay at the same height for all lines. In the SVG app it works without, using “Start laser”.");
                _gcode = _plan.BuildGCode(_profile);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                _info.Text = ex.Message;
                _info.Foreground = Brushes.Firebrick;
                _save.IsEnabled = _send.IsEnabled = false;
                return;
            }
            _save.IsEnabled = _send.IsEnabled = true;
            _info.Foreground = (Brush)Application.Current.Resources["TextBrush"];
            Draw();
            var b = _plan.Bounds;
            bool cut = _settings.Kind == MaterialTestKind.Cut;
            if (_settings.Kind == MaterialTestKind.Focus)
            {
                double now = _profile.LaserFocusCorrection;
                _info.Text = _plan.Cells.Count + " lines · " + (b.MaxX - b.MinX).ToString("0.#", Inv) + " × " + (b.MaxY - b.MinY).ToString("0.#", Inv) + " mm · about " + Duration(_gcode.Statistics.EstimatedSeconds) + "\n"
                    + (_material == null ? "" : "From the material “" + _material.Name + "”, engrave: " + _plan.Cells[0].Feed + " mm/min, " + _plan.Cells[0].Power.ToString("0.#", Inv) + " %. Select another one under “Artwork and placement”.\n")
                    + "The laser is highest at the top, 0 is the current focus height. The narrowest, darkest line is the sharpest. If it is not at 0, enter its value as “Focus correction” in the machine profile"
                    + (now == 0 ? "." : ", added to the current correction of " + now.ToString("0.##", Inv) + " mm.")
                    + (_settings.FocusMin < 0 ? " The head goes up to " + (-_plan.Cells.Min(c => c.FocusOffset)).ToString("0.##", Inv) + " mm lower than usual: clamps must not be in the way." : "");
                return;
            }
            int active = _plan.Cells.Count(c => c.Enabled);
            _info.Text = (active == _plan.Cells.Count ? active + " fields" : active + " of " + _plan.Cells.Count + " fields") + " · " + (b.MaxX - b.MinX).ToString("0.#", Inv) + " × " + (b.MaxY - b.MinY).ToString("0.#", Inv) + " mm"
                + (_place != null ? "" : " · X " + Mm(b.MinX) + " … " + Mm(b.MaxX) + ", Y " + Mm(b.MinY) + " … " + Mm(b.MaxY))
                + " · " + _gcode.Lines.Count.ToString("N0", Inv) + " lines · about " + Duration(_gcode.Statistics.EstimatedSeconds) + "\n"
                + (cut ? "Rows: feed rate in mm/min (lowest at the top) · columns: passes at 100 % power."
                       : "Rows: feed rate in mm/min (lowest at the top) · columns: power in % (lowest on the left).")
                + (_settings.Labels ? " The digits are engraved first." : "");
        }

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static string Mm(double v) => (Math.Abs(v) < 0.05 ? 0 : v).ToString("0.#", Inv);

        private static string Duration(double seconds) =>
            seconds < 60 ? "under 1 min" : seconds < 3600 ? Math.Round(seconds / 60) + " min" : (int)(seconds / 3600) + " h " + (int)Math.Round(seconds % 3600 / 60) + " min";

        private void Draw()
        {
            var b = _plan.Bounds;
            bool focus = _settings.Kind == MaterialTestKind.Focus;
            double margin = focus ? 2 : Math.Max(2, _settings.CellSize * 0.3);
            double scale = 10;
            _canvas.Width = (b.MaxX - b.MinX + 2 * margin) * scale;
            _canvas.Height = (b.MaxY - b.MinY + 2 * margin) * scale;
            Point Map(Point2D p) => new Point((p.X - b.MinX + margin) * scale, (b.MaxY - p.Y + margin) * scale);

            bool cut = _settings.Kind == MaterialTestKind.Cut;
            foreach (var cell in _plan.Cells)
            {
                var tl = Map(new Point2D(cell.Bounds.MinX, cell.Bounds.MaxY));
                double size = (cell.Bounds.MaxX - cell.Bounds.MinX) * scale;
                if (focus)
                {
                    var end = Map(new Point2D(cell.Bounds.MaxX, cell.Bounds.MaxY));
                    var line = new Line
                    {
                        X1 = tl.X, Y1 = tl.Y, X2 = end.X, Y2 = end.Y, StrokeThickness = 2,
                        Stroke = new SolidColorBrush(cell.FocusOffset == 0 ? Color.FromRgb(0x5A, 0xAA, 0xFF) : Color.FromRgb(0xF0, 0x8A, 0x24)),
                        ToolTip = "Height " + cell.FocusOffset.ToString("+0.##;-0.##;0", Inv) + " mm · " + cell.Feed + " mm/min · " + cell.Power.ToString("0.#", Inv) + " %",
                    };
                    _canvas.Children.Add(line);
                    continue;
                }
                System.Windows.Shapes.Shape shape;
                if (!cell.Enabled)
                {
                    shape = new Rectangle { Width = size, Height = size, Stroke = new SolidColorBrush(Color.FromRgb(0x55, 0x5A, 0x63)), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 3, 3 } };
                }
                else if (cut)
                {
                    // More passes: stronger outline.
                    double t = _settings.PassesMax == _settings.PassesMin ? 1 : (cell.Passes - _settings.PassesMin) / (double)(_settings.PassesMax - _settings.PassesMin);
                    shape = new Rectangle { Width = size, Height = size, Stroke = new SolidColorBrush(Color.FromRgb(0xF0, 0x6A, 0x4A)), StrokeThickness = 1 + 4 * t };
                }
                else
                {
                    // Darker with more power and lower speed – for orientation only.
                    double energy = cell.Power / 100.0 * Math.Min(1, (double)_settings.SpeedMin / cell.Feed);
                    byte v = (byte)(230 - 200 * Math.Clamp(energy, 0, 1));
                    shape = new Rectangle { Width = size, Height = size, Fill = new SolidColorBrush(Color.FromRgb((byte)(v / 2 + 120), (byte)(v / 2 + 80), (byte)(v / 3 + 40))) };
                }
                shape.ToolTip = cell.Feed + " mm/min · " + (cut ? cell.Passes + " passes, 100 %" : cell.Power.ToString("0.#", Inv) + " %")
                    + " · energy " + cell.Energy.ToString("0", Inv) + " %" + (cell.Enabled ? "" : " – outside the band, will not be lasered");
                Canvas.SetLeft(shape, tl.X);
                Canvas.SetTop(shape, tl.Y);
                _canvas.Children.Add(shape);
            }
            foreach (var line in _plan.Labels)
            {
                var poly = new System.Windows.Shapes.Polyline { Stroke = new SolidColorBrush(Color.FromRgb(0xE8, 0xC5, 0x6A)), StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round };
                foreach (var p in line.Points) poly.Points.Add(Map(p));
                _canvas.Children.Add(poly);
            }
            // Origin
            var origin = Map(new Point2D(0, 0));
            if (origin.X >= 0 && origin.Y <= _canvas.Height + 1)
            {
                var mark = new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(Color.FromRgb(0x9B, 0x6B, 0xF0)), ToolTip = "Origin" };
                Canvas.SetLeft(mark, origin.X - 4);
                Canvas.SetTop(mark, origin.Y - 4);
                _canvas.Children.Add(mark);
            }
        }

        private string FileName => LaserMaterialTest.NameOf(_settings.Kind) + _gcode.Extension;

        private void Place()
        {
            // A field being edited applies its value only when it is left.
            System.Windows.Input.Keyboard.ClearFocus();
            if (_plan != null && _place(_settings.Clone())) Close();
        }

        private void Save()
        {
            if (_gcode == null) return;
            var dialog = new SaveFileDialog
            {
                Title = "Save material test",
                FileName = FileName,
                Filter = "G-code (*" + _gcode.Extension + ")|*" + _gcode.Extension + "|All files|*.*",
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                _gcode.SaveTo(dialog.FileName);
                _info.Text = "Saved: " + dialog.FileName;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "G-code could not be saved:\n" + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task Send()
        {
            if (_gcode == null) return;
            var file = _gcode;
            var programs = new[] { new OctoPrintProgram(FileName, Tool.Laser, () => file) };
            string result = await OctoPrintSender.SendAsync(this, _profile, programs, t => _info.Text = t, busy => IsEnabled = !busy, _link?.Connection);
            if (result != null) _info.Text = result;
        }
    }
}
