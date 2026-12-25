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
    /// Laser or mill SVG drawings: steps on the left in their order, preview with simple drawing in the middle,
    /// settings on the right. It shares the machine profiles with the board app; the settings are in svg.json.
    /// </summary>
    public partial class MainWindow : Window
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly string SettingsPath = Path.Combine(MachineLibrary.DefaultRoot, "svg.json");
        private static readonly string UiStatePath = Path.Combine(MachineLibrary.DefaultRoot, "svg-ui.json");
        private readonly UiState _ui = UiState.Load(UiStatePath, null);

        private readonly ObservableCollection<StepItem> _items = new ObservableCollection<StepItem>();
        private static readonly string DraftPath = DraftFile("");
        private static readonly string DraftSourcePath = MachineLibrary.DataFile("svg-draft.txt", "svg-entwurf.txt");
        private readonly SvgSettings _settings = SvgSettings.LoadOrDefault(SettingsPath);

        private static string DraftFile(string suffix)
        {
            // The choices next to the draft move along with it.
            if (suffix.Length == 0) DraftFile(Path.GetFileName(SvgObjectFile.PathFor("")));
            return MachineLibrary.DataFile("svg-draft.svg" + suffix, "svg-entwurf.svg" + suffix);
        }

        private readonly Dictionary<StepItem, int> _computeVersion = new Dictionary<StepItem, int>();
        private readonly Stopwatch _computeTime = new Stopwatch();
        private MachineLibrary _machines;
        private VectorDrawing _drawing;
        private string _drawingPath;
        // The choices per object as stored next to the SVG (or the draft).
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
            Preview.EmptyText = "Drag an SVG file here\nor choose “Open SVG …” at the top\nor draw your own with “New”";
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
                // A field being edited applies its value when it is left; so nothing is lost when closing.
                System.Windows.Input.Keyboard.ClearFocus();
                SaveWindow();
            };
            // Only when it is really closing, otherwise the printer would stay occupied for others.
            Closed += (s, e) => Connection.Shutdown();
            Connection.HeadMoved += position => Preview.HeadPosition = position;
            Connection.StateChanged += ShowJob;
            OpenMachines();
            CreateItems();
            ShowDetail(null);
            SetStatus("Ready.");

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
            // The preview is a WinForms control and does not receive the WPF events; dropping works on it directly.
            Preview.BoardMoved += (s, delta) => OnDrawingMoved(delta);
            Preview.AllowDrop = true;
            Preview.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(System.Windows.Forms.DataFormats.FileDrop) ? System.Windows.Forms.DragDropEffects.Copy : System.Windows.Forms.DragDropEffects.None;
            Preview.DragDrop += async (s, e) =>
            {
                if (e.Data.GetData(System.Windows.Forms.DataFormats.FileDrop) is string[] paths && paths.Length > 0 && ConfirmDiscard())
                    await LoadDrawing(paths[0]);
            };

            Loaded += async (s, e) => await Update.RefreshAsync();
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

        /// <summary>Processing per object of the drawing.</summary>
        private IReadOnlyList<SvgObjectSetting> Objects(SvgStep step) =>
            _drawing == null ? Array.Empty<SvgObjectSetting>() : SvgObjects.Resolve(step, _drawing, _settings);

        /// <summary>Transfer laser steps from an earlier file to the objects of the first drawing loaded.</summary>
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

        // ---------- Steps: add, copy, move, remove ----------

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
            if (MessageBox.Show(this, "Remove step " + item.Number + " “" + item.Title + "” (" + string.Join(", ", item.Details.Select(d => d.Text)) + ") with its values?", "Remove step",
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

        /// <summary>The selected material, or null without a selection or if it no longer exists.</summary>
        private SvgMaterial TestMaterial() => _settings.Materials.FirstOrDefault(m => m.Name == _settings.Placement.Material);

        /// <summary>
        /// Clears the drawing and puts the material test into it, at the configured position. Afterwards it is a drawing like any other:
        /// every field is an object with its own values in the first laser step.
        /// </summary>
        private void ShowMaterialTest(LaserMaterialTestSettings test)
        {
            var (drawing, objects) = LaserMaterialTest.ToDrawing(test, Profile, TestMaterial());
            var step = _settings.Steps.FirstOrDefault(s => s.Operation == SvgOperation.Laser);
            // Values from an earlier file that have not been transferred yet belong to the previous drawing.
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
            ApplyDrawing(drawing, "Material test");
            ShowDetail(_items[0]);
            double scale = _settings.Placement.Scale;
            SetStatus("The material test is in the drawing. Check the material thickness of " + _settings.Placement.MaterialHeight.ToString("0.##", Inv) + " mm, place it, then select the laser step on the left and start it."
                + (scale == 100 ? "" : " Warning: the size is set to " + scale.ToString("0.#", Inv) + " %."));
        }

        /// <summary>Material test that an earlier version saved next to the drawing. False: there is none.</summary>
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

        // ---------- Machine ----------

        private void OpenMachines()
        {
            try
            {
                _machines = MachineLibrary.Open(MachineLibrary.DefaultRoot);
                if (_machines.LoadErrors.Count > 0)
                    MessageBox.Show("Some machine profiles could not be read:\n" + string.Join("\n", _machines.LoadErrors),
                        "Machines", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show("The machine profiles could not be opened:\n" + ex.Message,
                    "Machines", MessageBoxButton.OK, MessageBoxImage.Error);
                throw;
            }
            UpdateMachineText();
        }

        private void UpdateMachineText()
        {
            UpdateOctoPrintButton();
            Title = (_drawing != null && _drawing.Name.Length > 0 ? _drawing.Name + " – " : "") + AppVersion.Title("SVGMiniFactory");
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            string before = MachineProfileStore.ToJson(Profile);
            var dialog = new SettingsWindow(_machines) { Owner = this };
            if (dialog.ShowDialog() == true) _ = Update.RefreshAsync();
            UpdateMachineText();
            if (MachineProfileStore.ToJson(Profile) == before) return;
            RecomputeAll();
            ShowDetail(StepList.SelectedItem as StepItem, keepView: true);
        }

        // ---------- Loading ----------

        private async void Open_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Open SVG drawing",
                Filter = "SVG drawing (*.svg)|*.svg|All files|*.*",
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
            SetStatus("Loading " + Path.GetFileName(path) + " …");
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
                SetStatus("Loading failed.");
                MessageBox.Show(this, "The SVG file could not be read:\n" + ex.Message, "Open SVG", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (version != _loadVersion) return;
            SetBusy(false);
            if (drawing.Paths.Count == 0)
            {
                SetStatus("No areas or lines found.");
                MessageBox.Show(this, "No visible areas or lines were found in \"" + path + "\".", "Open SVG", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _drawing = drawing;
            _drawingPath = path;
            OpenObjects(objectFile);
            _dirty = false;
            UndoButton.IsEnabled = false;
            _ui.LastBoard = path;
            _ui.TrySave(UiStatePath);
            // A colour that does not exist in this file would select nothing: then all again.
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
            SetStatus("Loaded: " + path);
            RecomputeAll();
            ShowDetail(_items[0]);
            if (damaged != null)
                MessageBox.Show(this, "The saved choices for the objects could not be read. The suggestion applies; the old file is still here:\n" + damaged,
                    "Open SVG", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        /// <summary>The choices next to the SVG. A damaged file is renamed, not overwritten.</summary>
        private static SvgObjectFile LoadObjectFile(string svgPath, out string damaged)
        {
            damaged = null;
            try { return SvgObjectFile.Load(svgPath); }
            catch (System.Text.Json.JsonException)
            {
                string path = SvgObjectFile.PathFor(svgPath);
                damaged = path + ".damaged";
                File.Move(path, damaged, overwrite: true);
                return null;
            }
        }

        /// <summary>Switch the laser steps to the choices of the new drawing.</summary>
        private void OpenObjects(SvgObjectFile file)
        {
            _objectFile = file ?? new SvgObjectFile();
            _objectFileWarned = false;
            SvgObjectFile.Open(file, _drawing, _settings);
        }

        /// <summary>
        /// Writes the choices next to the SVG, or next to the draft for an unsaved drawing. If that is not possible, they stay in the settings.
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
                MessageBox.Show(this, "The choices for the objects could not be saved next to the SVG. They stay in the settings of the app.\n" + ex.Message,
                    "Save choices", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void UpdateDrawingInfo()
        {
            if (_drawing == null) return;
            var placed = Placed();
            var b = placed?.Bounds ?? _drawing.Bounds;
            if (b.IsEmpty)
            {
                BoardInfo.Text = "Still empty · material " + _settings.Placement.MaterialHeight.ToString("0.##", Inv) + " mm";
                BoardWarning.Visibility = Visibility.Collapsed;
                return;
            }
            int fills = _drawing.Paths.Count(p => p.IsFill), lines = _drawing.Paths.Count - fills;
            BoardInfo.Text = b.Width.ToString("0.0", Inv) + " × " + b.Height.ToString("0.0", Inv) + " mm · "
                + fills + " areas · " + lines + " lines · " + _drawing.Colors.Count + (_drawing.Colors.Count == 1 ? " colour" : " colours")
                + " · material " + _settings.Placement.MaterialHeight.ToString("0.##", Inv) + " mm";
            BoardWarning.Visibility = Visibility.Collapsed;
        }

        /// <summary>The artwork on the machine, or null if the size is invalid.</summary>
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
                SetStatus("Settings could not be saved: " + ex.Message);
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

        // ---------- Calculation ----------

        private void RecomputeAll() => Recompute(_items.Where(i => !i.IsOverview));

        private void Recompute(IEnumerable<StepItem> items)
        {
            if (_drawing == null) return;
            // Calculations use a copy of the settings so that editing can continue meanwhile.
            var settings = _settings.Clone();
            var drawing = _drawing;
            var profile = Profile;
            foreach (var item in items.ToList())
            {
                // Calculate only when the step is needed: not every one in the list belongs to this artwork.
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
            item.Summary = item.IsOverview ? "" : "calculated when clicked";
        }

        private async Task ComputeAsync(StepItem item, VectorDrawing drawing, SvgSettings settings, SvgStep step, MachineProfile profile)
        {
            int version = _computeVersion.TryGetValue(item, out int v) ? v + 1 : 1;
            _computeVersion[item] = version;
            if (!_items.Any(i => i.IsBusy)) _computeTime.Restart();
            item.IsBusy = true;
            item.Error = null;
            item.Summary = "calculating …";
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
                    item.Summary = $"calculating … {percent} %";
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
                item.Summary = gcode == null ? "nothing to do" : Duration(gcode.Statistics.EstimatedSeconds) + " · " + PathSummary(outputs);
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
                // Without a calculation (no step open) the last message stays.
                if (!_computeTime.IsRunning && _measureResult == null) return;
                _computeTime.Stop();
                SetStatus(_measureResult ?? (_lastSaveFolder != null ? StatusText.Text : "Calculated in " + _computeTime.Elapsed.TotalSeconds.ToString("0.0", Inv) + " s."));
                _measureResult = null;
            }
            else if (busy) SetStatus("Calculating toolpaths …");
        }

        private void UpdateTotals()
        {
            var item = StepList.SelectedItem as StepItem;
            SaveStepButton.IsEnabled = Ready(item);
            StartLaserButton.IsEnabled = Ready(item);
            StartText.Text = Ready(item) && item.Tool == Tool.Spindle ? "Start CNC …" : "Start laser …";
            System.Windows.Automation.AutomationProperties.SetName(StartLaserButton, StartText.Text);
            int steps = _items.Count(i => !i.IsOverview);
            TotalText.Text = item?.IsOverview == false
                ? "Selected: " + item.NumberText + " " + item.Title + (Ready(item) ? " · " + Duration(item.GCode.Statistics.EstimatedSeconds) : "")
                : steps + (steps == 1 ? " step" : " steps") + "\nSelect a step to save or start.";
        }

        /// <summary>A step with finished, current G-code.</summary>
        private static bool Ready(StepItem item) => item?.IsOverview == false && item.GCode != null && !item.IsBusy && !item.HasError;

        private static string PathSummary(IReadOnlyList<SvgSectionOutput> outputs)
        {
            int count = outputs.Sum(o => o.Output.Paths.Count);
            return count.ToString("N0", Inv) + (count == 1 ? " path" : " paths") + ", " + (outputs.Sum(o => o.Output.PathLength) / 1000).ToString("0.0", Inv) + " m";
        }

        private static string Duration(double seconds)
        {
            if (seconds < 60) return "under 1 min";
            int minutes = (int)Math.Round(seconds / 60);
            return minutes < 60 ? "approx. " + minutes + " min" : "approx. " + minutes / 60 + " h " + (minutes % 60).ToString("00") + " min";
        }

        // ---------- Selection, form and preview ----------

        private void StepList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            var item = StepList.SelectedItem as StepItem;
            UpdateStepButtons();
            // Aiming is only possible in "Artwork and placement".
            if (item?.IsOverview == false) Photos.CancelPick();
            if (item != null && !item.IsOverview && item.Outputs == null && !item.IsBusy && !item.HasError)
                Recompute(new[] { item });
            UpdateTotals();
            ShowDetail(item);
        }

        private string FileName(StepItem item) =>
            (_drawing?.Name ?? "svg") + "_" + item.FileStem + (item.GCode?.Extension ?? Profile.FileExtensionFor(item.Tool));

        /// <summary>Drawing, deleting and undo are only available in "Artwork and placement" (or before opening for the first time).</summary>
        private bool CanEdit => !(StepList.SelectedItem is StepItem current) || current.IsOverview;

        private void ShowDetail(StepItem item, bool keepView = false)
        {
            SharedHint.Visibility = Visibility.Collapsed;
            EditBar.Visibility = item == null || item.IsOverview ? Visibility.Visible : Visibility.Collapsed;
            UpdateStepButtons();
            if (item == null)
            {
                DetailTitle.Text = "Welcome";
                DetailSubtitle.Text = "Open an SVG drawing to start.";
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
                DetailSubtitle.Text = "Position on the machine and material";
                var b = _drawing == null ? Bounds2D.Empty : Placed()?.Bounds ?? Bounds2D.Empty;
                DetailStats.Text = b.IsEmpty ? "" : "X " + b.MinX.ToString("0.0", Inv) + " … " + b.MaxX.ToString("0.0", Inv)
                    + " · Y " + b.MinY.ToString("0.0", Inv) + " … " + b.MaxY.ToString("0.0", Inv) + " mm";
            }
            else
            {
                DetailSubtitle.Text = "Step " + item.Number + " · " + item.ToolText + " · " + FileName(item);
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
                        Content = "Edit …", ToolTip = tip, Style = (Style)FindResource("FlatButton"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(6, 0, 0, 0),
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
                    // The measured value ends up in this field, so the button sits next to it.
                    form.SetAction(nameof(SvgPlacementSettings.MaterialHeight), Photos.MeasureButton);
                    form.SetAction(nameof(SvgPlacementSettings.Material), EditButton("Edit materials", Materials_Click));
                    FormHost.Content = form;
                }
                else if (item.Tool == Tool.Laser) FormHost.Content = LaserForm(item);
                else
                {
                    var form = Form(item.Step.Sections[0]);
                    form.SetAction(nameof(ISvgMillSection.Preset), EditButton("Edit milling presets", Presets_Click));
                    FormHost.Content = form;
                }
                FormHost.Tag = item;
            }
            ShowPreview(item, keepView);
        }

        // ---------- Objects in the laser step ----------

        private ObjectList _objectList;
        private StepItem _objectItem;

        /// <summary>All objects with their processing, below them the values of the custom ones and, where needed, the shared ones.</summary>
        private FrameworkElement LaserForm(StepItem item)
        {
            var panel = new System.Windows.Controls.StackPanel();
            if (_drawing == null || _drawing.Paths.Count == 0)
            {
                panel.Children.Add(new System.Windows.Controls.TextBlock { Text = "The drawing is still empty.", Foreground = (System.Windows.Media.Brush)FindResource("MutedBrush") });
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
                if (MessageBox.Show(this, "Reset " + (count == 1 ? "1 object" : count + " objects") + "? Afterwards everywhere: engrave areas, cut lines.", "Reset to default",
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
            if (s == null) return "is left untouched";
            string how = s switch
            {
                { Work: SvgLaserWork.Cut } => "cut",
                SvgLaserFillSettings { HatchRest: false } f => f.ContourPasses + (f.ContourPasses == 1 ? " contour path" : " contour paths"),
                SvgLaserFillSettings or SvgLaserLineSettings { HatchRest: true } => "fill",
                _ => "trace",
            };
            return (s.FocusOffset == 0 ? "" : "Height " + s.FocusOffset.ToString("+0.##;-0.##", Inv) + " · ") + how + " · " + s.Feed + " mm/min · " + s.Power.ToString("0.#", Inv) + " %" + (s.Passes > 1 ? " · " + s.Passes + "×" : "");
        }

        /// <summary>Offer only what the machine can do and what has an effect with this material.</summary>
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

        /// <summary>The values of the marked custom objects. A change applies to all marked ones of the same kind.</summary>
        private FrameworkElement CustomForm(StepItem item, ObjectList list, Action changed)
        {
            var objects = Objects(item.Step);
            var selected = list.Selected.Where(i => objects[i].Work == SvgObjectWork.Custom && objects[i].Custom != null).ToList();
            var panel = new System.Windows.Controls.StackPanel();
            foreach (var kind in selected.GroupBy(i => objects[i].IsFill))
            {
                var indices = kind.ToList();
                // The form shows the values of the first one; when changing, all of them get only the changed field.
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
                string names = indices.Count == 1 ? "Object " + (indices[0] + 1) : indices.Count + (kind.Key ? " areas" : " lines");
                panel.Children.Add(Boxed("Custom: " + names, form));
            }
            return panel;
        }

        /// <summary>Without a material the values for "Engrave" and "Cut", otherwise at most the focus movement when cutting.</summary>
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
                // The fields for the shape belong to the objects; only the values count here.
                section.Work = laser;
                var form = new PropertyForm(section, null, null, name => name switch
                {
                    nameof(ISvgLaserSection.Feed) or nameof(ISvgLaserSection.Power) or nameof(ISvgLaserSection.Passes) => material,
                    nameof(ISvgLaserSection.Thickness) or nameof(ISvgLaserSection.FocusThrough) => !(passes && Count() > 1),
                    _ => true,
                });
                form.Changed += (s, e) => changed();
                host.Children.Add(Boxed("All set to " + ObjectRow.WorkNames[(int)work], form));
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

        /// <summary>Highlight the marked objects in the preview.</summary>
        private void UpdateObjectOverlay()
        {
            var placed = _objectList != null && ReferenceEquals(StepList.SelectedItem, _objectItem) ? Placed() : null;
            var lines = placed == null ? null : _objectList.Selected.Where(i => i < placed.Paths.Count).SelectMany(i => placed.Paths[i].Subpaths).ToList();
            if (lines == null || lines.Count == 0) Preview.SetOverlay(null, null, default);
            else Preview.SetOverlay(lines, null, Drawing.Color.FromArgb(90, 170, 255));
        }

        /// <summary>A click in the preview of a laser step marks the object in the list.</summary>
        private void OnPreviewClicked(GdiRender.GdiRenderControl.EditMouseEventArgs e)
        {
            if (_objectList == null || !(StepList.SelectedItem is StepItem item) || !ReferenceEquals(item, _objectItem) || !ReferenceEquals(FormHost.Tag, item)) return;
            if (Placed() is not { } placed) return;
            _objectList.Select(SvgEditing.HitTest(placed, e.Position, 6 * e.MillimetersPerPixel), (e.Modifiers & System.Windows.Forms.Keys.Control) != 0);
        }

        private string Stats(StepItem item)
        {
            if (item.HasError) return "Error: " + item.Error;
            if (_drawing == null) return "";
            if (item.IsBusy || item.Outputs == null) return "Calculating …";
            if (item.GCode == null) return item.Tool == Tool.Laser ? "Nothing to do: no object is lasered." : "Nothing to do: no matching areas or lines.";
            var s = item.GCode.Statistics;
            string text = item.GCode.Lines.Count.ToString("N0", Inv) + " lines · " + Duration(s.EstimatedSeconds) + "\n"
                + "X " + s.MinX.ToString("0.0", Inv) + " … " + s.MaxX.ToString("0.0", Inv)
                + " · Y " + s.MinY.ToString("0.0", Inv) + " … " + s.MaxY.ToString("0.0", Inv) + " mm";
            if (Profile.LaserFocusHeight == null && item.Outputs.Any(o => o.Settings is ISvgLaserSection { FocusOffset: not 0 }))
                text += "\nDifferent heights only take effect with “Start laser”, not when saving or sending.";
            const int max = 6;
            var groups = item.Outputs.Where(o => o.Settings is ISvgLaserSection).ToList();
            foreach (var group in groups.Take(groups.Count > max ? max - 1 : max))
            {
                var section = (ISvgLaserSection)group.Settings;
                int count = group.Objects.Count;
                text += "\n" + StepItem.NameOf(section) + " (" + count + (count == 1 ? " object): " : " objects): ") + section.Feed + " mm/min, " + section.Power.ToString("0.#", Inv) + " %"
                    + (section.Passes > 1 ? ", " + section.Passes + " passes" : "")
                    + (section.FocusOffset == 0 ? "" : ", height " + section.FocusOffset.ToString("+0.##;-0.##", Inv) + " mm");
                double depth = section.FocusThrough ? _settings.Placement.MaterialHeight : section.Thickness;
                if (section.Work != SvgLaserWork.Cut || section.Passes <= 1 || depth <= 0 || Profile.LaserFocusHeight == null) continue;
                text += "\nFocus per pass " + (depth / section.Passes).ToString("0.###", Inv) + " mm deeper, Z " + string.Join(" → ",
                        SvgPlanner.FocusPasses(Array.Empty<Polyline>(), section.Passes, depth, _settings.Placement.MaterialHeight)
                            .Select(p => (Profile.LaserFocusHeight.Value + p.MaterialHeight).ToString("0.##", Inv)));
            }
            if (groups.Count > max) text += "\n… and " + (groups.Count - max + 1) + " more sets of values";
            return text;
        }

        private void OnSettingsChanged(StepItem item)
        {
            SaveSettings();
            if (item.IsOverview)
            {
                // Position, size and material apply to all operations.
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
                // Every colour of the drawing in its own colour; very dark ones lightened so that they are visible on the dark background.
                // Fills filled as in the SVG, lines as lines.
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
                    string kind = fills.Count > 0 && strokes.Count > 0 ? "Areas and lines" : fills.Count > 0 ? "Areas" : "Lines";
                    Preview.AddLegend(color + " (" + kind + ")", visible);
                }
            }
            else
            {
                AddLines(SvgPlanner.Context(placed), muted, 0, "Artwork for orientation", movable: true);
                var named = new HashSet<string>();
                foreach (var (section, output, _) in item.Outputs ?? Array.Empty<SvgSectionOutput>())
                {
                    var color = ToDrawing(item.ColorOf(section));
                    bool milled = output.Tool == Tool.Spindle;
                    var c = milled ? Drawing.Color.FromArgb(150, color) : Drawing.Color.FromArgb(255, color);
                    string legend = milled ? "Milling paths (cutter width)" : "Laser: " + StepItem.NameOf((ISvgLaserSection)section);
                    AddLines(output.Paths, c, (float)output.LineWidth, named.Add(legend) ? legend : null, movable: true, toolpath: true);
                    if (output.Tabs.Count > 0)
                        AddLines(output.Tabs, Drawing.Color.FromArgb(245, 245, 245), (float)output.LineWidth, "Tabs", movable: true, toolpath: true);
                }
            }
            AddOrigin(placed.Bounds);
            // Moving and drawing only in "Artwork and placement"; the steps only show what is run.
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

        /// <summary>Origin of the machine as a small axis cross.</summary>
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
            Preview.AddLegend("Origin (X, Y)", color);
        }

        private static Drawing.Color Visible(string hex)
        {
            var c = Drawing.ColorTranslator.FromHtml(hex);
            // Black and almost black as light grey, other dark colours mixed half with white: the hue stays recognisable.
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

        // The laser job last started from the app, as long as it is running.
        private JobProgress _job;

        private bool FollowsJob => _job != null && ReferenceEquals(_playbackItem?.Moves, _job.Moves);

        /// <summary>Shows the running job in the preview: what has been lasered is strong, the rest faint.</summary>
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
            // Afterwards the last state stays and can be played back again.
            if (_job.Ended) _job = null;
            ShowPlaybackMode();
        }

        private void ShowPlaybackMode()
        {
            PlaybackSlider.IsEnabled = !FollowsJob;
            PlaybackLabel.Text = FollowsJob ? "Lasered" : "Playback";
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
                PlaybackText.Text = "Start · 0 / " + moves.Count.ToString("N0", Inv);
                return;
            }
            var m = moves[n - 1];
            string state = m.Rapid || !(m.LaserOn || m.SpindleOn) ? "Travel" : m.Tool == Tool.Laser ? "Laser on " : "Spindle  ";
            PlaybackText.Text = n.ToString("N0", Inv) + " / " + moves.Count.ToString("N0", Inv) + " · " + state
                + " · X " + m.To.X.ToString("0.00", Inv) + " Y " + m.To.Y.ToString("0.00", Inv)
                + (m.Tool == Tool.Spindle ? " Z " + m.Z.ToString("0.00", Inv) : "")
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

        /// <summary>The artwork was moved in the preview.</summary>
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

        // ---------- Saving ----------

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
                Title = "Save G-code",
                FileName = FileName(item),
                Filter = "G-code (*" + item.GCode.Extension + ")|*" + item.GCode.Extension + "|All files|*.*",
                InitialDirectory = Directory.Exists(folder) ? folder : null,
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                item.GCode.SaveTo(dialog.FileName);
                RememberSaveFolder(Path.GetDirectoryName(dialog.FileName));
                OpenFolderButton.Visibility = Visibility.Visible;
                item.IsSaved = true;
                SetStatus("Saved: " + dialog.FileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ShowError("G-code could not be saved", ex);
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

        /// <summary>Send the selected step to the machine or to OctoPrint.</summary>
        private async void SendToOctoPrint_Click(object sender, RoutedEventArgs e)
        {
            if (!(StepList.SelectedItem is StepItem item) || !Ready(item)) return;
            var gcode = item.GCode;
            var program = new OctoPrintProgram(FileName(item), item.Tool, () => gcode);
            string result = await OctoPrintSender.SendAsync(this, Profile, new[] { program }, SetStatus, SetBusy, Connection.Connection);
            if (result != null) SetStatus(result);
        }

        /// <summary>While aiming for a photo or measurement the drawing tools rest.</summary>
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

        // Stays until the recalculation with the measured thickness is done.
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

        /// <summary>Start the selected step directly, with laser or spindle.</summary>
        private async void StartLaser_Click(object sender, RoutedEventArgs e)
        {
            // A setting changed just now is still being calculated: do not start with the old paths.
            if (Photos.IsBusy || !(StepList.SelectedItem is StepItem item) || !Ready(item)) return;
            var outputs = item.Outputs.Select(o => o.Output).ToList();
            if (item.Tool == Tool.Spindle)
            {
                string bit = "Cutter " + outputs[0].LineWidth.ToString("0.0#", Inv) + " mm (" + item.Title + ")";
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

        // ---------- Drawing ----------

        /// <summary>A colour in the selection of the toolbar.</summary>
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
            ("#000000", "Black"), ("#FF0000", "Red"), ("#0000FF", "Blue"), ("#00A000", "Green"), ("#FF8000", "Orange"), ("#808080", "Grey"),
        };

        private readonly Stack<(VectorDrawing Drawing, double OffsetX, double OffsetY, int State)> _undo = new Stack<(VectorDrawing, double, double, int)>();
        // Every version of the drawing has a number; it is unsaved if it is not the one last loaded or saved.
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
            // Keys in the preview (WinForms) and in the rest of the window.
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

        /// <summary>Basic colours and all colours of the drawing; the selected one stays selected.</summary>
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
            // Drawing takes place in the overview, where the whole artwork is visible.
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
                Commit(SvgEditing.Add(_drawing, shape), "Shape drawn: " + EnumText(kind));
                _selected = _drawing.Paths.Count - 1;
                UpdateSelectionOverlay(default);
            }
            else if (_selected >= 0 && _dragMoved)
            {
                var delta = Snap(new Point2D(e.Position.X - _dragStart.X, e.Position.Y - _dragStart.Y));
                double f = placement.Scale / 100.0;
                var moved = SvgEditing.Translate(_drawing.Paths[_selected], new Point2D(delta.X / f, delta.Y / f));
                int index = _selected;
                Commit(SvgEditing.Replace(_drawing, index, moved), "Shape moved");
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

        /// <summary>Highlight the selected shape with a dashed line, at the new place while dragging.</summary>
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
                if (FillCheck.IsChecked == true) SetStatus("Open lines cannot be filled.");
                FillCheck.IsChecked = path.IsFill;
                return;
            }
            int index = _selected;
            Commit(SvgEditing.Replace(_drawing, index, changed), changed.IsFill ? "Shape filled" : "Fill removed");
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
            Commit(SvgEditing.Replace(_drawing, index, path with { Color = color }), "Colour changed");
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
            Commit(SvgEditing.Replace(_drawing, index, null), "Shape deleted");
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
            ApplyDrawing(drawing, "Undone");
        }

        /// <summary>Apply a new version of the drawing: can be undone, position stays, draft saved, everything recalculated.</summary>
        private void Commit(VectorDrawing changed, string status)
        {
            // An object that was moved or recoloured keeps its processing.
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
            SetStatus(status + (_dirty ? " – not saved as SVG yet." : "."));
        }

        // ---------- New, save SVG, draft ----------

        private void New_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmDiscard()) return;
            StartNewDrawing();
            // Do not open the old file again at the next start.
            _ui.LastBoard = null;
            _ui.TrySave(UiStatePath);
            if (MoveTool.IsChecked == true) RectTool.IsChecked = true;
        }

        private void StartNewDrawing()
        {
            _loadVersion++;
            _drawing = new VectorDrawing("New", new List<DrawingPath>());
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
            BoardName.Text = "New drawing";
            UpdateColorChoices(CurrentColor);
            UpdateDrawingInfo();
            UpdateMachineText();
            RecomputeAll();
            StepList.SelectedIndex = 0;
            ShowDetail(_items[0]);
            Preview.SetOverlay(null, null, default);
            SetStatus("New drawing: choose a shape and draw it in the preview. The position counts from the origin.");
        }

        private void SaveSvg_Click(object sender, RoutedEventArgs e) => SaveSvg();

        /// <summary>Saves the drawing as SVG. Curves become fine polylines.</summary>
        private bool SaveSvg()
        {
            if (_drawing == null) return false;
            var dialog = new SaveFileDialog
            {
                Title = "Save drawing as SVG",
                FileName = _drawingPath == null ? "Drawing.svg" : Path.GetFileNameWithoutExtension(_drawingPath) + (_dirty ? "_edited" : "") + ".svg",
                Filter = "SVG drawing (*.svg)|*.svg",
                InitialDirectory = _drawingPath != null ? Path.GetDirectoryName(_drawingPath) : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            };
            if (dialog.ShowDialog(this) != true) return false;
            try
            {
                SvgExporter.Save(_drawing, dialog.FileName);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ShowError("The SVG file could not be saved", ex);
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
            SetStatus("SVG saved: " + dialog.FileName);
            return true;
        }

        /// <summary>Ask before discarding unsaved changes to the drawing. False: cancel.</summary>
        private bool ConfirmDiscard()
        {
            if (!_dirty) return true;
            var answer = MessageBox.Show(this, "The drawing has changes that have not been saved as SVG yet. Save now?\n\n“No” also discards what has been chosen for the objects in the laser step since then.",
                "Drawing changed", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return false;
            if (answer == MessageBoxResult.Yes) return SaveSvg();
            DiscardDraft();
            _dirty = false;
            return true;
        }

        /// <summary>Every change goes into the draft immediately; so nothing is lost when closing or crashing.</summary>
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
                SetStatus("Draft could not be saved: " + ex.Message);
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

        /// <summary>Reopen the unsaved drawing from last time. False: there is none.</summary>
        private bool RestoreDraft()
        {
            if (!File.Exists(DraftPath)) return false;
            VectorDrawing draft;
            SvgObjectFile objectFile;
            string source = null, name = "New";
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
            SetStatus("Unsaved drawing from last time restored. Save it with “Save SVG …”.");
            return true;
        }

        // ---------- General ----------

        private void SetStatus(string text) => StatusText.Text = text;

        private void SetBusy(bool busy) => BusyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;

        private void ShowError(string message, Exception ex)
        {
            MessageBox.Show(this, message + ":\n" + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
