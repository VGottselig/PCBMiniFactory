using Microsoft.Win32;
using PCBMiniFactory.Core;
using PCBMiniFactory.Import;
using PCBMiniFactory.Machine;
using PCBMiniFactory.Toolpath;
using PCBMiniFactory.Workflow;
using PCBMiniFactory.Wpf;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Drawing = System.Drawing;

namespace PCBMiniFactorySvg
{
    /// <summary>
    /// SVG-Grafik lasern oder fräsen: Bearbeitungen links, Vorschau in der Mitte, Einstellungen rechts.
    /// Maschinenprofile teilt sie mit der Platinen-App, die Einstellungen liegen in svg.json.
    /// </summary>
    public partial class MainWindow : Window
    {
        private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
        private static readonly string SettingsPath = Path.Combine(MachineLibrary.DefaultRoot, "svg.json");
        private static readonly string UiStatePath = Path.Combine(MachineLibrary.DefaultRoot, "svg-ui.json");
        private readonly UiState _ui = UiState.Load(UiStatePath, null);

        private readonly ObservableCollection<OperationItem> _items = new ObservableCollection<OperationItem>();
        private readonly SvgSettings _settings = SvgSettings.LoadOrDefault(SettingsPath);
        private readonly Dictionary<OperationItem, int> _computeVersion = new Dictionary<OperationItem, int>();
        private readonly Stopwatch _computeTime = new Stopwatch();
        private MachineLibrary _machines;
        private VectorDrawing _drawing;
        private string _drawingPath;
        private string _lastSaveFolder;
        private int _loadVersion;

        public MainWindow()
        {
            InitializeComponent();
            ((System.Windows.Data.CollectionViewSource)Resources["GroupedSteps"]).Source = _items;
            Preview.EmptyText = "SVG-Datei hierher ziehen\noder oben „SVG öffnen …“ wählen";
            RestoreWindow();
            Closing += (s, e) =>
            {
                // Ein Feld, das gerade bearbeitet wird, übernimmt seinen Wert beim Verlassen; so geht beim Schließen nichts verloren.
                System.Windows.Input.Keyboard.ClearFocus();
                SaveWindow();
            };
            OpenMachines();
            CreateItems();
            ShowDetail(null);
            SetStatus("Bereit.");

            DragOver += (s, e) =>
            {
                e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            Drop += async (s, e) =>
            {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
                    await LoadDrawing(paths[0]);
            };
            // Die Vorschau ist ein WinForms-Steuerelement und bekommt die WPF-Ereignisse nicht; Ablegen geht dort direkt.
            Preview.BoardMoved += (s, delta) => OnDrawingMoved(delta);
            Preview.AllowDrop = true;
            Preview.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(System.Windows.Forms.DataFormats.FileDrop) ? System.Windows.Forms.DragDropEffects.Copy : System.Windows.Forms.DragDropEffects.None;
            Preview.DragDrop += async (s, e) =>
            {
                if (e.Data.GetData(System.Windows.Forms.DataFormats.FileDrop) is string[] paths && paths.Length > 0)
                    await LoadDrawing(paths[0]);
            };

            Loaded += async (s, e) =>
            {
                string start = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault() ?? _ui.LastBoard;
                if (!string.IsNullOrEmpty(start) && File.Exists(start))
                    await LoadDrawing(start);
            };
        }

        private MachineProfile Profile => _machines.Selected ?? MachineProfile.Default;

        private void CreateItems()
        {
            _items.Add(OperationItem.Overview());
            foreach (SvgOperation operation in Enum.GetValues(typeof(SvgOperation)))
            {
                var item = OperationItem.For(operation);
                item.Enabled = _settings.IsEnabled(operation);
                item.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName != nameof(OperationItem.Enabled)) return;
                    _settings.Enabled[operation] = item.Enabled;
                    SaveSettings();
                    if (item.Enabled && item.Output == null && !item.IsBusy) Recompute(new[] { item });
                    UpdateTotals();
                };
                _items.Add(item);
            }
        }

        // ---------- Maschine ----------

