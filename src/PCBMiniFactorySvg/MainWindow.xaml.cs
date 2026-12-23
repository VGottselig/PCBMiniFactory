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
    /// SVG-Grafik lasern oder fräsen: Schritte links in ihrer Reihenfolge, Vorschau mit einfachem Zeichnen in der Mitte,
    /// Einstellungen rechts. Maschinenprofile teilt sie mit der Platinen-App, die Einstellungen liegen in svg.json.
    /// </summary>
    public partial class MainWindow : Window
    {
        private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
        private static readonly string SettingsPath = Path.Combine(MachineLibrary.DefaultRoot, "svg.json");
        private static readonly string UiStatePath = Path.Combine(MachineLibrary.DefaultRoot, "svg-ui.json");
        private readonly UiState _ui = UiState.Load(UiStatePath, null);

        private readonly ObservableCollection<StepItem> _items = new ObservableCollection<StepItem>();
        private static readonly string DraftPath = Path.Combine(MachineLibrary.DefaultRoot, "svg-entwurf.svg");
        private static readonly string DraftSourcePath = Path.Combine(MachineLibrary.DefaultRoot, "svg-entwurf.txt");
        private readonly SvgSettings _settings = SvgSettings.LoadOrDefault(SettingsPath);
        private readonly Dictionary<StepItem, int> _computeVersion = new Dictionary<StepItem, int>();
        private readonly Stopwatch _computeTime = new Stopwatch();
        private MachineLibrary _machines;
        private VectorDrawing _drawing;
        private string _drawingPath;
        private string _lastSaveFolder;
        private int _loadVersion;

        public MainWindow()
        {
            InitializeComponent();
            StepList.ItemsSource = _items;
            Preview.EmptyText = "SVG-Datei hierher ziehen\noder oben „SVG öffnen …“ wählen\noder mit „Neu“ selbst zeichnen";
            InitEditor();
            foreach (SvgOperation operation in Enum.GetValues(typeof(SvgOperation)))
            {
                var menuItem = new System.Windows.Controls.MenuItem { Header = StepItem.GroupOf(operation) + ": " + StepItem.NameOf(operation) };
                menuItem.Click += (s, e) => AddStep(SvgStep.Create(operation));
                AddStepMenu.Items.Add(menuItem);
            }
            RestoreWindow();
            Closing += (s, e) =>
            {
                // Ein Feld, das gerade bearbeitet wird, übernimmt seinen Wert beim Verlassen; so geht beim Schließen nichts verloren.
                System.Windows.Input.Keyboard.ClearFocus();
                SaveWindow();
            };
            // Erst wenn wirklich geschlossen wird, sonst bliebe der Drucker für andere belegt.
            Closed += (s, e) => Connection.Shutdown();
            Connection.HeadMoved += position => Preview.HeadPosition = position;
            Connection.OriginChanged += origin => { _bedOrigin = origin; if (!_machineBusy) ShowBedPhoto(); ShowLimits(); };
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
                if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0 && ConfirmDiscard())
                    await LoadDrawing(paths[0]);
            };
            // Die Vorschau ist ein WinForms-Steuerelement und bekommt die WPF-Ereignisse nicht; Ablegen geht dort direkt.
            Preview.BoardMoved += (s, delta) => OnDrawingMoved(delta);
            Preview.AllowDrop = true;
            Preview.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(System.Windows.Forms.DataFormats.FileDrop) ? System.Windows.Forms.DragDropEffects.Copy : System.Windows.Forms.DragDropEffects.None;
            Preview.DragDrop += async (s, e) =>
            {
                if (e.Data.GetData(System.Windows.Forms.DataFormats.FileDrop) is string[] paths && paths.Length > 0 && ConfirmDiscard())
                    await LoadDrawing(paths[0]);
            };

            Loaded += async (s, e) =>
            {
                string start = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault();
                if (start == null && RestoreDraft()) return;
                start ??= _ui.LastBoard;
                if (!string.IsNullOrEmpty(start) && File.Exists(start))
                    await LoadDrawing(start);
            };
        }

        private MachineProfile Profile => _machines.Selected ?? MachineProfile.Default;

        private void CreateItems()
        {
            _items.Add(StepItem.Overview());
            foreach (var step in _settings.Steps)
                _items.Add(NewItem(step));
            Renumber();
        }

        private StepItem NewItem(SvgStep step)
        {
            var item = StepItem.For(step);
            item.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName != nameof(StepItem.Enabled)) return;
                SaveSettings();
                if (item.Enabled && item.Output == null && !item.IsBusy) Recompute(new[] { item });
                UpdateTotals();
            };
            return item;
        }

        private void Renumber()
        {
            int n = 0;
            foreach (var item in _items.Where(i => !i.IsOverview)) item.Number = ++n;
            UpdateStepButtons();
        }

        // ---------- Schritte: anlegen, kopieren, verschieben, entfernen ----------

        private void AddStep_Click(object sender, RoutedEventArgs e)
        {
            AddStepMenu.PlacementTarget = AddStepButton;
            AddStepMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            AddStepMenu.IsOpen = true;
        }

        private void AddStep(SvgStep step)
        {
            var current = StepList.SelectedItem as StepItem;
            int index = current != null && !current.IsOverview ? _items.IndexOf(current) + 1 : _items.Count;
            _settings.Steps.Insert(index - 1, step);
            var item = NewItem(step);
            _items.Insert(index, item);
            Renumber();
            SaveSettings();
            StepList.SelectedItem = item;
            UpdateTotals();
        }

        private void CopyStep_Click(object sender, RoutedEventArgs e)
        {
            if (StepList.SelectedItem is StepItem item && !item.IsOverview)
                AddStep(item.Step.Clone());
        }

        private void MoveUp_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);

        private void MoveDown_Click(object sender, RoutedEventArgs e) => MoveSelected(+1);

        private void MoveSelected(int direction)
        {
            if (!(StepList.SelectedItem is StepItem item) || item.IsOverview) return;
            int index = _items.IndexOf(item), target = index + direction;
            if (target < 1 || target >= _items.Count) return;
            _items.Move(index, target);
            _settings.Steps.RemoveAt(index - 1);
            _settings.Steps.Insert(target - 1, item.Step);
            Renumber();
            SaveSettings();
            StepList.SelectedItem = item;
            ShowDetail(item, keepView: true);
        }

        private void RemoveStep_Click(object sender, RoutedEventArgs e)
        {
            if (!(StepList.SelectedItem is StepItem item) || item.IsOverview) return;
            if (MessageBox.Show(this, "Schritt " + item.Number + " „" + item.Title + "“ (" + item.Detail + ") entfernen?", "Schritt entfernen",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            int index = _items.IndexOf(item);
            _computeVersion.Remove(item);
            _settings.Steps.Remove(item.Step);
            _items.Remove(item);
            Renumber();
            SaveSettings();
            StepList.SelectedIndex = Math.Min(index, _items.Count - 1);
            UpdateTotals();
            UpdateBusy();
        }

        private void UpdateStepButtons()
        {
            var item = StepList.SelectedItem as StepItem;
            bool step = item != null && !item.IsOverview;
            int index = item == null ? -1 : _items.IndexOf(item);
            CopyStepButton.IsEnabled = step;
            RemoveStepButton.IsEnabled = step;
            UpButton.IsEnabled = step && index > 1;
            DownButton.IsEnabled = step && index < _items.Count - 1;
        }

        private void MaterialTest_Click(object sender, RoutedEventArgs e) =>
            new MaterialTestWindow(Profile, Connection) { Owner = this }.ShowDialog();

        private void Presets_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new PresetWindow(_settings, SaveSettings) { Owner = this };
            dialog.ShowDialog();
            foreach (var item in _items) item.Refresh();
            RecomputeAll();
            FormHost.Tag = null;
            ShowDetail(StepList.SelectedItem as StepItem, keepView: true);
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
            UpdateOctoPrintButton();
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
            ShowDetail(StepList.SelectedItem as StepItem, keepView: true);
        }

        // ---------- Laden ----------

        private async void Open_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "SVG-Grafik öffnen",
                Filter = "SVG-Grafik (*.svg)|*.svg|Alle Dateien|*.*",
            };
            if (_drawingPath != null && Directory.Exists(Path.GetDirectoryName(_drawingPath))) dialog.InitialDirectory = Path.GetDirectoryName(_drawingPath);
            if (dialog.ShowDialog(this) != true) return;
            if (!ConfirmDiscard()) return;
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
            _dirty = false;
            UndoButton.IsEnabled = false;
            _ui.LastBoard = path;
            _ui.TrySave(UiStatePath);
            // Eine Farbe, die es in dieser Datei nicht gibt, würde nichts auswählen: dann wieder alle.
            foreach (var step in _settings.Steps)
            {
                var target = step.Settings;
                if (target.Color != SvgSettings.AllColors && !drawing.Colors.Contains(target.Color, StringComparer.OrdinalIgnoreCase))
                    target.Color = SvgSettings.AllColors;
            }
            foreach (var item in _items) item.Refresh();
            DiscardDraft();
            _undo.Clear();
            ClearSelection();
            SaveSettings();
            _lastSaveFolder = _ui.SaveFolders.TryGetValue(path, out var folder) && Directory.Exists(folder) ? folder : null;
            OpenFolderButton.Visibility = Visibility.Collapsed;
            foreach (var item in _items) { item.IsSaved = false; item.Output = null; item.GCode = null; item.Moves = null; }

            BoardName.Text = drawing.Name;
            UpdateColorChoices(CurrentColor);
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
            if (b.IsEmpty)
            {
                BoardInfo.Text = "Noch leer · Material " + _settings.Placement.MaterialHeight.ToString("0.##", De) + " mm";
                BoardWarning.Visibility = Visibility.Collapsed;
                return;
            }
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
            PhotoBrightness.Value = Math.Clamp(_ui.PhotoBrightness ?? 75, PhotoBrightness.Minimum, PhotoBrightness.Maximum);
            // Der Startwert aus dem XAML löst das Ereignis aus, bevor es die Vorschau gibt.
            Preview.BackgroundBrightness = PhotoBrightness.Value / 100;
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

        private void Recompute(IEnumerable<StepItem> items)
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
                _ = ComputeAsync(item, drawing, settings, item.Step.Clone(), profile);
            }
            UpdateBusy();
            UpdateTotals();
        }

        private async Task ComputeAsync(StepItem item, VectorDrawing drawing, SvgSettings settings, SvgStep step, MachineProfile profile)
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
                var (output, gcode, moves) = await Task.Run(() =>
                {
                    var placed = SvgPlanner.Place(drawing, settings.Placement);
                    var o = SvgPlanner.Plan(placed, step, settings, progress);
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
            {
                SetStatus(_measureResult ?? (_lastSaveFolder != null ? StatusText.Text : "Fertig berechnet in " + _computeTime.Elapsed.TotalSeconds.ToString("0.0", De) + " s."));
                _measureResult = null;
            }
            else if (busy) SetStatus("Berechne Werkzeugwege …");
        }

        private void UpdateTotals()
        {
            var active = _items.Where(i => !i.IsOverview && i.Enabled).ToList();
            double seconds = active.Where(i => i.GCode != null).Sum(i => i.GCode.Statistics.EstimatedSeconds);
            int files = active.Count == 0 ? 0 : SvgPlanner.Programs(active.Select(i => i.Tool).ToList(), Profile).Count;
            TotalText.Text = active.Count + (active.Count == 1 ? " Schritt aktiv" : " Schritte aktiv")
                + (seconds > 0 ? " · zusammen " + Duration(seconds) : "")
                + (files > 1 ? " · " + files + " Dateien (Werkzeugwechsel)" : files == 1 ? " · eine Datei" : "");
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
            var item = StepList.SelectedItem as StepItem;
            UpdateStepButtons();
            if (item != null && !item.IsOverview && item.Output == null && !item.IsBusy && !item.HasError)
                Recompute(new[] { item });
            ShowDetail(item);
        }

        private string FileName(StepItem item) =>
            (_drawing?.Name ?? "svg") + "_" + item.FileStem + (item.GCode?.Extension ?? Profile.FileExtensionFor(item.Tool));

        /// <summary>Zeichnen, Löschen und Rückgängig gibt es nur in „Motiv und Lage“ (oder vor dem ersten Öffnen).</summary>
        private bool CanEdit => !(StepList.SelectedItem is StepItem current) || current.IsOverview;

        private void ShowDetail(StepItem item, bool keepView = false)
        {
            SharedHint.Visibility = Visibility.Collapsed;
            EditBar.Visibility = item == null || item.IsOverview ? Visibility.Visible : Visibility.Collapsed;
            UpdateStepButtons();
            if (item == null)
            {
                DetailTitle.Text = "Willkommen";
                DetailSubtitle.Text = "Zum Start eine SVG-Grafik öffnen.";
                DetailIcon.Data = Icons.Vector;
                InstructionText.Text = StepItem.Overview().Instructions;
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
                DetailSubtitle.Text = "Schritt " + item.Number + " · " + item.ToolText + " · " + FileName(item);
                DetailStats.Text = Stats(item);
                SaveStepButton.IsEnabled = item.GCode != null && !item.IsBusy;
            }

            if (!keepView || FormHost.Tag != (object)item)
            {
                object target = item.IsOverview ? _settings.Placement : item.Step.Settings;
                var colors = new List<string> { SvgSettings.AllColors };
                if (_drawing != null) colors.AddRange(_drawing.Colors);
                var choices = new Dictionary<string, IReadOnlyList<string>> { ["Color"] = colors };
                if (!item.IsOverview)
                {
                    var presets = new List<string> { SvgPreset.Custom };
                    presets.AddRange(_settings.Presets.Where(p => p.Tool == item.Step.Tool).Select(p => p.Name));
                    choices["Preset"] = presets;
                }
                // Nur anbieten, was die gewählte Maschine kann.
                var hidden = new List<string>();
                if (!Profile.CanMoveLaserFocus()) hidden.Add(nameof(SvgLaserLineSettings.Thickness));
                if (!Profile.CanChooseLaserPowerMode()) hidden.Add(nameof(SvgLaserLineSettings.ConstantPower));
                var form = new PropertyForm(target, choices, hidden);
                form.Changed += (s, e) => OnSettingsChanged(item);
                FormHost.Content = form;
                FormHost.Tag = item;
            }
            ShowPreview(item, keepView);
        }

        private string Stats(StepItem item)
        {
            if (item.HasError) return "Fehler: " + item.Error;
            if (_drawing == null) return "";
            if (item.IsBusy || item.Output == null) return "Wird berechnet …";
            if (item.GCode == null) return "Nichts zu tun: keine passenden Flächen oder Linien.";
            var s = item.GCode.Statistics;
            string text = item.GCode.Lines.Count.ToString("N0", De) + " Zeilen · " + Duration(s.EstimatedSeconds) + "\n"
                + "X " + s.MinX.ToString("0.0", De) + " … " + s.MaxX.ToString("0.0", De)
                + " · Y " + s.MinY.ToString("0.0", De) + " … " + s.MaxY.ToString("0.0", De) + " mm";
            if (item.Step.Settings is SvgLaserLineSettings lines && lines.Passes > 1 && lines.Thickness > 0 && Profile.LaserFocusHeight != null)
            {
                text += "\nFokus je Durchgang " + (lines.Thickness / lines.Passes).ToString("0.###", De) + " mm tiefer, Z " + string.Join(" → ",
                        SvgPlanner.FocusPasses(Array.Empty<Polyline>(), lines.Passes, lines.Thickness, _settings.Placement.MaterialHeight)
                            .Select(p => (Profile.LaserFocusHeight.Value + p.MaterialHeight).ToString("0.##", De)));
            }
            return text;
        }

        private void OnSettingsChanged(StepItem item)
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
                item.Refresh();
                Recompute(new[] { item });
                ShowDetail(item, keepView: true);
            }
        }

        private void ShowPreview(StepItem item, bool keepView)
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
            // Verschieben und Zeichnen nur in „Motiv und Lage“; die Schritte zeigen nur, was gefahren wird.
            Preview.MovableBounds = item.IsOverview && MoveTool.IsChecked == true ? placed.Bounds : Bounds2D.Empty;
            Preview.EditMode = item.IsOverview && MoveTool.IsChecked != true;
            if (item.IsOverview) UpdateSelectionOverlay(default);
            else Preview.SetOverlay(null, null, default);
            UpdatePlayback(item, keepView);

            if (!keepView)
            {
                var fit = placed.Bounds.IsEmpty ? new Bounds2D(0, 0, 100, 100) : placed.Bounds.Include(new Point2D(0, 0));
                if (item.Output != null) fit = fit.Include(Bounds2D.Of(item.Output.Paths.SelectMany(l => l.Points)));
                Preview.ZoomToFit(fit.Inflate(5));
            }
        }

        /// <summary>Nullpunkt der Maschine als kleines Achsenkreuz.</summary>
        private void AddOrigin(Bounds2D bounds)
        {
            double size = bounds.IsEmpty ? 5 : Math.Max(5, Math.Max(bounds.Width, bounds.Height) * 0.08);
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

        private StepItem _playbackItem;

        private void UpdatePlayback(StepItem item, bool keepPosition)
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
            var item = StepList.SelectedItem as StepItem;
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
            if (!(StepList.SelectedItem is StepItem item) || item.GCode == null) return;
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

        /// <summary>
        /// Alle aktiven Schritte in ihrer Reihenfolge als ein Programm. Wechselt das Werkzeug und kann die Maschine das
        /// nicht im Programm, entsteht je Werkzeugabschnitt eine Datei, nummeriert in der Reihenfolge.
        /// </summary>
        private async void SaveAll_Click(object sender, RoutedEventArgs e)
        {
            var work = ActiveWork("Speichern");
            if (work == null) return;
            var profile = Profile;
            var groups = SvgPlanner.Programs(work.Select(i => i.Tool).ToList(), profile);
            string name = _drawing?.Name ?? "svg";
            string folder = _lastSaveFolder ?? DefaultOutputFolder();

            List<(string Path, List<StepItem> Items)> targets;
            if (groups.Count == 1)
            {
                string extension = profile.FileExtensionFor(work[0].Tool);
                var dialog = new SaveFileDialog
                {
                    Title = "G-Code für " + work.Count + (work.Count == 1 ? " Schritt" : " Schritte") + " speichern",
                    FileName = name + extension,
                    Filter = "G-Code (*" + extension + ")|*" + extension + "|Alle Dateien|*.*",
                    InitialDirectory = Directory.Exists(folder) ? folder : null,
                };
                if (dialog.ShowDialog(this) != true) return;
                targets = new List<(string, List<StepItem>)> { (dialog.FileName, work) };
            }
            else
            {
                var dialog = new OpenFolderDialog { Title = "Ordner für die " + groups.Count + " G-Code-Dateien wählen (eine je Werkzeug)" };
                if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
                if (dialog.ShowDialog(this) != true) return;
                targets = groups.Select((g, k) =>
                {
                    var items = g.Select(i => work[i]).ToList();
                    string tool = items[0].Tool == Tool.Laser ? "Laser" : "Fraesen";
                    return (Path.Combine(dialog.FolderName, name + "_" + (k + 1) + "_" + tool + profile.FileExtensionFor(items[0].Tool)), items);
                }).ToList();
            }

            SetBusy(true);
            SetStatus("Erzeuge G-Code …");
            var written = new List<string>();
            try
            {
                foreach (var (path, items) in targets)
                {
                    var outputs = items.Select(i => i.Output).ToList();
                    var file = await Task.Run(() => StepOutput.BuildGCode(outputs, profile));
                    file.SaveTo(path);
                    written.Add(Path.GetFileName(path) + " (Schritt " + string.Join(", ", items.Select(i => i.Number)) + ")");
                    foreach (var item in items) item.IsSaved = true;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
            {
                ShowError("G-Code konnte nicht gespeichert werden", ex);
            }
            finally
            {
                SetBusy(false);
            }
            if (written.Count == 0) return;
            RememberSaveFolder(Path.GetDirectoryName(targets[0].Path));
            OpenFolderButton.Visibility = Visibility.Visible;
            SetStatus("Gespeichert in " + Path.GetDirectoryName(targets[0].Path) + ": " + string.Join(" · ", written)
                + (targets.Count > 1 ? " – das Werkzeug wechselt, die Maschine kann das nicht in einem Programm." : ""));
        }

        /// <summary>Die angehakten Schritte mit Arbeit; null (nach einer Meldung), wenn noch gerechnet wird, Fehler da sind oder nichts zu tun ist.</summary>
        private List<StepItem> ActiveWork(string caption)
        {
            if (_items.Any(i => i.IsBusy))
            {
                MessageBox.Show(this, "Die Werkzeugwege werden noch berechnet. Bitte kurz warten.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return null;
            }
            var active = _items.Where(i => !i.IsOverview && i.Enabled).ToList();
            var failed = active.Where(i => i.HasError).ToList();
            if (failed.Count > 0)
            {
                MessageBox.Show(this, "Diese Schritte haben Fehler:\n" + string.Join("\n", failed.Select(i => i.NumberText + " " + i.Title + ": " + i.Error)),
                    caption, MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            var work = active.Where(i => i.Output != null && !i.Output.IsEmpty).ToList();
            if (work.Count == 0)
            {
                MessageBox.Show(this, "Kein aktiver Schritt hat etwas zu tun.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return null;
            }
            return work;
        }

        private void UpdateOctoPrintButton()
        {
            if (OctoPrintButton == null) return;
            OctoPrintButton.Visibility = MachineConnections.IsConfigured(Profile) ? Visibility.Visible : Visibility.Collapsed;
            SendText.Text = OctoPrintSender.Caption(Profile) + " …";
            StartLaserButton.Visibility = PhotoButton.Visibility = CalibrateButton.Visibility = MeasureTool.Visibility = DetailTool.Visibility = MachineConnections.IsDirect(Profile) ? Visibility.Visible : Visibility.Collapsed;
            if (!MachineConnections.IsDirect(Profile))
            {
                _bedImage = null;
                _details.Clear();
            }
            ShowBedPhoto();
            Connection.SetProfile(Profile);
        }

        /// <summary>
        /// Wie „G-Code speichern“, nur geht das Programm an OctoPrint. Wechselt das Werkzeug ohne Werkzeugwechsel im
        /// Programm, werden alle Dateien hochgeladen; gestartet wird höchstens die erste.
        /// </summary>
        private async void SendToOctoPrint_Click(object sender, RoutedEventArgs e)
        {
            var work = ActiveWork(OctoPrintSender.Caption(Profile));
            if (work == null) return;
            var profile = Profile;
            var groups = SvgPlanner.Programs(work.Select(i => i.Tool).ToList(), profile);
            string name = _drawing?.Name ?? "svg";
            var programs = groups.Select((g, k) =>
            {
                var items = g.Select(i => work[i]).ToList();
                var outputs = items.Select(i => i.Output).ToList();
                string file = groups.Count == 1 ? name : name + "_" + (k + 1) + "_" + (items[0].Tool == Tool.Laser ? "Laser" : "Fraesen");
                return new OctoPrintProgram(file + profile.FileExtensionFor(items[0].Tool), items[0].Tool, () => StepOutput.BuildGCode(outputs, profile));
            }).ToList();
            string result = await OctoPrintSender.SendAsync(this, profile, programs, SetStatus, SetBusy, Connection.Connection);
            if (result != null) SetStatus(result);
        }

        /// <summary>Foto oder Laserstart läuft gerade; so lange kein zweiter Auftrag an die Maschine.</summary>
        private bool _machineBusy;

        private void SetMachineBusy(bool busy)
        {
            _machineBusy = busy;
            PhotoButton.IsEnabled = CalibrateButton.IsEnabled = MeasureTool.IsEnabled = DetailTool.IsEnabled = !busy;
            SetBusy(busy);
            if (!busy) ShowBedPhoto();
        }

        private BedImage _bedImage;
        // Nahaufnahmen über dem Bettfoto, die neueste liegt oben.
        private readonly List<BedImage> _details = new List<BedImage>();
        private const int MaxDetails = 12;

        private bool HasPhoto => _bedImage != null || _details.Count > 0;

        /// <summary>Werkzeuge, die auf einen Klick hin zu dieser Stelle fahren.</summary>
        private bool PicksPoint => MeasureTool?.IsChecked == true || DetailTool?.IsChecked == true;

        // Materialstärke, für die das Foto aufgenommen wurde.
        private double _photoThickness;
        private Point2D _bedOrigin;

        /// <summary>Kreuz an der Stelle, in Werkstückkoordinaten; beim Detailfoto auch der Ausschnitt. Rot heißt: geht hier nicht.</summary>
        private void ShowPick(Point2D p, bool detail)
        {
            Polyline Line(double dx, double dy) => new Polyline(new[] { new Point2D(p.X - dx, p.Y - dy), new Point2D(p.X + dx, p.Y + dy) });
            var lines = new List<Polyline> { Line(5, 0), Line(0, 5) };
            bool allowed = Preview.Limits?.Contains(p) != false;
            if (detail && allowed && _detailView != null && Connection.Origin is Point2D o)
                lines.Add(new Polyline(_detailView.Outline(new Point2D(p.X + o.X, p.Y + o.Y), _detailCorrection)
                    .Points.Select(q => new Point2D(q.X - o.X, q.Y - o.Y)).ToList()));
            Preview.SetOverlay(lines, null, allowed ? Drawing.Color.FromArgb(0, 220, 130) : Drawing.Color.FromArgb(255, 70, 60));
        }

        // Ausschnitt der Detailfotos, vom Gerät gelesen, sobald das Werkzeug gewählt wird.
        private DetailView _detailView;
        private BedCorrection _detailCorrection;

        /// <summary>Zeigt, wo sich mit dem gewählten Werkzeug messen oder fotografieren lässt.</summary>
        private void ShowLimits()
        {
            Bounds2D? area = MeasureTool?.IsChecked == true ? (Connection.Connection as IThicknessProbe)?.ProbeArea
                : DetailTool?.IsChecked == true ? _detailView?.Area : null;
            Preview.Limits = area is Bounds2D a && Connection.Origin is Point2D o ? new Bounds2D(a.MinX - o.X, a.MinY - o.Y, a.MaxX - o.X, a.MaxY - o.Y) : null;
        }

        /// <summary>Holt die Grenzen für das eben gewählte Werkzeug und sagt, was zu tun ist.</summary>
        private async Task PreparePick()
        {
            bool detail = DetailTool.IsChecked == true;
            _detailView = null;
            ShowLimits();
            if (Connection.Connection == null)
            {
                SetStatus("Bitte zuerst unten rechts mit dem Snapmaker verbinden.");
                return;
            }
            try
            {
                if (detail && Connection.Connection is IDetailCamera camera)
                {
                    var view = await camera.GetDetailViewAsync();
                    // Die Korrektur gilt nur zur Kalibrierung im Gerät, deshalb hier wie beim Foto prüfen.
                    Corrected(view.Calibration, out var correction);
                    (_detailView, _detailCorrection) = (view, correction);
                }
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is OperationCanceledException || ex is ObjectDisposedException)
            {
                if (DetailTool.IsChecked == true) SetStatus("Detailfoto: " + ex.Message);
                return;
            }
            // Inzwischen kann ein anderes Werkzeug gewählt sein.
            if (!PicksPoint || DetailTool.IsChecked == true != detail) return;
            ShowLimits();
            if (Preview.Limits is Bounds2D limits && !HasPhoto) Preview.ZoomToFit(limits);
            SetStatus((detail ? "Stelle für das Detailfoto anklicken, der Rahmen zeigt den Ausschnitt. Die Kamera fährt dann sofort dicht darüber."
                : "Messpunkt in der Vorschau anklicken. Der Kopf fährt dann sofort hin.")
                + (Preview.Limits == null ? " Die Grenzen erscheinen, sobald der Nullpunkt gelesen ist." : " Möglich ist alles innerhalb der orangen Linie."));
        }

        // Bleibt stehen, bis das Neuberechnen mit der gemessenen Stärke fertig ist.
        private string _measureResult;

        /// <summary>Misst die Materialstärke am angeklickten Punkt und trägt sie ein. Ein Klick, eine Messung.</summary>
        private async Task MeasureThickness(Point2D point)
        {
            const string caption = "Dicke messen";
            // Sonst würde jeder weitere Klick wieder fahren.
            MoveTool.IsChecked = true;
            ShowPick(point, detail: false);
            if (_machineBusy) return;
            if (Connection.Connection is not IThicknessProbe probe)
            {
                MessageBox.Show(this, "Bitte zuerst unten rechts mit dem Snapmaker verbinden.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SetMachineBusy(true);
            try
            {
                SetStatus("Fahre zum Messpunkt und messe die Materialstärke …");
                var origin = await Connection.ReadOriginAsync();
                RequireSameOrigin(origin);
                double measured = await probe.MeasureThicknessAsync(new Point2D(point.X + origin.X, point.Y + origin.Y));
                double thickness = Math.Round(measured, 1);
                string at = " bei X " + point.X.ToString("0.0", De) + " Y " + point.Y.ToString("0.0", De);
                if (thickness <= 0)
                    throw new InvalidOperationException("Gemessen wurden" + at + " " + measured.ToString("0.0#", De) + " mm. Das ist keine Materialstärke, der bisherige Wert bleibt.");
                double before = _settings.Placement.MaterialHeight;
                _settings.Placement.MaterialHeight = thickness;
                string result = "Materialstärke" + at + " gemessen und eingetragen: " + thickness.ToString("0.0", De) + " mm (vorher " + before.ToString("0.##", De) + " mm)."
                    + (HasPhoto && Math.Abs(thickness - _photoThickness) > 0.5 ? " Fotos bitte neu aufnehmen, damit sie zur Oberfläche passen." : "");
                if (_drawing != null) _measureResult = result;
                SaveSettings();
                RecomputeAll();
                UpdateDrawingInfo();
                if (StepList.SelectedItem is StepItem item)
                {
                    if (item.IsOverview) FormHost.Tag = null;
                    ShowDetail(item, keepView: true);
                }
                SetStatus(result);
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is ArgumentException || ex is InvalidOperationException)
            {
                string message = ex.Message.Split(" (Parameter")[0];
                SetStatus("Dicke messen: " + message);
                MessageBox.Show(this, message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetMachineBusy(false);
            }
        }

        /// <summary>Hat sich der Nullpunkt seit dem Klick verschoben, wäre die Stelle auf dem Foto eine andere.</summary>
        private void RequireSameOrigin(Point2D origin)
        {
            if (!HasPhoto || Math.Abs(origin.X - _bedOrigin.X) <= 0.1 && Math.Abs(origin.Y - _bedOrigin.Y) <= 0.1) return;
            _bedOrigin = origin;
            throw new InvalidOperationException("Der Nullpunkt wurde gerade verschoben, das Foto ist nachgerückt. Bitte die Stelle neu anklicken.");
        }

        /// <summary>Nahaufnahme der angeklickten Stelle. Ein Klick, ein Foto.</summary>
        private async Task TakeDetailPhoto(Point2D point)
        {
            const string caption = "Detailfoto";
            // Sonst würde jeder weitere Klick wieder fahren.
            MoveTool.IsChecked = true;
            ShowPick(point, detail: true);
            if (_machineBusy) return;
            if (Connection.Connection is not IDetailCamera camera || Connection.Info?.WorkArea is not Bounds2D bed)
            {
                MessageBox.Show(this, "Bitte zuerst unten rechts mit dem Snapmaker verbinden.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SetMachineBusy(true);
            try
            {
                SetStatus("Fahre mit der Kamera über die Stelle und nehme das Foto auf …");
                var origin = await Connection.ReadOriginAsync();
                RequireSameOrigin(origin);
                double thickness = _settings.Placement.MaterialHeight;
                var photo = await camera.TakeDetailPhotoAsync(new Point2D(point.X + origin.X, point.Y + origin.Y), thickness);
                SetStatus("Bereite das Foto auf …");
                var detail = await Task.Run(() => BedImage.Detail(photo.Jpeg, Corrected(photo.Mapping, out _), bed));
                if (!HasPhoto) _photoThickness = thickness;
                _bedOrigin = origin;
                if (_details.Count == MaxDetails) _details.RemoveAt(0);
                _details.Add(detail);
                NamePhotos();
                PhotoCheck.IsChecked = true;
                SetStatus("Detailfoto liegt unter dem Motiv, passend zur Oberfläche von " + thickness.ToString("0.##", De) + " mm Material. Der Kopf steht noch dicht über der Stelle.");
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is ArgumentException || ex is InvalidOperationException)
            {
                string message = ex.Message.Split(" (Parameter")[0];
                SetStatus("Detailfoto: " + message);
                MessageBox.Show(this, message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                Preview.SetOverlay(null, null, default);
                SetMachineBusy(false);
            }
        }

        /// <summary>Die Umrechnung mit der Korrektur aus dem Kalibriergitter, falls es eine passende gibt.</summary>
        private static BedMapping Corrected(BedMapping mapping, out BedCorrection used)
        {
            var correction = BedCorrection.LoadOrNull(BedCorrection.DefaultPath);
            used = correction?.Fits(mapping) == true ? correction : null;
            return used == null ? mapping : mapping.With(used);
        }

        private void NamePhotos() => PhotoCheck.Content = (_bedImage == null ? "Foto" : "Foto von " + _bedTime.ToString("HH:mm", De))
            + (_details.Count == 0 ? "" : " + " + _details.Count + (_details.Count == 1 ? " Detail" : " Details"));

        private DateTime _bedTime;

        /// <summary>
        /// Legt das Foto unter das Motiv. Es hängt am Bett: Wird der Nullpunkt am Touchscreen versetzt, wandert es mit, sodass
        /// das Motiv immer dort auf dem Foto liegt, wo es gelasert wird.
        /// </summary>
        private void ShowBedPhoto()
        {
            PhotoCheck.Visibility = PhotoBrightness.Visibility = HasPhoto ? Visibility.Visible : Visibility.Collapsed;
            Preview.SetBackground(null, Bounds2D.Empty);
            if (PhotoCheck.IsChecked != true) return;
            if (_bedImage != null) Preview.AddBackground(_bedImage.Image, PhotoBounds(_bedImage));
            foreach (var detail in _details) Preview.AddBackground(detail.Image, PhotoBounds(detail));
        }

        private Bounds2D PhotoBounds(BedImage image)
        {
            var a = image.Area;
            return new Bounds2D(a.MinX - _bedOrigin.X, a.MinY - _bedOrigin.Y, a.MaxX - _bedOrigin.X, a.MaxY - _bedOrigin.Y);
        }

        private void PhotoBrightness_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            // Kommt schon beim Laden des Fensters, bevor es die Vorschau gibt.
            if (Preview == null) return;
            Preview.BackgroundBrightness = e.NewValue / 100;
            _ui.PhotoBrightness = Math.Round(e.NewValue);
        }

        private void PhotoCheck_Click(object sender, RoutedEventArgs e) => ShowBedPhoto();

        private async void TakePhoto_Click(object sender, RoutedEventArgs e)
        {
            const string caption = "Bettfoto aufnehmen";
            if (_machineBusy) return;
            if (Connection.Connection is not IBedCamera camera || Connection.Info?.WorkArea is not Bounds2D bed)
            {
                MessageBox.Show(this, "Bitte zuerst unten rechts mit dem Snapmaker verbinden.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SetMachineBusy(true);
            try
            {
                SetStatus("Fahre zur Aufnahmeposition und nehme das Foto auf …");
                double thickness = _settings.Placement.MaterialHeight;
                var photo = await camera.TakePhotoAsync(thickness);
                SetStatus("Entzerre das Foto und lese den Nullpunkt …");
                var mapping = Corrected(photo.Mapping, out var correction);
                await UsePhoto(photo.Jpeg, mapping, bed);
                _photoThickness = thickness;
                SetStatus("Bettfoto liegt unter dem Motiv, passend zur Oberfläche von " + thickness.ToString("0.##", De) + " mm Material. "
                    + (correction != null ? "Genauigkeit dort etwa " + correction.MeanError.ToString("0.0", De) + " mm."
                    : (!File.Exists(BedCorrection.DefaultPath) ? "" : "Der Laser wurde neu kalibriert, die Korrektur passt nicht mehr. ") + "Zum Rand hin kann es um etwa 2 mm abweichen; genauer wird es mit „Kamera kalibrieren …“."));
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is ArgumentException)
            {
                SetStatus("Snapmaker: " + ex.Message);
                MessageBox.Show(this, ex.Message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetMachineBusy(false);
            }
        }

        private async Task UsePhoto(byte[] jpeg, BedMapping mapping, Bounds2D bed)
        {
            var image = Task.Run(() => BedImage.From(jpeg, mapping, bed));
            // Die Aufnahme fährt in Maschinenkoordinaten; erst danach meldet das Gerät den Nullpunkt wieder verlässlich.
            var origin = await Connection.ReadOriginAsync();
            (_bedImage, _bedOrigin) = (await image, origin);
            // Das Bett kann inzwischen anders belegt sein.
            _details.Clear();
            _bedTime = DateTime.Now;
            NamePhotos();
            PhotoCheck.IsChecked = true;
            ShowBedPhoto();
            Preview.ZoomToFit(PhotoBounds(_bedImage));
        }

        /// <summary>
        /// Lasert ein Gitter aus Kreuzen auf Papier, fotografiert es und merkt sich, wie weit die Kamera danebenliegt. Die
        /// Kalibrierung im Gerät bleibt unverändert.
        /// </summary>
        private async void Calibrate_Click(object sender, RoutedEventArgs e)
        {
            const string caption = "Kamera kalibrieren";
            if (_machineBusy) return;
            if (Connection.Connection is not IMachineConnection connection || connection is not IBedCamera camera || Connection.Info?.WorkArea is not Bounds2D bed)
            {
                MessageBox.Show(this, "Bitte zuerst unten rechts mit dem Snapmaker verbinden.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var profile = Profile;
            SetMachineBusy(true);
            try
            {
                SetStatus("Prüfe den Snapmaker …");
                var origin = await Connection.ReadOriginAsync();
                var settings = CrossGridSettings.LoadOrDefault(CrossGridSettings.DefaultPath);
                var file = CrossGrid.Build(profile, bed, origin, settings);
                var check = await LaserStart.CheckAsync(connection, file.Statistics, settings.PaperThickness, 0, bed);
                if (check.OutsideBed) throw new InvalidOperationException("Das Gitter läge nicht auf dem Bett. Bitte noch einmal versuchen.");
                var dialog = new CalibrationWindow(settings, CrossGrid.Centers(bed).Count,
                    () => Duration(CrossGrid.Build(profile, bed, origin, settings).Statistics.EstimatedSeconds)) { Owner = this };
                if (dialog.ShowDialog() != true)
                {
                    SetStatus("Kalibrieren abgebrochen, es wurde nichts bewegt.");
                    return;
                }
                settings.Save(CrossGridSettings.DefaultPath);
                file = CrossGrid.Build(profile, bed, origin, settings);
                await LaserStart.RunAsync(connection, new JobFile("PCBMF_Kamera" + profile.FileExtensionFor(Tool.Laser), file.ToText(), Tool.Laser), settings.PaperThickness, 0, SetStatus);
                SetStatus("Lasere das Kalibriergitter … Pause und Stopp unten rechts");
                if (!await LaserStart.WaitUntilDoneAsync(connection))
                    throw new InvalidOperationException("Das Gitter wurde nicht zu Ende gelasert. Die bisherige Korrektur bleibt.");
                SetStatus("Nehme das Foto auf …");
                var photo = await camera.TakePhotoAsync();
                SetStatus("Messe die Kreuze …");
                var correction = await Task.Run(() =>
                {
                    var (pixels, width, height) = BedImage.Decode(photo.Jpeg);
                    return BedCorrection.Fit(CrossGrid.Find(pixels, width, height, photo.Mapping, bed), photo.Mapping);
                });
                correction.Save(BedCorrection.DefaultPath);
                await UsePhoto(photo.Jpeg, photo.Mapping.With(correction), bed);
                _photoThickness = settings.PaperThickness;
                SetStatus("Kamera kalibriert: " + correction.Crosses + " Kreuze, Genauigkeit etwa " + correction.MeanError.ToString("0.0#", De) + " mm.");
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is ArgumentException || ex is InvalidOperationException
                || ex is IOException || ex is UnauthorizedAccessException)
            {
                SetStatus("Kamera kalibrieren: " + ex.Message);
                MessageBox.Show(this, ex.Message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetMachineBusy(false);
            }
        }

        /// <summary>
        /// Bei bekannter Materialstärke direkt starten: Fokus aus dem Gerät lesen, nachfragen, anfahren, hochladen, starten.
        /// Braucht eine offene Verbindung, damit Pause und Stopp während des Auftrags bereitstehen.
        /// </summary>
        private async void StartLaser_Click(object sender, RoutedEventArgs e)
        {
            const string caption = "Laser starten";
            if (_machineBusy) return;
            var work = ActiveWork(caption);
            if (work == null) return;
            if (work.Any(i => i.Tool != Tool.Laser))
            {
                MessageBox.Show(this, "Direkt starten geht nur mit Laserschritten. Bitte die Frässchritte abhaken.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (Connection.Connection is not IMachineConnection connection)
            {
                MessageBox.Show(this, "Bitte zuerst unten rechts verbinden. Die Verbindung bleibt während des Auftrags offen, damit Pause und Stopp bereitstehen.",
                    caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var profile = Profile;
            var outputs = work.Select(i => i.Output).ToList();
            double thickness = _settings.Placement.MaterialHeight, correction = profile.LaserFocusCorrection;
            string name = (_drawing?.Name ?? "svg") + profile.FileExtensionFor(Tool.Laser);

            SetMachineBusy(true);
            SetStatus("Prüfe den Snapmaker …");
            try
            {
                var file = await Task.Run(() => StepOutput.BuildGCode(outputs, profile.ForDirectStart(thickness)));
                var check = await LaserStart.CheckAsync(connection, file.Statistics, thickness, correction, Connection.Info?.WorkArea);
                double depth = double.IsNaN(file.Statistics.MinZ) ? 0 : Math.Max(0, -file.Statistics.MinZ);
                var dialog = new LaserStartWindow(name, check, thickness, correction, depth, Duration(file.Statistics.EstimatedSeconds), profile.DryRunPercent()) { Owner = this };
                if (dialog.ShowDialog() != true)
                {
                    SetStatus("Start abgebrochen, es wurde nichts bewegt.");
                    return;
                }
                if (dialog.DryRun)
                {
                    file = await Task.Run(() => StepOutput.BuildGCode(outputs, profile.ForDirectStart(thickness, dryRun: true)));
                    name = Path.GetFileNameWithoutExtension(name) + "_Probelauf" + Path.GetExtension(name);
                }
                await LaserStart.RunAsync(connection, new JobFile(name, file.ToText(), Tool.Laser), thickness, correction, SetStatus);
                SetStatus((dialog.DryRun ? "Probelauf gestartet: " : "Gestartet: ") + name + " – Pause und Stopp unten rechts");
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is ArgumentException || ex is InvalidOperationException)
            {
                SetStatus("Snapmaker: " + ex.Message);
                MessageBox.Show(this, ex.Message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetMachineBusy(false);
            }
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            if (_lastSaveFolder != null && Directory.Exists(_lastSaveFolder))
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _lastSaveFolder + "\"") { UseShellExecute = true });
        }

        // ---------- Zeichnen ----------

        /// <summary>Eine Farbe in der Auswahl der Werkzeugleiste.</summary>
        public sealed class ColorChoice
        {
            public ColorChoice(string hex, string name)
            {
                Hex = hex.ToUpperInvariant();
                Name = name;
                Brush = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
            }

            public string Hex { get; }
            public string Name { get; }
            public System.Windows.Media.Brush Brush { get; }
            public override string ToString() => Name;
        }

        private static readonly (string Hex, string Name)[] BasicColors =
        {
            ("#000000", "Schwarz"), ("#FF0000", "Rot"), ("#0000FF", "Blau"), ("#00A000", "Grün"), ("#FF8000", "Orange"), ("#808080", "Grau"),
        };

        private readonly Stack<(VectorDrawing Drawing, double OffsetX, double OffsetY, int State)> _undo = new Stack<(VectorDrawing, double, double, int)>();
        // Jede Fassung der Zeichnung hat eine Nummer; ungespeichert ist sie, wenn sie nicht die zuletzt geladene oder gespeicherte ist.
        private int _state;
        private int _savedState;
        private int _nextState;
        private bool _dirty
        {
            get => _state != _savedState;
            set { if (value) _savedState = -1; else _savedState = _state; }
        }
        private int _selected = -1;
        private Point2D _dragStart;
        private bool _dragMoved;
        private bool _updatingColors;

        private ShapeKind? CurrentShape =>
            LineTool.IsChecked == true ? ShapeKind.Line
            : RectTool.IsChecked == true ? ShapeKind.Rectangle
            : CircleTool.IsChecked == true ? ShapeKind.Circle
            : EllipseTool.IsChecked == true ? ShapeKind.Ellipse
            : (ShapeKind?)null;

        private string CurrentColor => (ColorCombo.SelectedItem as ColorChoice)?.Hex ?? "#000000";

        private void InitEditor()
        {
            UpdateColorChoices("#000000");
            Preview.EditDown += (s, e) => OnEditDown(e);
            Preview.EditDrag += (s, e) => OnEditDrag(e);
            Preview.EditUp += (s, e) => OnEditUp(e);
            Preview.EditHover += (s, e) => { if (PicksPoint) ShowPick(e.Position, DetailTool.IsChecked == true); };
            // Tasten in der Vorschau (WinForms) und im übrigen Fenster.
            Preview.KeyDown += (s, e) =>
            {
                if (!CanEdit) return;
                if (e.KeyCode == System.Windows.Forms.Keys.Delete) { DeleteSelected(); e.Handled = true; }
                else if (e.KeyCode == System.Windows.Forms.Keys.Z && e.Control) { Undo(); e.Handled = true; }
                else if (e.KeyCode == System.Windows.Forms.Keys.Escape) { if (PicksPoint) MoveTool.IsChecked = true; ClearSelection(); e.Handled = true; }
            };
            PreviewKeyDown += (s, e) =>
            {
                bool ctrl = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0;
                bool alt = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Alt) != 0;
                var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
                if (key == System.Windows.Input.Key.Escape && PicksPoint) { MoveTool.IsChecked = true; e.Handled = true; }
                else if (ctrl && key == System.Windows.Input.Key.N) { New_Click(this, null); e.Handled = true; }
                else if (ctrl && key == System.Windows.Input.Key.O) { Open_Click(this, null); e.Handled = true; }
                else if (ctrl && key == System.Windows.Input.Key.S) { SaveSvg_Click(this, null); e.Handled = true; }
                else if (ctrl && key == System.Windows.Input.Key.Z && CanEdit && !(System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.TextBox)) { Undo(); e.Handled = true; }
                else if (alt && key == System.Windows.Input.Key.Up) { MoveSelected(-1); e.Handled = true; }
                else if (alt && key == System.Windows.Input.Key.Down) { MoveSelected(+1); e.Handled = true; }
            };
        }

        /// <summary>Grundfarben und alle Farben der Zeichnung; die gewählte bleibt gewählt.</summary>
        private void UpdateColorChoices(string select)
        {
            _updatingColors = true;
            var choices = BasicColors.Select(c => new ColorChoice(c.Hex, c.Name)).ToList();
            if (_drawing != null)
                foreach (var hex in _drawing.Colors.Where(h => !choices.Any(c => string.Equals(c.Hex, h, StringComparison.OrdinalIgnoreCase))))
                {
                    try { choices.Add(new ColorChoice(hex, hex.ToUpperInvariant())); }
                    catch (FormatException) { }
                }
            ColorCombo.ItemsSource = choices;
            ColorCombo.SelectedItem = choices.FirstOrDefault(c => string.Equals(c.Hex, select, StringComparison.OrdinalIgnoreCase)) ?? choices[0];
            _updatingColors = false;
        }

        private void Tool_Checked(object sender, RoutedEventArgs e)
        {
            if (Preview == null || MoveTool == null) return;
            bool edit = MoveTool.IsChecked != true;
            Preview.EditMode = edit;
            if (!edit || CurrentShape != null) ClearSelection();
            bool pick = PicksPoint;
            if (pick)
            {
                ClearSelection();
                _ = PreparePick();
            }
            else ShowLimits();
            if (edit && !pick && _drawing == null) StartNewDrawing();
            // Gezeichnet wird in der Übersicht, dort ist das ganze Motiv zu sehen.
            if (edit && StepList.SelectedIndex != 0) StepList.SelectedIndex = 0;
            else ShowDetail(StepList.SelectedItem as StepItem, keepView: true);
        }

        private Point2D Snap(Point2D p) => new Point2D(Math.Round(p.X, 1), Math.Round(p.Y, 1));

        private void OnEditDown(GdiRender.GdiRenderControl.EditMouseEventArgs e)
        {
            if (PicksPoint)
            {
                ShowPick(e.Position, DetailTool.IsChecked == true);
                return;
            }
            var placed = Placed();
            if (placed == null) return;
            _dragMoved = false;
            if (CurrentShape == null)
            {
                _dragStart = e.Position;
                _selected = SvgEditing.HitTest(placed, e.Position, 6 * e.MillimetersPerPixel);
                if (_selected >= 0)
                {
                    var path = _drawing.Paths[_selected];
                    _updatingColors = true;
                    FillCheck.IsChecked = path.IsFill;
                    _updatingColors = false;
                    UpdateColorChoices(path.Color);
                }
                UpdateSelectionOverlay(default);
            }
            else
            {
                _dragStart = Snap(e.Position);
            }
        }

        private void OnEditDrag(GdiRender.GdiRenderControl.EditMouseEventArgs e)
        {
            if (PicksPoint)
            {
                ShowPick(e.Position, DetailTool.IsChecked == true);
                return;
            }
            if (CurrentShape is ShapeKind kind)
            {
                var shape = SvgEditing.CreateShape(kind, _dragStart, Snap(e.Position), FillCheck.IsChecked == true, CurrentColor);
                ShowShapeOverlay(shape);
            }
            else if (_selected >= 0)
            {
                var delta = Snap(new Point2D(e.Position.X - _dragStart.X, e.Position.Y - _dragStart.Y));
                _dragMoved = delta.X != 0 || delta.Y != 0;
                UpdateSelectionOverlay(delta);
            }
        }

        private async void OnEditUp(GdiRender.GdiRenderControl.EditMouseEventArgs e)
        {
            if (PicksPoint && Preview.Limits?.Contains(e.Position) == false)
            {
                SetStatus((DetailTool.IsChecked == true ? "Dort ist kein Detailfoto möglich." : "Dort kann der Kopf nicht messen.") + " Bitte eine Stelle innerhalb der orangen Linie wählen.");
                return;
            }
            if (MeasureTool.IsChecked == true)
            {
                await MeasureThickness(e.Position);
                return;
            }
            if (DetailTool.IsChecked == true)
            {
                await TakeDetailPhoto(e.Position);
                return;
            }
            var placement = _settings.Placement;
            if (CurrentShape is ShapeKind kind)
            {
                var end = Snap(e.Position);
                var shape = SvgEditing.CreateShape(kind, SvgEditing.ToDocument(_dragStart, _drawing, placement), SvgEditing.ToDocument(end, _drawing, placement),
                    FillCheck.IsChecked == true, CurrentColor);
                Preview.SetOverlay(null, null, default);
                if (shape == null) return;
                Commit(SvgEditing.Add(_drawing, shape), "Form gezeichnet: " + EnumText(kind));
                _selected = _drawing.Paths.Count - 1;
                UpdateSelectionOverlay(default);
            }
            else if (_selected >= 0 && _dragMoved)
            {
                var delta = Snap(new Point2D(e.Position.X - _dragStart.X, e.Position.Y - _dragStart.Y));
                double f = placement.Scale / 100.0;
                var moved = SvgEditing.Translate(_drawing.Paths[_selected], new Point2D(delta.X / f, delta.Y / f));
                int index = _selected;
                Commit(SvgEditing.Replace(_drawing, index, moved), "Form verschoben");
                _selected = index;
                UpdateSelectionOverlay(default);
            }
        }

        private static string EnumText(ShapeKind kind) =>
            typeof(ShapeKind).GetField(kind.ToString()).GetCustomAttributes(typeof(System.ComponentModel.DescriptionAttribute), false)
                .OfType<System.ComponentModel.DescriptionAttribute>().FirstOrDefault()?.Description ?? kind.ToString();

        private void ShowShapeOverlay(DrawingPath shape)
        {
            if (shape == null) { Preview.SetOverlay(null, null, default); return; }
            var color = Visible(shape.Color);
            var areas = shape.IsFill ? shape.Subpaths.Select(l => new Polygon(l.Points.Take(l.Points.Count - 1).ToList())).ToList() : null;
            Preview.SetOverlay(shape.Subpaths, areas, color);
        }

        /// <summary>Die ausgewählte Form gestrichelt hervorheben, beim Ziehen an der neuen Stelle.</summary>
        private void UpdateSelectionOverlay(Point2D delta)
        {
            DeleteShapeButton.IsEnabled = _selected >= 0;
            var placed = _selected >= 0 ? Placed() : null;
            if (placed == null || _selected >= placed.Paths.Count) { Preview.SetOverlay(null, null, default); return; }
            var path = SvgEditing.Translate(placed.Paths[_selected], delta);
            Preview.SetOverlay(path.Subpaths, null, Drawing.Color.FromArgb(90, 170, 255));
        }

        private void ClearSelection()
        {
            _selected = -1;
            if (DeleteShapeButton == null) return;
            UpdateSelectionOverlay(default);
        }

        private void FillCheck_Click(object sender, RoutedEventArgs e)
        {
            if (_updatingColors || _selected < 0) return;
            var path = _drawing.Paths[_selected];
            var changed = SvgEditing.WithFill(path, FillCheck.IsChecked == true);
            if (changed.IsFill == path.IsFill)
            {
                if (FillCheck.IsChecked == true) SetStatus("Offene Linien können nicht gefüllt werden.");
                FillCheck.IsChecked = path.IsFill;
                return;
            }
            int index = _selected;
            Commit(SvgEditing.Replace(_drawing, index, changed), changed.IsFill ? "Form gefüllt" : "Füllung entfernt");
            _selected = index;
            UpdateSelectionOverlay(default);
        }

        private void ColorCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_updatingColors || _selected < 0 || _drawing == null) return;
            var path = _drawing.Paths[_selected];
            if (string.Equals(path.Color, CurrentColor, StringComparison.OrdinalIgnoreCase)) return;
            int index = _selected;
            string color = CurrentColor;
            Commit(SvgEditing.Replace(_drawing, index, path with { Color = color }), "Farbe geändert");
            _selected = index;
            UpdateColorChoices(color);
            UpdateSelectionOverlay(default);
        }

        private void DeleteShape_Click(object sender, RoutedEventArgs e) => DeleteSelected();

        private void DeleteSelected()
        {
            if (_selected < 0 || _drawing == null) return;
            int index = _selected;
            _selected = -1;
            Commit(SvgEditing.Replace(_drawing, index, null), "Form gelöscht");
        }

        private void Undo_Click(object sender, RoutedEventArgs e) => Undo();

        private void Undo()
        {
            if (_undo.Count == 0) return;
            var (drawing, x, y, state) = _undo.Pop();
            _settings.Placement.OffsetX = x;
            _settings.Placement.OffsetY = y;
            _state = state;
            _selected = -1;
            ApplyDrawing(drawing, "Rückgängig gemacht");
        }

        /// <summary>Neue Fassung der Zeichnung übernehmen: rückgängig machbar, Lage bleibt, Entwurf gesichert, alles neu berechnet.</summary>
        private void Commit(VectorDrawing changed, string status)
        {
            _undo.Push((_drawing, _settings.Placement.OffsetX, _settings.Placement.OffsetY, _state));
            _state = ++_nextState;
            SvgEditing.KeepInPlace(_drawing, changed, _settings.Placement);
            ApplyDrawing(changed, status);
        }

        private void ApplyDrawing(VectorDrawing drawing, string status)
        {
            _drawing = drawing;
            if (_dirty) SaveDraft(); else DiscardDraft();
            SaveSettings();
            UndoButton.IsEnabled = _undo.Count > 0;
            foreach (var item in _items) item.IsSaved = false;
            UpdateColorChoices(CurrentColor);
            UpdateDrawingInfo();
            UpdateMachineText();
            RecomputeAll();
            FormHost.Tag = null;
            ShowDetail(StepList.SelectedItem as StepItem, keepView: true);
            UpdateSelectionOverlay(default);
            SetStatus(status + (_dirty ? " – noch nicht als SVG gespeichert." : "."));
        }

        // ---------- Neu, SVG speichern, Entwurf ----------

        private void New_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscard()) return;
            StartNewDrawing();
            // Beim nächsten Start nicht wieder die alte Datei öffnen.
            _ui.LastBoard = null;
            _ui.TrySave(UiStatePath);
            if (MoveTool.IsChecked == true) RectTool.IsChecked = true;
        }

        private void StartNewDrawing()
        {
            _loadVersion++;
            _drawing = new VectorDrawing("Neu", new List<DrawingPath>());
            _drawingPath = null;
            _dirty = false;
            _undo.Clear();
            UndoButton.IsEnabled = false;
            _selected = -1;
            DiscardDraft();
            _lastSaveFolder = null;
            OpenFolderButton.Visibility = Visibility.Collapsed;
            foreach (var item in _items) { item.IsSaved = false; item.Output = null; item.GCode = null; item.Moves = null; }
            BoardName.Text = "Neue Zeichnung";
            UpdateColorChoices(CurrentColor);
            UpdateDrawingInfo();
            UpdateMachineText();
            SaveAllButton.IsEnabled = true;
            RecomputeAll();
            StepList.SelectedIndex = 0;
            ShowDetail(_items[0]);
            Preview.SetOverlay(null, null, default);
            SetStatus("Neue Zeichnung: Form wählen und in der Vorschau aufziehen. Die Lage gilt ab dem Nullpunkt.");
        }

        private void SaveSvg_Click(object sender, RoutedEventArgs e) => SaveSvg();

        /// <summary>Speichert die Zeichnung als SVG. Kurven werden dabei zu feinen Linienzügen.</summary>
        private bool SaveSvg()
        {
            if (_drawing == null) return false;
            var dialog = new SaveFileDialog
            {
                Title = "Zeichnung als SVG speichern",
                FileName = _drawingPath == null ? "Zeichnung.svg" : Path.GetFileNameWithoutExtension(_drawingPath) + (_dirty ? "_bearbeitet" : "") + ".svg",
                Filter = "SVG-Grafik (*.svg)|*.svg",
                InitialDirectory = _drawingPath != null ? Path.GetDirectoryName(_drawingPath) : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            if (dialog.ShowDialog(this) != true) return false;
            try
            {
                SvgExporter.Save(_drawing, dialog.FileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ShowError("Die SVG-Datei konnte nicht gespeichert werden", ex);
                return false;
            }
            _drawingPath = dialog.FileName;
            _drawing = new VectorDrawing(Path.GetFileNameWithoutExtension(dialog.FileName), _drawing.Paths);
            _dirty = false;
            DiscardDraft();
            _ui.LastBoard = dialog.FileName;
            _ui.TrySave(UiStatePath);
            BoardName.Text = _drawing.Name;
            UpdateMachineText();
            SetStatus("SVG gespeichert: " + dialog.FileName);
            return true;
        }

        /// <summary>Vor dem Verwerfen ungespeicherter Zeichenänderungen fragen. False: abbrechen.</summary>
        private bool ConfirmDiscard()
        {
            if (!_dirty) return true;
            var answer = MessageBox.Show(this, "Die Zeichnung hat Änderungen, die noch nicht als SVG gespeichert sind. Jetzt speichern?",
                "Zeichnung geändert", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return false;
            if (answer == MessageBoxResult.Yes) return SaveSvg();
            DiscardDraft();
            _dirty = false;
            return true;
        }

        /// <summary>Jede Änderung landet sofort im Entwurf; so geht beim Schließen oder Absturz nichts verloren.</summary>
        private void SaveDraft()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DraftPath));
                SvgExporter.Save(_drawing, DraftPath);
                File.WriteAllText(DraftSourcePath, (_drawingPath ?? "") + "\n" + _drawing.Name);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                SetStatus("Entwurf konnte nicht gesichert werden: " + ex.Message);
            }
        }

        private void DiscardDraft()
        {
            try
            {
                if (File.Exists(DraftPath)) File.Delete(DraftPath);
                if (File.Exists(DraftSourcePath)) File.Delete(DraftSourcePath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>Ungespeicherte Zeichnung vom letzten Mal wieder öffnen. False: es gibt keine.</summary>
        private bool RestoreDraft()
        {
            if (!File.Exists(DraftPath)) return false;
            VectorDrawing draft;
            string source = null, name = "Neu";
            try
            {
                draft = SvgImporter.Load(DraftPath);
                if (File.Exists(DraftSourcePath))
                {
                    var lines = File.ReadAllText(DraftSourcePath).Split('\n');
                    source = lines.Length > 0 && lines[0].Trim().Length > 0 ? lines[0].Trim() : null;
                    if (lines.Length > 1 && lines[1].Trim().Length > 0) name = lines[1].Trim();
                }
            }
            catch (Exception)
            {
                return false;
            }
            StartNewDrawing();
            _drawing = new VectorDrawing(name, draft.Paths);
            _drawingPath = source;
            _dirty = true;
            SaveDraft();
            BoardName.Text = name;
            UpdateColorChoices(CurrentColor);
            UpdateDrawingInfo();
            UpdateMachineText();
            RecomputeAll();
            ShowDetail(_items[0]);
            SetStatus("Ungespeicherte Zeichnung vom letzten Mal wiederhergestellt. Mit „SVG speichern …“ sichern.");
            return true;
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
