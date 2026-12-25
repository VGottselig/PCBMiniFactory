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
        // Die Auswahl je Objekt, wie sie neben der SVG (oder dem Entwurf) liegt.
        private SvgObjectFile _objectFile = new SvgObjectFile();
        private bool _objectFileWarned;
        private string _lastSaveFolder;
        private int _loadVersion;

        public MainWindow()
        {
            InitializeComponent();
            Photos.Attach(this, Preview, Connection, () => Profile, () => _settings.Placement.MaterialHeight);
            Photos.StatusChanged += SetStatus;
            Photos.BusyChanged += SetBusy;
            Photos.PickChanged += OnPickChanged;
            Photos.ThicknessMeasured += OnThicknessMeasured;
            StepList.ItemsSource = _items;
            Preview.EmptyText = "SVG-Datei hierher ziehen\noder oben „SVG öffnen …“ wählen\noder mit „Neu“ selbst zeichnen";
            InitEditor();
            foreach (var operation in SvgStep.Operations)
            {
                var menuItem = new System.Windows.Controls.MenuItem { Header = operation == SvgOperation.Laser ? "Laser" : StepItem.GroupOf(operation) + ": " + StepItem.NameOf(operation) };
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
            Connection.StateChanged += ShowJob;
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
                if (start == null && RestoreMaterialTest()) return;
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
                _items.Add(ItemFor(step));
            Renumber();
        }

        private StepItem ItemFor(SvgStep step) => StepItem.For(step, MaterialName, Objects);

        /// <summary>Bearbeitung je Objekt der Zeichnung.</summary>
        private IReadOnlyList<SvgObjectSetting> Objects(SvgStep step) =>
            _drawing == null ? Array.Empty<SvgObjectSetting>() : SvgObjects.Resolve(step, _drawing, _settings);

        /// <summary>Laserschritte aus einer früheren Datei auf die Objekte der ersten geladenen Zeichnung übertragen.</summary>
        private void BindObjects()
        {
            if (_drawing == null) return;
            foreach (var step in _settings.Steps) SvgObjects.Bind(step, _drawing, _settings);
        }

        private void Renumber()
        {
            int n = 0;
            foreach (var item in _items.Where(i => !i.IsOverview)) item.Number = ++n;
            UpdateStepButtons();
            UpdateTotals();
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
            var item = ItemFor(step);
            _items.Insert(index, item);
            Renumber();
            SaveSettings();
            StepList.SelectedItem = item;
            UpdateTotals();
        }

        private void CopyStep_Click(object sender, RoutedEventArgs e)
        {
            if (StepList.SelectedItem is StepItem { Step: not null } item)
                AddStep(item.Step.Clone());
        }

        private void MoveUp_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);

        private void MoveDown_Click(object sender, RoutedEventArgs e) => MoveSelected(+1);

        private void MoveSelected(int direction)
        {
            if (!(StepList.SelectedItem is StepItem { Step: not null } item)) return;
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
            if (!(StepList.SelectedItem is StepItem { Step: not null } item)) return;
            if (MessageBox.Show(this, "Schritt " + item.Number + " „" + item.Title + "“ (" + string.Join(", ", item.Details.Select(d => d.Text)) + ") mit seinen Werten entfernen?", "Schritt entfernen",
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
            bool step = item?.Step != null;
            int index = item == null ? -1 : _items.IndexOf(item);
            CopyStepButton.IsEnabled = step;
            RemoveStepButton.IsEnabled = step;
            UpButton.IsEnabled = step && index > 1;
            DownButton.IsEnabled = step && index < _items.Count - 1;
        }

        private void MaterialTest_Click(object sender, RoutedEventArgs e) =>
            new MaterialTestWindow(Profile, Connection, place: test =>
            {
                if (!ConfirmDiscard()) return false;
                ShowMaterialTest(test);
                return true;
            }, material: TestMaterial()) { Owner = this }.ShowDialog();

        /// <summary>Das gewählte Material, oder null ohne Auswahl oder wenn es das nicht mehr gibt.</summary>
        private SvgMaterial TestMaterial() => _settings.Materials.FirstOrDefault(m => m.Name == _settings.Placement.Material);

        /// <summary>
        /// Leert die Zeichnung und legt den Materialtest hinein, an die eingestellte Lage. Er ist danach eine Zeichnung wie jede andere:
        /// Jedes Feld ist ein Objekt mit eigenen Werten im ersten Laserschritt.
        /// </summary>
        private void ShowMaterialTest(LaserMaterialTestSettings test)
        {
            var (drawing, objects) = LaserMaterialTest.ToDrawing(test, Profile, TestMaterial());
            var step = _settings.Steps.FirstOrDefault(s => s.Operation == SvgOperation.Laser);
            // Noch nicht übernommene Werte aus einer früheren Datei gehören zur bisherigen Zeichnung.
            BindObjects();
            StartNewDrawing();
            foreach (var laser in _settings.Steps.Where(s => s.Operation == SvgOperation.Laser)) laser.Objects = new List<SvgObjectSetting>();
            _ui.LastBoard = null;
            _ui.TrySave(UiStatePath);
            if (step == null)
            {
                step = SvgStep.Create(SvgOperation.Laser);
                _settings.Steps.Insert(0, step);
                _items.Insert(1, ItemFor(step));
                Renumber();
            }
            SvgObjects.Store(step, objects);
            _drawing = drawing;
            _dirty = true;
            MoveTool.IsChecked = true;
            BoardName.Text = drawing.Name;
            ApplyDrawing(drawing, "Materialtest");
            ShowDetail(_items[0]);
            double scale = _settings.Placement.Scale;
            SetStatus("Materialtest liegt in der Zeichnung. Materialstärke " + _settings.Placement.MaterialHeight.ToString("0.##", De) + " mm prüfen, platzieren, dann links den Laserschritt wählen und starten."
                + (scale == 100 ? "" : " Achtung: Die Größe steht auf " + scale.ToString("0.#", De) + " %."));
        }

        /// <summary>Materialtest, den eine frühere Version neben der Zeichnung gespeichert hat. False: es gibt keinen.</summary>
        private bool RestoreMaterialTest()
        {
            if (_ui.MaterialTest is not { } test) return false;
            try { ShowMaterialTest(test); }
            catch (ArgumentException) { return false; }
            _ui.MaterialTest = null;
            _ui.TrySave(UiStatePath);
            return true;
        }

        private string MaterialName() => _settings.Placement.Material;

        private void Materials_Click(object sender, RoutedEventArgs e) => EditValues(new MaterialWindow(_settings, SaveSettings));

        private void Presets_Click(object sender, RoutedEventArgs e) => EditValues(new PresetWindow(_settings, SaveSettings));

        private void EditValues(Window dialog)
        {
            dialog.Owner = this;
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
            SvgObjectFile objectFile;
            string damaged = null;
            try
            {
                (drawing, objectFile, damaged) = await Task.Run(() =>
                {
                    var loaded = SvgImporter.Load(path);
                    var file = LoadObjectFile(path, out string kept);
                    return (loaded, file, kept);
                });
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
            OpenObjects(objectFile);
            _dirty = false;
            UndoButton.IsEnabled = false;
            _ui.LastBoard = path;
            _ui.TrySave(UiStatePath);
            // Eine Farbe, die es in dieser Datei nicht gibt, würde nichts auswählen: dann wieder alle.
            foreach (var target in _settings.Steps.SelectMany(s => s.Sections))
            {
                if (target.Color != SvgSettings.AllColors && !drawing.Colors.Contains(target.Color, StringComparer.OrdinalIgnoreCase))
                    target.Color = SvgSettings.AllColors;
            }
            BindObjects();
            foreach (var item in _items) item.Refresh();
            DiscardDraft();
            _undo.Clear();
            ClearSelection();
            SaveSettings();
            _lastSaveFolder = _ui.SaveFolders.TryGetValue(path, out var folder) && Directory.Exists(folder) ? folder : null;
            OpenFolderButton.Visibility = Visibility.Collapsed;
            foreach (var item in _items) { item.WasOpened = false; Clear(item); }

            BoardName.Text = drawing.Name;
            UpdateColorChoices(CurrentColor);
            UpdateDrawingInfo();
            UpdateMachineText();
            StepList.SelectedIndex = 0;
            SetStatus("Geladen: " + path);
            RecomputeAll();
            ShowDetail(_items[0]);
            if (damaged != null)
                MessageBox.Show(this, "Die gespeicherte Auswahl der Objekte war nicht lesbar. Es gilt der Vorschlag; die alte Datei liegt noch hier:\n" + damaged,
                    "SVG öffnen", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        /// <summary>Die Auswahl neben der SVG. Eine beschädigte Datei wird umbenannt, nicht überschrieben.</summary>
        private static SvgObjectFile LoadObjectFile(string svgPath, out string damaged)
        {
            damaged = null;
            try { return SvgObjectFile.Load(svgPath); }
            catch (System.Text.Json.JsonException)
            {
                string path = SvgObjectFile.PathFor(svgPath);
                damaged = path + ".defekt";
                File.Move(path, damaged, overwrite: true);
                return null;
            }
        }

        /// <summary>Die Laserschritte auf die Auswahl der neuen Zeichnung umstellen.</summary>
        private void OpenObjects(SvgObjectFile file)
        {
            _objectFile = file ?? new SvgObjectFile();
            _objectFileWarned = false;
            SvgObjectFile.Open(file, _drawing, _settings);
        }

        /// <summary>
        /// Schreibt die Auswahl neben die SVG, bei ungespeicherter Zeichnung neben den Entwurf. Geht das nicht, bleibt sie in den Einstellungen.
        /// </summary>
        private void SaveObjects()
        {
            string svg = _dirty ? DraftPath : _drawingPath;
            if (_drawing == null || svg == null) return;
            try
            {
                _objectFile.Save(svg, _settings);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                SvgObjectFile.KeepInSettings(_settings);
                if (_objectFileWarned) return;
                _objectFileWarned = true;
                MessageBox.Show(this, "Die Auswahl der Objekte konnte nicht neben der SVG gespeichert werden. Sie bleibt in den Einstellungen der App.\n" + ex.Message,
                    "Auswahl speichern", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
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
            SaveObjects();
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
            Photos.Brightness = _ui.PhotoBrightness ?? 75;
        }

        private void SaveWindow()
        {
            var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            _ui.Left = bounds.Left;
            _ui.Top = bounds.Top;
            _ui.Width = bounds.Width;
            _ui.Height = bounds.Height;
            _ui.Maximized = WindowState == WindowState.Maximized;
            _ui.PhotoBrightness = Photos.Brightness;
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
                // Erst rechnen, wenn der Schritt gebraucht wird: Nicht jeder in der Liste gehört zu diesem Motiv.
                if (!item.WasOpened && !ReferenceEquals(StepList.SelectedItem, item))
                {
                    _computeVersion[item] = (_computeVersion.TryGetValue(item, out int v) ? v : 0) + 1;
                    Clear(item);
                    continue;
                }
                item.WasOpened = true;
                _ = ComputeAsync(item, drawing, settings, item.Step?.Clone(), profile);
            }
            UpdateBusy();
            UpdateTotals();
        }

        private static void Clear(StepItem item)
        {
            item.Outputs = null;
            item.GCode = null;
            item.Moves = null;
            item.Error = null;
            item.IsBusy = false;
            item.IsSaved = false;
            item.Summary = item.IsOverview ? "" : "wird beim Anklicken berechnet";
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
                var (outputs, gcode, moves) = await Task.Run(() =>
                {
                    var placed = SvgPlanner.Place(drawing, settings.Placement);
                    var sections = SvgPlanner.Plan(placed, step, settings, profile, progress, drawing);
                    var parts = sections.Select(s => s.Output).ToList();
                    return (sections, parts.Count == 0 ? null : StepOutput.BuildGCode(parts, profile), parts.Count == 0 ? null : StepOutput.Simulate(parts, profile));
                });
                if (_computeVersion[item] != version) return;
                item.Outputs = outputs;
                item.GCode = gcode;
                item.Moves = moves;
                item.MoveTimes = moves == null ? null : CumulativeTimes(moves);
                item.Summary = gcode == null ? "nichts zu tun" : Duration(gcode.Statistics.EstimatedSeconds) + " · " + PathSummary(outputs);
            }
            catch (Exception ex)
            {
                if (_computeVersion[item] != version) return;
                item.Outputs = null;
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
                // Ohne Berechnung (kein Schritt offen) bleibt die letzte Meldung stehen.
                if (!_computeTime.IsRunning && _measureResult == null) return;
                _computeTime.Stop();
                SetStatus(_measureResult ?? (_lastSaveFolder != null ? StatusText.Text : "Fertig berechnet in " + _computeTime.Elapsed.TotalSeconds.ToString("0.0", De) + " s."));
                _measureResult = null;
            }
            else if (busy) SetStatus("Berechne Werkzeugwege …");
        }

        private void UpdateTotals()
        {
            var item = StepList.SelectedItem as StepItem;
            SaveStepButton.IsEnabled = Ready(item);
            StartLaserButton.IsEnabled = Ready(item);
            StartText.Text = Ready(item) && item.Tool == Tool.Spindle ? "CNC starten …" : "Laser starten …";
            System.Windows.Automation.AutomationProperties.SetName(StartLaserButton, StartText.Text);
            int steps = _items.Count(i => !i.IsOverview);
            TotalText.Text = item?.IsOverview == false
                ? "Gewählt: " + item.NumberText + " " + item.Title + (Ready(item) ? " · " + Duration(item.GCode.Statistics.EstimatedSeconds) : "")
                : steps + (steps == 1 ? " Schritt" : " Schritte") + "\nZum Speichern oder Starten einen Schritt wählen.";
        }

        /// <summary>Ein Schritt mit fertigem, aktuellem G-Code.</summary>
        private static bool Ready(StepItem item) => item?.IsOverview == false && item.GCode != null && !item.IsBusy && !item.HasError;

        private static string PathSummary(IReadOnlyList<SvgSectionOutput> outputs)
        {
            int count = outputs.Sum(o => o.Output.Paths.Count);
            return count.ToString("N0", De) + (count == 1 ? " Bahn" : " Bahnen") + ", " + (outputs.Sum(o => o.Output.PathLength) / 1000).ToString("0.0", De) + " m";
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
            // Gezielt wird nur in „Motiv und Lage“.
            if (item?.IsOverview == false) Photos.CancelPick();
            if (item != null && !item.IsOverview && item.Outputs == null && !item.IsBusy && !item.HasError)
                Recompute(new[] { item });
            UpdateTotals();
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
                DetailIcon.Source = Icons.Vector;
                InstructionText.Text = StepItem.Overview().Instructions;
                FormHost.Content = null;
                DetailStats.Text = "";
                if (!keepView) { Preview.ClearLayers(); Preview.ZoomToFit(Bounds2D.Empty); }
                return;
            }

            DetailTitle.Text = item.Title;
            DetailIcon.Source = item.Icon;
            InstructionText.Text = item.Instructions;
            if (item.IsOverview)
            {
                DetailSubtitle.Text = "Lage auf der Maschine und Material";
                var b = _drawing == null ? Bounds2D.Empty : Placed()?.Bounds ?? Bounds2D.Empty;
                DetailStats.Text = b.IsEmpty ? "" : "X " + b.MinX.ToString("0.0", De) + " … " + b.MaxX.ToString("0.0", De)
                    + " · Y " + b.MinY.ToString("0.0", De) + " … " + b.MaxY.ToString("0.0", De) + " mm";
            }
            else
            {
                DetailSubtitle.Text = "Schritt " + item.Number + " · " + item.ToolText + " · " + FileName(item);
                DetailStats.Text = Stats(item);
            }

            if (!keepView || FormHost.Tag != (object)item)
            {
                var colors = new List<string> { SvgSettings.AllColors };
                if (_drawing != null) colors.AddRange(_drawing.Colors);
                var choices = new Dictionary<string, IReadOnlyList<string>> { ["Color"] = colors };
                choices[nameof(ISvgMillSection.Preset)] = _settings.Presets.Select(p => p.Name).Prepend(SvgPreset.Custom).ToList();
                choices[nameof(SvgPlacementSettings.Material)] = _settings.Materials.Select(m => m.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).Prepend(SvgMaterial.None).ToList();
                System.Windows.Controls.Button EditButton(string tip, RoutedEventHandler click)
                {
                    var button = new System.Windows.Controls.Button
                    {
                        Content = "Bearbeiten …", ToolTip = tip, Style = (Style)FindResource("FlatButton"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0),
                    };
                    System.Windows.Automation.AutomationProperties.SetName(button, tip);
                    button.Click += click;
                    return button;
                }
                PropertyForm Form(object target)
                {
                    var form = new PropertyForm(target, choices);
                    form.Changed += (s, e) => OnSettingsChanged(item);
                    return form;
                }
                if (item.IsOverview)
                {
                    var form = Form(_settings.Placement);
                    // Der Messwert landet in diesem Feld, deshalb sitzt der Knopf daneben.
                    form.SetAction(nameof(SvgPlacementSettings.MaterialHeight), Photos.MeasureButton);
                    form.SetAction(nameof(SvgPlacementSettings.Material), EditButton("Materialien bearbeiten", Materials_Click));
                    FormHost.Content = form;
                }
                else if (item.Tool == Tool.Laser) FormHost.Content = LaserForm(item);
                else
                {
                    var form = Form(item.Step.Sections[0]);
                    form.SetAction(nameof(ISvgMillSection.Preset), EditButton("Fräservorlagen bearbeiten", Presets_Click));
                    FormHost.Content = form;
                }
                FormHost.Tag = item;
            }
            ShowPreview(item, keepView);
        }

        // ---------- Objekte im Laserschritt ----------

        private ObjectList _objectList;
        private StepItem _objectItem;

        /// <summary>Alle Objekte mit ihrer Bearbeitung, darunter die Werte der benutzerdefinierten und, wo nötig, die gemeinsamen.</summary>
        private FrameworkElement LaserForm(StepItem item)
        {
            var panel = new System.Windows.Controls.StackPanel();
            if (_drawing == null || _drawing.Paths.Count == 0)
            {
                panel.Children.Add(new System.Windows.Controls.TextBlock { Text = "Die Zeichnung ist noch leer.", Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush") });
                _objectList = null;
                return panel;
            }
            var list = new ObjectList(_drawing, _settings.Placement.Scale / 100);
            var custom = new System.Windows.Controls.ContentControl { Focusable = false };
            var shared = new System.Windows.Controls.StackPanel();
            (_objectList, _objectItem) = (list, item);

            void Changed()
            {
                OnSettingsChanged(item);
                RefreshRows(item, list);
            }
            list.SelectionChanged += () =>
            {
                custom.Content = CustomForm(item, list, Changed);
                UpdateObjectOverlay();
            };
            list.WorkChosen += (indices, work) =>
            {
                var objects = Objects(item.Step);
                var changed = indices.Select(i => objects[i]).ToList();
                foreach (var o in changed) SvgObjects.Choose(o, work, item.Step, _settings);
                SvgObjects.Store(item.Step, changed);
                Changed();
                custom.Content = CustomForm(item, list, Changed);
                ShowShared(item, shared, Changed);
            };
            list.ResetRequested += () =>
            {
                int count = Objects(item.Step).Count(o => !o.IsProposal);
                if (MessageBox.Show(this, (count == 1 ? "1 Objekt" : count + " Objekte") + " zurücksetzen? Danach gilt überall: Flächen gravieren, Linien schneiden.", "Auf Standard zurücksetzen",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                    return;
                SvgObjects.Reset(item.Step, _drawing, _settings);
                Changed();
                custom.Content = CustomForm(item, list, Changed);
                ShowShared(item, shared, Changed);
            };
            RefreshRows(item, list);
            ShowShared(item, shared, Changed);
            panel.Children.Add(list);
            panel.Children.Add(custom);
            panel.Children.Add(shared);
            return panel;
        }

        private void RefreshRows(StepItem item, ObjectList list)
        {
            var objects = Objects(item.Step);
            foreach (var row in list.Rows)
            {
                string values;
                try { values = ValuesText(SvgObjects.Effective(objects[row.Index], item.Step, _settings)); }
                catch (InvalidOperationException ex) { values = ex.Message; }
                row.Show(objects[row.Index].Work, values);
            }
            list.CanReset = objects.Any(o => !o.IsProposal);
        }

        private static string ValuesText(ISvgLaserSection s)
        {
            if (s == null) return "bleibt unberührt";
            string how = s switch
            {
                { Work: SvgLaserWork.Cut } => "schneiden",
                SvgLaserFillSettings { HatchRest: false } f => f.ContourPasses + (f.ContourPasses == 1 ? " Konturbahn" : " Konturbahnen"),
                SvgLaserFillSettings or SvgLaserLineSettings { HatchRest: true } => "füllen",
                _ => "nachfahren",
            };
            return (s.FocusOffset == 0 ? "" : "Höhe " + s.FocusOffset.ToString("+0.##;-0.##", De) + " · ") + how + " · " + s.Feed + " mm/min · " + s.Power.ToString("0.#", De) + " %" + (s.Passes > 1 ? " · " + s.Passes + "×" : "");
        }

        /// <summary>Nur anbieten, was die Maschine kann und was mit diesem Material etwas bewirkt.</summary>
        private bool IsLaserFieldHidden(ISvgLaserSection s, string name)
        {
            bool material = MaterialName() != SvgMaterial.None;
            return name switch
            {
                nameof(ISvgLaserSection.Color) => true,
                nameof(ISvgLaserSection.OwnValues) => !material,
                nameof(ISvgLaserSection.Feed) or nameof(ISvgLaserSection.Power) or nameof(ISvgLaserSection.Passes) => material && !s.OwnValues,
                nameof(ISvgLaserSection.Thickness) or nameof(ISvgLaserSection.FocusThrough) => !Profile.CanMoveLaserFocus() || SvgPlanner.Passes(s, _settings) <= 1,
                nameof(ISvgLaserSection.FocusOffset) => !Profile.CanMoveLaserFocus(),
                _ => false,
            };
        }

        /// <summary>Die Werte der markierten benutzerdefinierten Objekte. Eine Änderung gilt für alle markierten derselben Art.</summary>
        private FrameworkElement CustomForm(StepItem item, ObjectList list, Action changed)
        {
            var objects = Objects(item.Step);
            var selected = list.Selected.Where(i => objects[i].Work == SvgObjectWork.Custom && objects[i].Custom != null).ToList();
            var panel = new System.Windows.Controls.StackPanel();
            foreach (var kind in selected.GroupBy(i => objects[i].IsFill))
            {
                var indices = kind.ToList();
                // Das Formular zeigt die Werte des ersten; beim Ändern bekommen alle nur das geänderte Feld.
                var target = objects[indices[0]].Custom;
                var form = new PropertyForm(target, null, null, name => IsLaserFieldHidden(target, name));
                var fields = target.GetType().GetProperties().Where(p => p.CanWrite && p.CanRead).ToList();
                var before = fields.ToDictionary(p => p, p => p.GetValue(target));
                form.Changed += (s, e) =>
                {
                    var edited = fields.Where(p => !Equals(p.GetValue(target), before[p])).ToList();
                    var now = Objects(item.Step);
                    var changedObjects = indices.Select(i => now[i]).Where(o => o.Custom != null).ToList();
                    foreach (var o in changedObjects)
                        foreach (var p in edited) p.SetValue(o.Custom, p.GetValue(target));
                    foreach (var p in edited) before[p] = p.GetValue(target);
                    SvgObjects.Store(item.Step, changedObjects);
                    changed();
                };
                string names = indices.Count == 1 ? "Objekt " + (indices[0] + 1) : indices.Count + (kind.Key ? " Flächen" : " Linien");
                panel.Children.Add(Boxed("Benutzerdefiniert: " + names, form));
            }
            return panel;
        }

        /// <summary>Ohne Material die Werte zu „Gravieren“ und „Schneiden“, sonst höchstens der Fokusweg beim Schneiden.</summary>
        private void ShowShared(StepItem item, System.Windows.Controls.StackPanel host, Action changed)
        {
            host.Children.Clear();
            var works = Objects(item.Step).Select(o => o.Work).ToHashSet();
            bool material = MaterialName() != SvgMaterial.None;
            foreach (var (work, section) in new[] { (SvgObjectWork.Engrave, (ISvgLaserSection)item.Step.Sections[0]), (SvgObjectWork.Cut, (ISvgLaserSection)item.Step.Sections[1]) })
            {
                if (!works.Contains(work)) continue;
                var laser = work == SvgObjectWork.Cut ? SvgLaserWork.Cut : SvgLaserWork.Engrave;
                bool passes = work == SvgObjectWork.Cut && Profile.CanMoveLaserFocus();
                int Count() => _settings.SelectedMaterial is { } m ? m.PassesFor(laser) : section.Passes;
                if (material && !(passes && Count() > 1)) continue;
                // Die Felder zur Form gehören zu den Objekten; hier zählen nur die Werte.
                section.Work = laser;
                var form = new PropertyForm(section, null, null, name => name switch
                {
                    nameof(ISvgLaserSection.Feed) or nameof(ISvgLaserSection.Power) or nameof(ISvgLaserSection.Passes) => material,
                    nameof(ISvgLaserSection.Thickness) or nameof(ISvgLaserSection.FocusThrough) => !(passes && Count() > 1),
                    _ => true,
                });
                form.Changed += (s, e) => changed();
                host.Children.Add(Boxed("Alle zum " + ObjectRow.WorkNames[(int)work], form));
            }
        }

        private FrameworkElement Boxed(string title, FrameworkElement form)
        {
            form.Margin = new Thickness(0, 10, 0, 0);
            var content = new System.Windows.Controls.StackPanel();
            content.Children.Add(new System.Windows.Controls.TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Foreground = (System.Windows.Media.Brush)FindResource("TextBrush") });
            content.Children.Add(form);
            return new System.Windows.Controls.Border
            {
                BorderBrush = (System.Windows.Media.Brush)FindResource("LineBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 10, 12, 2), Margin = new Thickness(0, 0, 0, 10), Child = content,
            };
        }

        /// <summary>Die markierten Objekte in der Vorschau hervorheben.</summary>
        private void UpdateObjectOverlay()
        {
            var placed = _objectList != null && ReferenceEquals(StepList.SelectedItem, _objectItem) ? Placed() : null;
            var lines = placed == null ? null : _objectList.Selected.Where(i => i < placed.Paths.Count).SelectMany(i => placed.Paths[i].Subpaths).ToList();
            if (lines == null || lines.Count == 0) Preview.SetOverlay(null, null, default);
            else Preview.SetOverlay(lines, null, Drawing.Color.FromArgb(90, 170, 255));
        }

        /// <summary>Klick in die Vorschau eines Laserschritts markiert das Objekt in der Liste.</summary>
        private void OnPreviewClicked(GdiRender.GdiRenderControl.EditMouseEventArgs e)
        {
            if (_objectList == null || !(StepList.SelectedItem is StepItem item) || !ReferenceEquals(item, _objectItem) || !ReferenceEquals(FormHost.Tag, item)) return;
            if (Placed() is not { } placed) return;
            _objectList.Select(SvgEditing.HitTest(placed, e.Position, 6 * e.MillimetersPerPixel), (e.Modifiers & System.Windows.Forms.Keys.Control) != 0);
        }

        private string Stats(StepItem item)
        {
            if (item.HasError) return "Fehler: " + item.Error;
            if (_drawing == null) return "";
            if (item.IsBusy || item.Outputs == null) return "Wird berechnet …";
            if (item.GCode == null) return item.Tool == Tool.Laser ? "Nichts zu tun: Kein Objekt wird gelasert." : "Nichts zu tun: keine passenden Flächen oder Linien.";
            var s = item.GCode.Statistics;
            string text = item.GCode.Lines.Count.ToString("N0", De) + " Zeilen · " + Duration(s.EstimatedSeconds) + "\n"
                + "X " + s.MinX.ToString("0.0", De) + " … " + s.MaxX.ToString("0.0", De)
                + " · Y " + s.MinY.ToString("0.0", De) + " … " + s.MaxY.ToString("0.0", De) + " mm";
            if (Profile.LaserFocusHeight == null && item.Outputs.Any(o => o.Settings is ISvgLaserSection { FocusOffset: not 0 }))
                text += "\nVerschiedene Höhen wirken nur mit „Laser starten“, nicht beim Speichern oder Senden.";
            const int max = 6;
            var groups = item.Outputs.Where(o => o.Settings is ISvgLaserSection).ToList();
            foreach (var group in groups.Take(groups.Count > max ? max - 1 : max))
            {
                var section = (ISvgLaserSection)group.Settings;
                int count = group.Objects.Count;
                text += "\n" + StepItem.NameOf(section) + " (" + count + (count == 1 ? " Objekt): " : " Objekte): ") + section.Feed + " mm/min, " + section.Power.ToString("0.#", De) + " %"
                    + (section.Passes > 1 ? ", " + section.Passes + " Durchgänge" : "")
                    + (section.FocusOffset == 0 ? "" : ", Höhe " + section.FocusOffset.ToString("+0.##;-0.##", De) + " mm");
                double depth = section.FocusThrough ? _settings.Placement.MaterialHeight : section.Thickness;
                if (section.Work != SvgLaserWork.Cut || section.Passes <= 1 || depth <= 0 || Profile.LaserFocusHeight == null) continue;
                text += "\nFokus je Durchgang " + (depth / section.Passes).ToString("0.###", De) + " mm tiefer, Z " + string.Join(" → ",
                        SvgPlanner.FocusPasses(Array.Empty<Polyline>(), section.Passes, depth, _settings.Placement.MaterialHeight)
                            .Select(p => (Profile.LaserFocusHeight.Value + p.MaterialHeight).ToString("0.##", De)));
            }
            if (groups.Count > max) text += "\n… und " + (groups.Count - max + 1) + " weitere Wertesätze";
            return text;
        }

        private void OnSettingsChanged(StepItem item)
        {
            SaveSettings();
            if (item.IsOverview)
            {
                // Lage, Größe und Material gelten für alle Bearbeitungen.
                foreach (var step in _items) step.Refresh();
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
            else
            {
                AddLines(SvgPlanner.Context(placed), muted, 0, "Motiv zur Orientierung", movable: true);
                var named = new HashSet<string>();
                foreach (var (section, output, _) in item.Outputs ?? Array.Empty<SvgSectionOutput>())
                {
                    var color = ToDrawing(item.ColorOf(section));
                    bool milled = output.Tool == Tool.Spindle;
                    var c = milled ? Drawing.Color.FromArgb(150, color) : Drawing.Color.FromArgb(255, color);
                    string legend = milled ? "Fräsbahnen (Fräserbreite)" : "Laser: " + StepItem.NameOf((ISvgLaserSection)section);
                    AddLines(output.Paths, c, (float)output.LineWidth, named.Add(legend) ? legend : null, movable: true, toolpath: true);
                    if (output.Tabs.Count > 0)
                        AddLines(output.Tabs, Drawing.Color.FromArgb(245, 245, 245), (float)output.LineWidth, "Haltestege", movable: true, toolpath: true);
                }
            }
            AddOrigin(placed.Bounds);
            // Verschieben und Zeichnen nur in „Motiv und Lage“; die Schritte zeigen nur, was gefahren wird.
            Preview.MovableBounds = item.IsOverview && MoveTool.IsChecked == true ? placed.Bounds : Bounds2D.Empty;
            Preview.EditMode = item.IsOverview && MoveTool.IsChecked != true;
            if (item.IsOverview) UpdateSelectionOverlay(default);
            else UpdateObjectOverlay();
            UpdatePlayback(item, keepView);

            if (!keepView)
            {
                var fit = placed.Bounds.IsEmpty ? new Bounds2D(0, 0, 100, 100) : placed.Bounds.Include(new Point2D(0, 0));
                if (item.Outputs?.Count > 0) fit = fit.Include(Bounds2D.Of(item.Outputs.SelectMany(o => o.Output.Paths).SelectMany(l => l.Points)));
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
                (float)(item.Outputs?.Count > 0 ? item.Outputs.Min(o => o.Output.LineWidth) : 0));
            bool same = keepPosition && ReferenceEquals(_playbackItem, item) && PlaybackSlider.Maximum == moves.Count;
            double position = same ? PlaybackSlider.Value : moves.Count;
            _playbackItem = item;
            if (FollowsJob) position = _job.Done;
            PlaybackSlider.Maximum = moves.Count;
            PlaybackSlider.Value = position;
            Preview.PlaybackPosition = (int)position;
            PlaybackBar.Visibility = Visibility.Visible;
            ShowPlaybackMode();
            UpdatePlaybackText();
        }

        // Der zuletzt aus der App gestartete Laserauftrag, solange er läuft.
        private JobProgress _job;

        private bool FollowsJob => _job != null && ReferenceEquals(_playbackItem?.Moves, _job.Moves);

        /// <summary>Zeigt den laufenden Auftrag in der Vorschau: Gelasertes kräftig, der Rest blass.</summary>
        private void FollowJob(GCodeFile started, IReadOnlyList<SimulatedMove> moves)
        {
            if (started == null || moves == null) return;
            _job = new JobProgress(started, moves);
            ShowJob();
        }

        private void ShowJob()
        {
            if (_job == null) return;
            _job.Update(Connection.Status);
            if (FollowsJob) PlaybackSlider.Value = _job.Done;
            // Danach bleibt der letzte Stand stehen und lässt sich wieder abspielen.
            if (_job.Ended) _job = null;
            ShowPlaybackMode();
        }

        private void ShowPlaybackMode()
        {
            PlaybackSlider.IsEnabled = !FollowsJob;
            PlaybackLabel.Text = FollowsJob ? "Gelasert" : "Abspielen";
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
            if (legend != null) Preview.AddLegend(legend, Drawing.Color.FromArgb(255, color));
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
            if (!(StepList.SelectedItem is StepItem item) || !Ready(item)) return;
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

        private void UpdateOctoPrintButton()
        {
            if (OctoPrintButton == null) return;
            OctoPrintButton.Visibility = MachineConnections.IsConfigured(Profile) ? Visibility.Visible : Visibility.Collapsed;
            SendText.Text = OctoPrintSender.Caption(Profile) + " …";
            StartLaserButton.Visibility = MachineConnections.IsDirect(Profile) ? Visibility.Visible : Visibility.Collapsed;
            if (!MachineConnections.IsDirect(Profile)) Photos.Clear();
            Connection.SetProfile(Profile);
        }

        /// <summary>Den gewählten Schritt an die Maschine oder an OctoPrint senden.</summary>
        private async void SendToOctoPrint_Click(object sender, RoutedEventArgs e)
        {
            if (!(StepList.SelectedItem is StepItem item) || !Ready(item)) return;
            var gcode = item.GCode;
            var program = new OctoPrintProgram(FileName(item), item.Tool, () => gcode);
            string result = await OctoPrintSender.SendAsync(this, Profile, new[] { program }, SetStatus, SetBusy, Connection.Connection);
            if (result != null) SetStatus(result);
        }

        /// <summary>Zum Zielen für Foto oder Messung ruhen die Zeichenwerkzeuge.</summary>
        private void OnPickChanged()
        {
            if (Photos.PicksPoint)
            {
                foreach (var tool in new[] { MoveTool, SelectTool, LineTool, RectTool, CircleTool, EllipseTool }) tool.IsChecked = false;
                ClearSelection();
                Preview.EditMode = true;
                if (StepList.SelectedIndex > 0) StepList.SelectedIndex = 0;
                else ShowDetail(StepList.SelectedItem as StepItem, keepView: true);
            }
            else if (MoveTool.IsChecked != true && SelectTool.IsChecked != true && CurrentShape == null) MoveTool.IsChecked = true;
        }

        // Bleibt stehen, bis das Neuberechnen mit der gemessenen Stärke fertig ist.
        private string _measureResult;

        private void OnThicknessMeasured(double thickness, string result)
        {
            _settings.Placement.MaterialHeight = thickness;
            if (_drawing != null) _measureResult = result;
            SaveSettings();
            RecomputeAll();
            UpdateDrawingInfo();
            if (StepList.SelectedItem is StepItem item)
            {
                if (item.IsOverview) FormHost.Tag = null;
                ShowDetail(item, keepView: true);
            }
        }

        /// <summary>Den gewählten Schritt direkt starten, mit Laser oder Spindel.</summary>
        private async void StartLaser_Click(object sender, RoutedEventArgs e)
        {
            // Eine eben geänderte Einstellung rechnet noch: nicht mit den alten Bahnen starten.
            if (Photos.IsBusy || !(StepList.SelectedItem is StepItem item) || !Ready(item)) return;
            var outputs = item.Outputs.Select(o => o.Output).ToList();
            if (item.Tool == Tool.Spindle)
            {
                string bit = "Fräser " + outputs[0].LineWidth.ToString("0.0#", De) + " mm (" + item.Title + ")";
                await CncStarter.RunAsync(this, Connection, Photos, Profile, _drawing?.Name ?? "svg", bit, _settings.Placement.MaterialHeight,
                    profile => StepOutput.BuildGCode(outputs, profile), SetStatus);
                return;
            }
            var moves = item.Moves;
            FollowJob(await LaserStarter.RunAsync(this, Connection, Photos, Profile, _drawing?.Name ?? "svg", _settings.Placement.MaterialHeight,
                profile => StepOutput.BuildGCode(outputs, profile), SetStatus), moves);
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
            Preview.Clicked += (s, e) => OnPreviewClicked(e);
            // Tasten in der Vorschau (WinForms) und im übrigen Fenster.
            Preview.KeyDown += (s, e) =>
            {
                if (!CanEdit) return;
                if (e.KeyCode == System.Windows.Forms.Keys.Delete) { DeleteSelected(); e.Handled = true; }
                else if (e.KeyCode == System.Windows.Forms.Keys.Z && e.Control) { Undo(); e.Handled = true; }
                else if (e.KeyCode == System.Windows.Forms.Keys.Escape) { ClearSelection(); e.Handled = true; }
            };
            PreviewKeyDown += (s, e) =>
            {
                bool ctrl = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0;
                bool alt = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Alt) != 0;
                var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
                if (ctrl && key == System.Windows.Input.Key.N) { New_Click(this, null); e.Handled = true; }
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
            Photos.CancelPick();
            bool edit = MoveTool.IsChecked != true;
            Preview.EditMode = edit;
            if (!edit || CurrentShape != null) ClearSelection();
            if (edit && _drawing == null) StartNewDrawing();
            // Gezeichnet wird in der Übersicht, dort ist das ganze Motiv zu sehen.
            if (edit && StepList.SelectedIndex != 0) StepList.SelectedIndex = 0;
            else ShowDetail(StepList.SelectedItem as StepItem, keepView: true);
        }

        private Point2D Snap(Point2D p) => new Point2D(Math.Round(p.X, 1), Math.Round(p.Y, 1));

        private void OnEditDown(GdiRender.GdiRenderControl.EditMouseEventArgs e)
        {
            if (Photos.PicksPoint) return;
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
            if (Photos.PicksPoint) return;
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

        private void OnEditUp(GdiRender.GdiRenderControl.EditMouseEventArgs e)
        {
            if (Photos.PicksPoint) return;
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
            // Ein verschobenes oder umgefärbtes Objekt behält seine Bearbeitung.
            if (changed.Paths.Count == _drawing.Paths.Count)
                for (int i = 0; i < changed.Paths.Count; i++)
                    if (!ReferenceEquals(changed.Paths[i], _drawing.Paths[i]))
                        foreach (var step in _settings.Steps) SvgObjects.Carry(step, _drawing.Paths[i], changed.Paths[i]);
            _undo.Push((_drawing, _settings.Placement.OffsetX, _settings.Placement.OffsetY, _state));
            _state = ++_nextState;
            SvgEditing.KeepInPlace(_drawing, changed, _settings.Placement);
            ApplyDrawing(changed, status);
        }

        private void ApplyDrawing(VectorDrawing drawing, string status)
        {
            _drawing = drawing;
            BindObjects();
            foreach (var item in _items) item.Refresh();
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
            OpenObjects(null);
            _dirty = false;
            _undo.Clear();
            UndoButton.IsEnabled = false;
            _selected = -1;
            DiscardDraft();
            _lastSaveFolder = null;
            OpenFolderButton.Visibility = Visibility.Collapsed;
            foreach (var item in _items) { item.WasOpened = false; Clear(item); }
            BoardName.Text = "Neue Zeichnung";
            UpdateColorChoices(CurrentColor);
            UpdateDrawingInfo();
            UpdateMachineText();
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
            SaveSettings();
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
            var answer = MessageBox.Show(this, "Die Zeichnung hat Änderungen, die noch nicht als SVG gespeichert sind. Jetzt speichern?\n\nBei „Nein“ geht auch verloren, was seitdem bei den Objekten im Laserschritt gewählt wurde.",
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
                if (File.Exists(SvgObjectFile.PathFor(DraftPath))) File.Delete(SvgObjectFile.PathFor(DraftPath));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>Ungespeicherte Zeichnung vom letzten Mal wieder öffnen. False: es gibt keine.</summary>
        private bool RestoreDraft()
        {
            if (!File.Exists(DraftPath)) return false;
            VectorDrawing draft;
            SvgObjectFile objectFile;
            string source = null, name = "Neu";
            try
            {
                draft = SvgImporter.Load(DraftPath);
                objectFile = LoadObjectFile(DraftPath, out _);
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
            OpenObjects(objectFile);
            BindObjects();
            foreach (var item in _items) item.Refresh();
            _drawingPath = source;
            _dirty = true;
            SaveDraft();
            SaveSettings();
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