        private void OpenMachines()
        {
            try
            {
                _machines = MachineLibrary.Open(MachineLibrary.DefaultRoot);
                if (_machines.LoadErrors.Count > 0)
                    MessageBox.Show("Einige Maschinenprofile konnten nicht gelesen werden:\n" + string.Join("\n", _machines.LoadErrors),
                        "Maschinen", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show("Die Maschinenprofile konnten nicht geöffnet werden:\n" + ex.Message,
                    "Maschinen", MessageBoxButton.OK, MessageBoxImage.Error);
                throw;
            }
            UpdateMachineText();
        }

        private void UpdateMachineText()
        {
            MachineText.Text = Profile.Name;
            Title = (_drawing != null && _drawing.Name.Length > 0 ? _drawing.Name + " – " : "") + "PCBMiniFactory SVG";
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            string before = MachineProfileStore.ToJson(Profile);
            var dialog = new SettingsWindow(_machines) { Owner = this };
            dialog.ShowDialog();
            UpdateMachineText();
            if (MachineProfileStore.ToJson(Profile) == before) return;
            RecomputeAll();
            ShowDetail(StepList.SelectedItem as OperationItem, keepView: true);
        }

        // ---------- Laden ----------

        private async void Open_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "SVG-Grafik öffnen",
                Filter = "SVG-Grafik (*.svg)|*.svg|Alle Dateien|*.*",
            };
            if (_drawingPath != null) dialog.InitialDirectory = Path.GetDirectoryName(_drawingPath);
            if (dialog.ShowDialog(this) != true) return;
            await LoadDrawing(dialog.FileName);
        }

        private async Task LoadDrawing(string path)
        {
            int version = ++_loadVersion;
            SetBusy(true);
            SetStatus("Lade " + Path.GetFileName(path) + " …");
            VectorDrawing drawing;
            try
            {
                drawing = await Task.Run(() => SvgImporter.Load(path));
            }
            catch (Exception ex)
            {
                SetBusy(false);
                SetStatus("Laden fehlgeschlagen.");
                MessageBox.Show(this, "Die SVG-Datei konnte nicht gelesen werden:\n" + ex.Message, "SVG öffnen", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (version != _loadVersion) return;
            SetBusy(false);
            if (drawing.Paths.Count == 0)
            {
                SetStatus("Keine Flächen oder Linien gefunden.");
                MessageBox.Show(this, "In \"" + path + "\" wurden keine sichtbaren Flächen oder Linien gefunden.", "SVG öffnen", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _drawing = drawing;
            _drawingPath = path;
            _ui.LastBoard = path;
            _ui.TrySave(UiStatePath);
            // Eine Farbe, die es in dieser Datei nicht gibt, würde nichts auswählen: dann wieder alle.
            foreach (SvgOperation operation in Enum.GetValues(typeof(SvgOperation)))
            {
                var target = _settings.For(operation);
                var property = target.GetType().GetProperty("Color");
                if (property.GetValue(target) is string color && color != SvgSettings.AllColors && !drawing.Colors.Contains(color, StringComparer.OrdinalIgnoreCase))
                    property.SetValue(target, SvgSettings.AllColors);
            }
            SaveSettings();
            _lastSaveFolder = _ui.SaveFolders.TryGetValue(path, out var folder) && Directory.Exists(folder) ? folder : null;
            OpenFolderButton.Visibility = Visibility.Collapsed;
            foreach (var item in _items) { item.IsSaved = false; item.Output = null; item.GCode = null; item.Moves = null; }

            BoardName.Text = drawing.Name;
            UpdateDrawingInfo();
            UpdateMachineText();
            SaveAllButton.IsEnabled = true;
            StepList.SelectedIndex = 0;
            SetStatus("Geladen: " + path);
            RecomputeAll();
            ShowDetail(_items[0]);
        }

        private void UpdateDrawingInfo()
        {
            if (_drawing == null) return;
            var placed = Placed();
            var b = placed?.Bounds ?? _drawing.Bounds;
            int fills = _drawing.Paths.Count(p => p.IsFill), lines = _drawing.Paths.Count - fills;
            BoardInfo.Text = b.Width.ToString("0.0", De) + " × " + b.Height.ToString("0.0", De) + " mm · "
                + fills + " Flächen · " + lines + " Linien · " + _drawing.Colors.Count + (_drawing.Colors.Count == 1 ? " Farbe" : " Farben")
                + " · Material " + _settings.Placement.MaterialHeight.ToString("0.##", De) + " mm";
            BoardWarning.Visibility = Visibility.Collapsed;
        }

        /// <summary>Das Motiv auf der Maschine, oder null bei ungültiger Größe.</summary>
        private VectorDrawing Placed()
        {
            try { return SvgPlanner.Place(_drawing, _settings.Placement); }
            catch (ArgumentException) { return null; }
        }

        private void SaveSettings()
        {
            try
            {
                _settings.Save(SettingsPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                SetStatus("Einstellungen konnten nicht gespeichert werden: " + ex.Message);
            }
        }

        private void RestoreWindow()
        {
            if (_ui.Width is double w && _ui.Height is double h && _ui.Left is double l && _ui.Top is double t)
            {
                var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
                if (screen.IntersectsWith(new Rect(l, t, w, h)) && w >= MinWidth && h >= MinHeight)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    Left = l;
                    Top = t;
                    Width = w;
                    Height = h;
                }
            }
            if (_ui.Maximized) WindowState = WindowState.Maximized;
        }

        private void SaveWindow()
        {
            var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            _ui.Left = bounds.Left;
            _ui.Top = bounds.Top;
            _ui.Width = bounds.Width;
            _ui.Height = bounds.Height;
            _ui.Maximized = WindowState == WindowState.Maximized;
            _ui.TrySave(UiStatePath);
        }

        // ---------- Berechnung ----------

        private void RecomputeAll() => Recompute(_items.Where(i => !i.IsOverview));

        private void Recompute(IEnumerable<OperationItem> items)
        {
            if (_drawing == null) return;
            // Berechnet wird mit einer Kopie der Einstellungen, damit während der Rechnung weiter bearbeitet werden kann.
            var settings = _settings.Clone();
            var drawing = _drawing;
            var profile = Profile;
            foreach (var item in items.ToList())
            {
                if (!item.Enabled && !ReferenceEquals(StepList.SelectedItem, item))
                {
                    // Abgewählte Bearbeitungen erst rechnen, wenn sie angeklickt oder wieder angehakt werden.
                    _computeVersion[item] = (_computeVersion.TryGetValue(item, out int v) ? v : 0) + 1;
                    item.Output = null;
                    item.GCode = null;
                    item.Moves = null;
                    item.Error = null;
                    item.IsBusy = false;
                    item.Summary = "abgewählt – wird beim Anklicken berechnet";
                    continue;
                }
                _ = ComputeAsync(item, drawing, settings, profile);
            }
            UpdateBusy();
            UpdateTotals();
        }

        private async Task ComputeAsync(OperationItem item, VectorDrawing drawing, SvgSettings settings, MachineProfile profile)
        {
            int version = _computeVersion.TryGetValue(item, out int v) ? v + 1 : 1;
            _computeVersion[item] = version;
            if (!_items.Any(i => i.IsBusy)) _computeTime.Restart();
            item.IsBusy = true;
            item.Error = null;
            item.Summary = "wird berechnet …";
            item.IsSaved = false;
            UpdateBusy();
            try
            {
                int lastPercent = -1;
                var progress = new Progress<double>(f =>
                {
                    int percent = Math.Min(99, (int)(f * 100));
                    if (percent == lastPercent || _computeVersion[item] != version || !item.IsBusy) return;
                    lastPercent = percent;
                    item.Summary = $"wird berechnet … {percent} %";
                });
                var operation = item.Operation.Value;
                var (output, gcode, moves) = await Task.Run(() =>
                {
                    var placed = SvgPlanner.Place(drawing, settings.Placement);
                    var o = SvgPlanner.Plan(placed, settings, operation, progress);
                    return (o, o.IsEmpty ? null : o.BuildGCode(profile), o.IsEmpty ? null : o.Simulate(profile));
                });
                if (_computeVersion[item] != version) return;
                item.Output = output;
                item.GCode = gcode;
                item.Moves = moves;
                item.MoveTimes = moves == null ? null : CumulativeTimes(moves);
                item.Summary = item.ToolText + (gcode != null ? " · " + Duration(gcode.Statistics.EstimatedSeconds) : "") + " · " + output.Summary;
            }
            catch (Exception ex)
            {
                if (_computeVersion[item] != version) return;
                item.Output = null;
                item.GCode = null;
                item.Moves = null;
                item.Summary = "";
                item.Error = ex.Message;
            }
            item.IsBusy = false;
            UpdateBusy();
            UpdateTotals();
            if (ReferenceEquals(StepList.SelectedItem, item))
                ShowDetail(item, keepView: true);
        }

        private void UpdateBusy()
        {
            bool busy = _items.Any(i => i.IsBusy);
            SetBusy(busy);
            if (!busy && _drawing != null)
                SetStatus(_lastSaveFolder != null ? StatusText.Text : "Fertig berechnet in " + _computeTime.Elapsed.TotalSeconds.ToString("0.0", De) + " s.");
            else if (busy) SetStatus("Berechne Werkzeugwege …");
        }

        private void UpdateTotals()
        {
            var active = _items.Where(i => !i.IsOverview && i.Enabled).ToList();
            double seconds = active.Where(i => i.GCode != null).Sum(i => i.GCode.Statistics.EstimatedSeconds);
            TotalText.Text = active.Count + (active.Count == 1 ? " Bearbeitung aktiv" : " Bearbeitungen aktiv")
                + (seconds > 0 ? " · zusammen " + Duration(seconds) : "");
        }

        private static string Duration(double seconds)
        {
            if (seconds < 60) return "unter 1 min";
            int minutes = (int)Math.Round(seconds / 60);
            return minutes < 60 ? "ca. " + minutes + " min" : "ca. " + minutes / 60 + " h " + (minutes % 60).ToString("00") + " min";
        }

        // ---------- Auswahl, Formular und Vorschau ----------

        private void StepList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            var item = StepList.SelectedItem as OperationItem;
            if (item != null && !item.IsOverview && item.Output == null && !item.IsBusy && !item.HasError)
                Recompute(new[] { item });
            ShowDetail(item);
        }

        private string FileName(OperationItem item) =>
            (_drawing?.Name ?? "svg") + "_" + item.FileStem + (item.GCode?.Extension ?? Profile.FileExtensionFor(item.Tool));

        private void ShowDetail(OperationItem item, bool keepView = false)
        {
            SharedHint.Visibility = Visibility.Collapsed;
            if (item == null)
            {
                DetailTitle.Text = "Willkommen";
                DetailSubtitle.Text = "Zum Start eine SVG-Grafik öffnen.";
                DetailIcon.Data = Icons.Vector;
                InstructionText.Text = OperationItem.Overview().Instructions;
                FormHost.Content = null;
                DetailStats.Text = "";
                SaveStepButton.IsEnabled = false;
                if (!keepView) { Preview.ClearLayers(); Preview.ZoomToFit(Bounds2D.Empty); }
                return;
            }

            DetailTitle.Text = item.Title;
            DetailIcon.Data = item.Icon;
            InstructionText.Text = item.Instructions;
            if (item.IsOverview)
            {
                DetailSubtitle.Text = "Lage auf der Maschine und Material";
                var b = _drawing == null ? Bounds2D.Empty : Placed()?.Bounds ?? Bounds2D.Empty;
                DetailStats.Text = b.IsEmpty ? "" : "X " + b.MinX.ToString("0.0", De) + " … " + b.MaxX.ToString("0.0", De)
                    + " · Y " + b.MinY.ToString("0.0", De) + " … " + b.MaxY.ToString("0.0", De) + " mm";
                SaveStepButton.IsEnabled = false;
            }
            else
            {
                DetailSubtitle.Text = item.ToolText + " · " + FileName(item);
                DetailStats.Text = Stats(item);
                SaveStepButton.IsEnabled = item.GCode != null && !item.IsBusy;
            }

            if (!keepView || FormHost.Tag != (object)item)
            {
                object target = item.IsOverview ? _settings.Placement : _settings.For(item.Operation.Value);
                var colors = new List<string> { SvgSettings.AllColors };
                if (_drawing != null) colors.AddRange(_drawing.Colors);
                var form = new PropertyForm(target, new Dictionary<string, IReadOnlyList<string>> { ["Color"] = colors });
                form.Changed += (s, e) => OnSettingsChanged(item);
                FormHost.Content = form;
                FormHost.Tag = item;
            }
            ShowPreview(item, keepView);
        }

        private string Stats(OperationItem item)
        {
            if (item.HasError) return "Fehler: " + item.Error;
            if (_drawing == null) return "";
            if (item.IsBusy || item.Output == null) return "Wird berechnet …";
            if (item.GCode == null) return "Nichts zu tun: keine passenden Flächen oder Linien.";
            var s = item.GCode.Statistics;
            return item.GCode.Lines.Count.ToString("N0", De) + " Zeilen · " + Duration(s.EstimatedSeconds) + "\n"
                + "X " + s.MinX.ToString("0.0", De) + " … " + s.MaxX.ToString("0.0", De)
                + " · Y " + s.MinY.ToString("0.0", De) + " … " + s.MaxY.ToString("0.0", De) + " mm";
        }

        private void OnSettingsChanged(OperationItem item)
        {
            SaveSettings();
            if (item.IsOverview)
            {
                // Lage, Größe und Material gelten für alle Bearbeitungen.
                RecomputeAll();
                UpdateDrawingInfo();
                ShowDetail(item, keepView: true);
            }
            else
            {
                Recompute(new[] { item });
                ShowDetail(item, keepView: true);
            }
        }

        private void ShowPreview(OperationItem item, bool keepView)
        {
            if (_drawing == null) return;
            var placed = Placed();
            Preview.ClearLayers();
            var muted = Drawing.Color.FromArgb(90, 96, 106);
            if (placed == null)
            {
                UpdatePlayback(null, false);
                return;
            }

            if (item.IsOverview)
            {
                // Jede Farbe der Grafik in ihrer eigenen Farbe; sehr dunkle aufgehellt, damit sie auf dem dunklen Grund sichtbar sind.
                // Füllungen gefüllt wie in der SVG, Linien als Linien.
                foreach (var color in placed.Colors)
                {
                    bool Same(DrawingPath p) => string.Equals(p.Color, color, StringComparison.OrdinalIgnoreCase);
                    var visible = Visible(color);
                    var fills = SvgPlanner.Fills(placed, color);
                    var strokes = placed.Paths.Where(p => !p.IsFill && Same(p)).SelectMany(p => p.Subpaths).ToList();
                    if (fills.Count > 0)
                    {
                        Preview.AddAreas(fills, Drawing.Color.FromArgb(150, visible), movable: true);
                        Preview.AddPolylines(PolygonOperations.ToClosedPolylines(fills), visible, 0, movable: true);
                    }
                    if (strokes.Count > 0)
                        Preview.AddPolylines(strokes, visible, 0, movable: true);
                    string kind = fills.Count > 0 && strokes.Count > 0 ? "Flächen und Linien" : fills.Count > 0 ? "Flächen" : "Linien";
                    Preview.AddLegend(color + " (" + kind + ")", visible);
                }
            }
            else if (item.Output != null)
            {
                var output = item.Output;
                AddLines(output.Context, muted, 0, "Motiv zur Orientierung", movable: true);
                var color = ToDrawing(item.Color);
                bool milled = output.Tool == Tool.Spindle;
                var c = milled ? Drawing.Color.FromArgb(150, color) : Drawing.Color.FromArgb(255, color);
                AddLines(output.Paths, c, (float)output.LineWidth, milled ? "Fräsbahnen (Fräserbreite)" : "Laserbahnen (Linienbreite)", movable: true, toolpath: true);
                if (output.Tabs.Count > 0)
                    AddLines(output.Tabs, Drawing.Color.FromArgb(245, 245, 245), (float)output.LineWidth, "Haltestege", movable: true, toolpath: true);
            }
            else
            {
                AddLines(SvgPlanner.Context(placed), muted, 0, "Motiv zur Orientierung", movable: true);
            }
            AddOrigin(placed.Bounds);
            Preview.MovableBounds = placed.Bounds;
            UpdatePlayback(item, keepView);

            if (!keepView)
            {
                var fit = placed.Bounds.Include(new Point2D(0, 0));
                if (item.Output != null) fit = fit.Include(Bounds2D.Of(item.Output.Paths.SelectMany(l => l.Points)));
                Preview.ZoomToFit(fit.Inflate(5));
            }
        }

        /// <summary>Nullpunkt der Maschine als kleines Achsenkreuz.</summary>
        private void AddOrigin(Bounds2D bounds)
        {
            double size = Math.Max(5, Math.Max(bounds.Width, bounds.Height) * 0.08);
            var axes = new[]
            {
                new Polyline(new[] { new Point2D(0, 0), new Point2D(size, 0) }),
                new Polyline(new[] { new Point2D(0, 0), new Point2D(0, size) }),
            };
            var color = Drawing.Color.FromArgb(165, 108, 240);
            Preview.AddPolylines(axes, color);
            Preview.AddLegend("Nullpunkt (X, Y)", color);
        }

        private static Drawing.Color Visible(string hex)
        {
            var c = Drawing.ColorTranslator.FromHtml(hex);
            // Schwarz und fast Schwarz als Hellgrau, andere dunkle Farben zur Hälfte mit Weiß gemischt: Der Farbton bleibt erkennbar.
            if (Math.Max(c.R, Math.Max(c.G, c.B)) < 70) return Drawing.Color.FromArgb(220, 220, 225);
            double luminance = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
            if (luminance >= 110) return c;
            return Drawing.Color.FromArgb((c.R + 255) / 2, (c.G + 255) / 2, (c.B + 255) / 2);
        }

        private OperationItem _playbackItem;

        private void UpdatePlayback(OperationItem item, bool keepPosition)
        {
            var moves = item?.Moves;
            if (item == null || item.IsOverview || moves == null || moves.Count == 0)
            {
                PlaybackBar.Visibility = Visibility.Collapsed;
                _playbackItem = null;
                return;
            }
            var color = ToDrawing(item.Color);
            Preview.SetPlayback(moves.Select(m => new GdiRender.GdiRenderControl.PlaybackMove(m.From, m.To, (m.LaserOn || m.SpindleOn) && !m.Rapid)).ToList(),
                Drawing.Color.FromArgb(255, Math.Min(255, color.R + 40), Math.Min(255, color.G + 40), Math.Min(255, color.B + 40)),
                (float)(item.Output?.LineWidth ?? 0));
            bool same = keepPosition && ReferenceEquals(_playbackItem, item) && PlaybackSlider.Maximum == moves.Count;
            double position = same ? PlaybackSlider.Value : moves.Count;
            _playbackItem = item;
            PlaybackSlider.Maximum = moves.Count;
            PlaybackSlider.Value = position;
            Preview.PlaybackPosition = (int)position;
            PlaybackBar.Visibility = Visibility.Visible;
            UpdatePlaybackText();
        }

        private void PlaybackSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_playbackItem?.Moves == null) return;
            Preview.PlaybackPosition = (int)Math.Round(PlaybackSlider.Value);
            UpdatePlaybackText();
        }

        private void UpdatePlaybackText()
        {
            var moves = _playbackItem?.Moves;
            if (moves == null) { PlaybackText.Text = ""; return; }
            int n = (int)Math.Round(PlaybackSlider.Value);
            double total = _playbackItem.MoveTimes[^1];
            if (n == 0)
            {
                PlaybackText.Text = "Start · 0 / " + moves.Count.ToString("N0", De);
                return;
            }
            var m = moves[n - 1];
            string state = m.Rapid || !(m.LaserOn || m.SpindleOn) ? "Leerfahrt" : m.Tool == Tool.Laser ? "Laser an " : "Spindel  ";
            PlaybackText.Text = n.ToString("N0", De) + " / " + moves.Count.ToString("N0", De) + " · " + state
                + " · X " + m.To.X.ToString("0.00", De) + " Y " + m.To.Y.ToString("0.00", De)
                + (m.Tool == Tool.Spindle ? " Z " + m.Z.ToString("0.00", De) : "")
                + " · " + Clock(_playbackItem.MoveTimes[n - 1]) + " / " + Clock(total);
        }

        private static string Clock(double seconds)
        {
            var t = TimeSpan.FromSeconds(seconds);
            return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        }

        private static double[] CumulativeTimes(IReadOnlyList<SimulatedMove> moves)
        {
            var times = new double[moves.Count];
            double sum = 0;
            for (int i = 0; i < moves.Count; i++)
            {
                var m = moves[i];
                double dx = m.To.X - m.From.X, dy = m.To.Y - m.From.Y;
                if (m.Feed > 0) sum += Math.Sqrt(dx * dx + dy * dy) / m.Feed * 60;
                times[i] = sum;
            }
            return times;
        }

        /// <summary>Das Motiv wurde in der Vorschau verschoben.</summary>
        private void OnDrawingMoved(Point2D delta)
        {
            if (_drawing == null) return;
            _settings.Placement.OffsetX = Math.Round(_settings.Placement.OffsetX + delta.X, 1);
            _settings.Placement.OffsetY = Math.Round(_settings.Placement.OffsetY + delta.Y, 1);
            SaveSettings();
            UpdateDrawingInfo();
            RecomputeAll();
            var item = StepList.SelectedItem as OperationItem;
            if (item != null)
            {
                if (item.IsOverview) FormHost.Tag = null;
                ShowDetail(item, keepView: true);
            }
        }

        private void AddLines(IReadOnlyList<Polyline> lines, Drawing.Color color, float width, string legend, bool movable = false, bool toolpath = false)
        {
            if (lines.Count == 0) return;
            Preview.AddPolylines(lines, color, width, movable, toolpath);
            Preview.AddLegend(legend, Drawing.Color.FromArgb(255, color));
        }

        private static Drawing.Color ToDrawing(System.Windows.Media.Color c) => Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);

        // ---------- Speichern ----------

        private string DefaultOutputFolder() =>
            _drawingPath == null ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : Path.GetDirectoryName(_drawingPath);

        private void RememberSaveFolder(string folder)
        {
            _lastSaveFolder = folder;
            if (_drawingPath != null) _ui.SaveFolders[_drawingPath] = folder;
            _ui.TrySave(UiStatePath);
        }

        private void SaveStep_Click(object sender, RoutedEventArgs e)
        {
            if (!(StepList.SelectedItem is OperationItem item) || item.GCode == null) return;
            string folder = _lastSaveFolder ?? DefaultOutputFolder();
            var dialog = new SaveFileDialog
            {
                Title = "G-Code speichern",
                FileName = FileName(item),
                Filter = "G-Code (*" + item.GCode.Extension + ")|*" + item.GCode.Extension + "|Alle Dateien|*.*",
                InitialDirectory = Directory.Exists(folder) ? folder : null,
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                item.GCode.SaveTo(dialog.FileName);
                RememberSaveFolder(Path.GetDirectoryName(dialog.FileName));
                OpenFolderButton.Visibility = Visibility.Visible;
                item.IsSaved = true;
                SetStatus("Gespeichert: " + dialog.FileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ShowError("G-Code konnte nicht gespeichert werden", ex);
            }
        }

        private void SaveAll_Click(object sender, RoutedEventArgs e)
        {
            if (_items.Any(i => i.IsBusy))
            {
                MessageBox.Show(this, "Die Werkzeugwege werden noch berechnet. Bitte kurz warten.", "Speichern", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var active = _items.Where(i => !i.IsOverview && i.Enabled).ToList();
            var failed = active.Where(i => i.HasError).ToList();
            if (failed.Count > 0)
            {
                MessageBox.Show(this, "Diese Bearbeitungen haben Fehler:\n" + string.Join("\n", failed.Select(i => i.Title + ": " + i.Error)),
                    "Speichern", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var dialog = new OpenFolderDialog { Title = "Ordner für den G-Code wählen" };
            string folder = _lastSaveFolder ?? DefaultOutputFolder();
            if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
            if (dialog.ShowDialog(this) != true) return;

            var written = new List<string>();
            try
            {
                foreach (var item in active.Where(i => i.GCode != null))
                {
                    string path = Path.Combine(dialog.FolderName, FileName(item));
                    item.GCode.SaveTo(path);
                    written.Add(Path.GetFileName(path));
                    item.IsSaved = true;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ShowError("G-Code konnte nicht gespeichert werden", ex);
            }
            RememberSaveFolder(dialog.FolderName);
            OpenFolderButton.Visibility = Visibility.Visible;
            SetStatus(written.Count + " Dateien gespeichert in " + dialog.FolderName + ": " + string.Join(", ", written));
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            if (_lastSaveFolder != null && Directory.Exists(_lastSaveFolder))
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _lastSaveFolder + "\"") { UseShellExecute = true });
        }

        // ---------- Allgemein ----------

        private void SetStatus(string text) => StatusText.Text = text;

        private void SetBusy(bool busy) => BusyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;

        private void ShowError(string message, Exception ex)
        {
            MessageBox.Show(this, message + ":\n" + ex.Message, "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
