using Microsoft.Win32;
using PCBMiniFactory.Core;
using PCBMiniFactory.Import;
using PCBMiniFactory.Machine;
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
using System.Windows.Media;
using Drawing = System.Drawing;

namespace PCBMiniFactoryGUI
{
    /// <summary>
    /// Main window: load Gerber, steps on the left, preview in the middle, settings of the selected step on the right.
    /// </summary>
    public partial class MainWindow : Window
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly string ProcessSettingsPath = Path.Combine(MachineLibrary.DefaultRoot, "process.json");
        private static readonly string RecentPath = Path.Combine(MachineLibrary.DefaultRoot, "recent.txt");
        private static readonly string UiStatePath = Path.Combine(MachineLibrary.DefaultRoot, "ui.json");
        private readonly UiState _ui = UiState.Load(UiStatePath, RecentPath);

        private readonly ObservableCollection<StepItem> _items = new ObservableCollection<StepItem>();
        private readonly ProcessSettings _settings = ProcessSettings.LoadOrDefault(ProcessSettingsPath);
        private MachineLibrary _machines;
        private PinLayout _pins;
        private readonly Stopwatch _computeTime = new Stopwatch();
        private BoardData _board;
        private string _boardPath;
        private ProcessPlan _plan;
        private string _lastSaveFolder;
        private int _loadVersion;
        private readonly Dictionary<StepItem, int> _computeVersion = new Dictionary<StepItem, int>();

        public MainWindow()
        {
            InitializeComponent();
            ((System.Windows.Data.CollectionViewSource)Resources["GroupedSteps"]).Source = _items;
            Preview.EmptyText = "Drag a Gerber ZIP or Gerber folder here\nor choose “Open Gerber …” at the top";
            Photos.Attach(this, Preview, Connection, () => Profile, () => _settings.Job.MaterialHeight);
            Photos.StatusChanged += SetStatus;
            Photos.BusyChanged += SetBusy;
            Photos.PickChanged += () => Preview.EditMode = Photos.PicksPoint;
            Photos.ThicknessMeasured += OnThicknessMeasured;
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
            UpdatePins();
            ShowDetail(null);
            SetStatus("Ready.");

            DragOver += (s, e) =>
            {
                e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            Drop += async (s, e) =>
            {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
                    await LoadBoard(paths[0]);
            };
            // The preview is a WinForms control and does not receive the WPF events; dropping works on it directly.
            Preview.BoardMoved += (s, delta) => OnBoardMoved(delta);
            Preview.AllowDrop = true;
            Preview.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(System.Windows.Forms.DataFormats.FileDrop) ? System.Windows.Forms.DragDropEffects.Copy : System.Windows.Forms.DragDropEffects.None;
            Preview.DragDrop += async (s, e) =>
            {
                if (e.Data.GetData(System.Windows.Forms.DataFormats.FileDrop) is string[] paths && paths.Length > 0)
                    await LoadBoard(paths[0]);
            };

            Loaded += async (s, e) => await Update.RefreshAsync();
            Loaded += async (s, e) =>
            {
                string start = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault() ?? _ui.LastBoard;
                if (!string.IsNullOrEmpty(start) && (File.Exists(start) || Directory.Exists(start)))
                    await LoadBoard(start);
            };
        }

        private MachineProfile Profile => _machines.Selected ?? MachineProfile.Default;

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

        private void MaterialTest_Click(object sender, RoutedEventArgs e) =>
            new MaterialTestWindow(Profile, Connection) { Owner = this }.ShowDialog();

        private void UpdateMachineText()
        {
            if (OctoPrintButton != null)
            {
                OctoPrintButton.Visibility = MachineConnections.IsConfigured(Profile) ? Visibility.Visible : Visibility.Collapsed;
                SendText.Text = OctoPrintSender.Caption(Profile) + " …";
                StartLaserButton.Visibility = MachineConnections.IsDirect(Profile) ? Visibility.Visible : Visibility.Collapsed;
                if (!MachineConnections.IsDirect(Profile)) Photos.Clear();
                Connection.SetProfile(Profile);
            }
            Title = (_board != null && _board.Name.Length > 0 ? _board.Name + " – " : "") + AppVersion.Title("PCBMiniFactory");
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            string before = MachineProfileStore.ToJson(Profile);
            var dialog = new SettingsWindow(_machines) { Owner = this };
            if (dialog.ShowDialog() == true) _ = Update.RefreshAsync();
            UpdateMachineText();
            if (MachineProfileStore.ToJson(Profile) == before) return;
            UpdatePins();
            if (_plan == null) return;
            // If the selected blank is no longer in the profile, choose again.
            if (_pins.Find(_settings.Job.Blank) == null) ProcessPlan.ChooseBlank(_board, _settings, _pins);
            SaveSettings();
            _plan = ProcessPlan.Create(_board, _settings, _pins);
            UpdateBoardInfo();
            RecomputeAll();
            ShowDetail(StepList.SelectedItem as StepItem);
        }

        /// <summary>Reads pins and blanks from the profile. The defaults apply if the input is invalid.</summary>
        private void UpdatePins()
        {
            try
            {
                _pins = PinLayout.From(Profile);
            }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException)
            {
                _pins = PinLayout.From(MachineProfile.Default with { PinCenter = Profile.PinCenter });
                MessageBox.Show(this, "Alignment pins in the machine profile: " + ex.Message + "\nThe defaults apply.", "Machine", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void UpdateBoardInfo()
        {
            if (_board == null) return;
            var b = _board.Bounds;
            var placement = ProcessPlan.For(_board, _settings, _pins);
            BoardInfo.Text = b.Width.ToString("0.0", Inv) + " × " + b.Height.ToString("0.0", Inv) + " mm · "
                + (_board.IsDoubleSided ? "double-sided" : "single-sided") + " · "
                + _board.Drills.Count + " holes" + (_board.HasOutline ? "" : " · no outline, rectangle assumed")
                + " · blank " + (placement.Blank?.ToString() ?? "–") + (_settings.Job.Rotate ? ", rotated" : "");
            BoardWarning.Text = placement.FitProblem ?? "";
            BoardWarning.Visibility = placement.FitProblem == null ? Visibility.Collapsed : Visibility.Visible;
        }

        // ---------- Loading ----------

        private async void Open_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Open Gerber data",
                Filter = "Gerber data (ZIP or a file of the folder)|*.zip;*.gtl;*.gbl;*.gto;*.gbo;*.gts;*.gbs;*.gko;*.gm1;*.gbr;*.ger;*.drl;*.xln;*.txt|All files|*.*",
            };
            if (_boardPath != null)
                dialog.InitialDirectory = File.Exists(_boardPath) ? Path.GetDirectoryName(_boardPath) : _boardPath;
            if (dialog.ShowDialog(this) != true) return;
            string path = dialog.FileName;
            // A single Gerber file stands for the whole folder.
            if (!string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
                path = Path.GetDirectoryName(path);
            await LoadBoard(path);
        }

        private async Task LoadBoard(string path)
        {
            int version = ++_loadVersion;
            SetBusy(true);
            SetStatus("Loading " + Path.GetFileName(path.TrimEnd('\\', '/')) + " …");
            BoardData board;
            try
            {
                board = await Task.Run(() => GerberBoard.LoadBoardData(path));
            }
            catch (Exception ex)
            {
                SetBusy(false);
                SetStatus("Loading failed.");
                MessageBox.Show(this, "The Gerber data could not be loaded:\n" + ex.Message, "Open Gerber", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (version != _loadVersion) return;
            SetBusy(false);

            if (!board.HasLayer(LayerKind.Copper, BoardSide.Top) && !board.HasLayer(LayerKind.Copper, BoardSide.Bottom))
            {
                SetStatus("No copper layer found.");
                MessageBox.Show(this, "No copper layer was found in \"" + path + "\".", "Open Gerber", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _board = board;
            _boardPath = path;
            bool reopened = string.Equals(path, _ui.LastBoard, StringComparison.OrdinalIgnoreCase);
            _ui.LastBoard = path;
            _ui.TrySave(UiStatePath);
            // Keep the selected blank as long as the board fits on it. For the same board as last time, a position
            // beside the blank also stays as the user left it; "Board and placement" then only warns.
            if (!(reopened && _pins.Find(_settings.Job.Blank) != null)
                && !ProcessPlan.KeepOrChooseBlank(board, _settings, _pins) && _pins.Find(_settings.Job.Blank) == null && _pins.Blanks.Count > 0)
                _settings.Job.Blank = _pins.Blanks.OrderByDescending(x => x.Width * x.Length).First().Name;
            SaveSettings();
            _plan = ProcessPlan.Create(board, _settings, _pins);
            _lastSaveFolder = _ui.SaveFolders.TryGetValue(path, out var folder) && Directory.Exists(folder) ? folder : null;
            OpenFolderButton.Visibility = Visibility.Collapsed;

            _items.Clear();
            _computeVersion.Clear();
            _items.Add(StepItem.Overview());
            foreach (var step in _plan.Steps) _items.Add(StepItem.For(step));

            BoardName.Text = board.Name;
            UpdateBoardInfo();
            UpdateMachineText();
            SaveAllButton.IsEnabled = true;
            StepList.SelectedIndex = 0;
            SetStatus("Loaded: " + path);
            RecomputeAll();
        }

        private void SaveSettings()
        {
            try
            {
                _settings.Save(ProcessSettingsPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                SetStatus("Settings could not be saved: " + ex.Message);
            }
        }

        private void RememberSaveFolder(string folder)
        {
            _lastSaveFolder = folder;
            if (_boardPath != null) _ui.SaveFolders[_boardPath] = folder;
            _ui.TrySave(UiStatePath);
        }

        private void RestoreWindow()
        {
            if (_ui.Width is double w && _ui.Height is double h && _ui.Left is double l && _ui.Top is double t)
            {
                // Only apply if the window still lies on a visible part of the screen.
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
            if (_board == null) return;
            // Calculations use a copy of the settings so that editing can continue meanwhile.
            var plan = ProcessPlan.Create(_board, _settings.Clone(), _pins);
            var profile = Profile;
            foreach (var item in items.ToList())
            {
                if (item.Step.IsPreparation && !ReferenceEquals(StepList.SelectedItem, item))
                {
                    // The preparation is rarely needed, so calculate it only when clicked.
                    _computeVersion[item] = (_computeVersion.TryGetValue(item, out int v) ? v : 0) + 1;
                    item.Output = null;
                    item.GCode = null;
                    item.Error = null;
                    item.IsBusy = false;
                    item.Summary = "calculated when clicked";
                    continue;
                }
                var step = plan.Steps.Single(s => s.Key == item.Step.Key);
                _ = ComputeAsync(item, plan, step, profile);
            }
            UpdateBusy();
            UpdateTotals();
        }

        private async Task ComputeAsync(StepItem item, ProcessPlan plan, ProcessStep step, MachineProfile profile)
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
                // Progress as an estimate by processed area; Progress<T> reports on the UI thread. At most 99 %
                // while G-code and simulation are still running; whole percentages so that the list is not redrawn constantly.
                int lastPercent = -1;
                var progress = new Progress<double>(f =>
                {
                    int percent = Math.Min(99, (int)(f * 100));
                    if (percent == lastPercent || _computeVersion[item] != version || !item.IsBusy) return;
                    lastPercent = percent;
                    item.Summary = $"calculating … {percent} %";
                });
                var (output, gcode, moves) = await Task.Run(() =>
                {
                    var o = StepPlanner.Plan(plan, step, profile, progress);
                    return (o, o.IsEmpty ? null : o.BuildGCode(profile), o.IsEmpty ? null : o.Simulate(profile));
                });
                if (_computeVersion[item] != version) return;
                item.Output = output;
                item.GCode = gcode;
                item.Moves = moves;
                item.MoveTimes = moves == null ? null : CumulativeTimes(moves);
                item.Summary = item.ToolText(plan.Settings) + (gcode != null ? " · " + Duration(gcode.Statistics.EstimatedSeconds) : "") + " · " + output.Summary;
            }
            catch (Exception ex)
            {
                if (_computeVersion[item] != version) return;
                item.Output = null;
                item.GCode = null;
                item.Summary = "";
                item.Error = ex.Message;
            }
            item.IsBusy = false;
            UpdateBusy();
            UpdateTotals();
            if (ReferenceEquals(StepList.SelectedItem, item))
                ShowDetail(item, keepView: true);
        }

        // Stays until the recalculation with the measured thickness is done.
        private string _measureResult;

        private void OnThicknessMeasured(double thickness, string result)
        {
            _settings.Job.MaterialHeight = thickness;
            if (_board != null) _measureResult = result;
            SaveSettings();
            RecomputeAll();
            UpdateBoardInfo();
            if (StepList.SelectedItem is StepItem item)
            {
                if (item.IsOverview) FormHost.Tag = null;
                ShowDetail(item, keepView: true);
            }
        }

        private void UpdateBusy()
        {
            bool busy = _items.Any(i => i.IsBusy);
            SetBusy(busy);
            if (!busy && _board != null)
            {
                SetStatus(_measureResult ?? (_lastSaveFolder != null ? StatusText.Text : "Calculated in " + _computeTime.Elapsed.TotalSeconds.ToString("0.0", Inv) + " s."));
                _measureResult = null;
            }
            else if (busy) SetStatus("Calculating toolpaths …");
        }

        private void UpdateTotals()
        {
            bool Ready(StepItem i) => i?.IsOverview == false && i.GCode != null && !i.IsBusy && !i.HasError;
            var item = StepList.SelectedItem as StepItem;
            SaveStepButton.IsEnabled = Ready(item);
            StartLaserButton.IsEnabled = Ready(item);
            StartText.Text = Ready(item) && item.Output.Tool == Tool.Spindle ? "Start CNC …" : "Start laser …";
            System.Windows.Automation.AutomationProperties.SetName(StartLaserButton, StartText.Text);
            if (item?.IsOverview == false)
            {
                TotalText.Text = "Selected: " + item.Title + (Ready(item) ? " · " + Duration(item.GCode.Statistics.EstimatedSeconds) : "");
                return;
            }
            var steps = BoardSteps();
            double seconds = steps.Where(i => i.GCode != null).Sum(i => i.GCode.Statistics.EstimatedSeconds);
            TotalText.Text = steps.Count + " steps" + (seconds > 0 ? " · total " + Duration(seconds) : "") + "\nSelect a step to save or start.";
        }

        /// <summary>The numbered steps of the board, without the preparation.</summary>
        private List<StepItem> BoardSteps() => _items.Where(i => !i.IsOverview && !i.Step.IsPreparation).ToList();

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
            Photos.CancelPick();
            if (item != null && !item.IsOverview && item.Output == null && !item.IsBusy && !item.HasError)
                Recompute(new[] { item });
            UpdateTotals();
            ShowDetail(item);
        }

        private void ShowDetail(StepItem item, bool keepView = false)
        {
            if (item == null)
            {
                DetailTitle.Text = _board == null ? "Welcome" : "";
                DetailSubtitle.Text = _board == null ? "Open a board to start." : "";
                DetailIcon.Source = Icons.Board;
                InstructionText.Text = "Open Gerber data: as a ZIP, as a folder or by drag and drop onto the window. "
                    + "The steps are created from the available layers; double-sided boards also get alignment holes for flipping.";
                FormHost.Content = null;
                SharedHint.Visibility = Visibility.Collapsed;
                DetailStats.Text = "";
                if (!keepView) { Preview.ClearLayers(); Preview.ZoomToFit(Bounds2D.Empty); }
                return;
            }

            DetailTitle.Text = item.Title;
            DetailIcon.Source = item.Icon;
            InstructionText.Text = item.Instructions(_settings);

            if (item.IsOverview)
            {
                DetailSubtitle.Text = "Blank and position on the alignment pins";
                SharedHint.Visibility = Visibility.Collapsed;
                var placement = ProcessPlan.For(_board, _settings, _pins);
                if (placement.FitProblem != null)
                    DetailStats.Text = "⚠ " + placement.FitProblem;
                else
                {
                    var (w, l) = _pins.UsableSize(placement.Blank);
                    DetailStats.Text = "Fits. Usable on " + placement.Blank + ": " + w.ToString("0.0", Inv) + " × " + l.ToString("0.0", Inv) + " mm";
                }
            }
            else
            {
                var step = item.Step;
                string file = step.FileStem + (item.GCode?.Extension ?? Profile.FileExtensionFor(step.ToolFor(_settings)));
                DetailSubtitle.Text = item.ToolText(_settings) + " · " + file;
                bool shared = _plan.Steps.Count(s => s.Kind == step.Kind) > 1;
                SharedHint.Text = step.Kind == StepKind.Drill ? "These settings apply to all drill bits." : "These settings apply to top and bottom side.";
                SharedHint.Visibility = shared ? Visibility.Visible : Visibility.Collapsed;
                DetailStats.Text = Stats(item);
            }

            if (!keepView || FormHost.Tag != (object)item)
            {
                object target = item.IsOverview ? _settings.Job : _settings.For(item.Step.Kind);
                var choices = new Dictionary<string, IReadOnlyList<string>> { [nameof(JobSettings.Blank)] = _pins.Blanks.Select(x => x.Name).ToList() };
                var form = new PropertyForm(target, choices);
                form.Changed += (s, e) => OnSettingsChanged(item);
                // The measured value ends up in this field, so the button sits next to it.
                if (item.IsOverview) form.SetAction(nameof(JobSettings.MaterialHeight), Photos.MeasureButton);
                FormHost.Content = form;
                FormHost.Tag = item;
            }
            ShowPreview(item, keepView);
        }

        private string Stats(StepItem item)
        {
            if (item.HasError) return "Error: " + item.Error;
            if (item.IsBusy || item.Output == null) return "Calculating …";
            if (item.GCode == null) return "There is nothing to do for this step.";
            var s = item.GCode.Statistics;
            return item.GCode.Lines.Count.ToString("N0", Inv) + " lines · " + Duration(s.EstimatedSeconds) + "\n"
                + "X " + s.MinX.ToString("0.0", Inv) + " … " + s.MaxX.ToString("0.0", Inv)
                + " · Y " + s.MinY.ToString("0.0", Inv) + " … " + s.MaxY.ToString("0.0", Inv) + " mm";
        }

        private void OnSettingsChanged(StepItem item)
        {
            try
            {
                _settings.Save(ProcessSettingsPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                SetStatus("Settings could not be saved: " + ex.Message);
            }
            if (item.IsOverview || item.Step.Kind == StepKind.Outline)
            {
                // Blank, rotation and cutter radius determine position and fit and thereby all steps.
                RecomputeAll();
                UpdateBoardInfo();
                ShowDetail(item, keepView: !item.IsOverview);
                if (item.IsOverview) ShowPreview(item, keepView: false);
            }
            else
            {
                Recompute(_items.Where(i => !i.IsOverview && i.Step.Kind == item.Step.Kind));
                ShowDetail(item, keepView: true);
            }
        }

        private void ShowPreview(StepItem item, bool keepView)
        {
            if (_board == null) return;
            var placement = ProcessPlan.For(_board, _settings, _pins);
            Preview.ClearLayers();
            var muted = Drawing.Color.FromArgb(90, 96, 106);

            if (item.IsOverview)
            {
                var outline = placement.Map(Outlines(_board.HasOutline ? _board.Outline : new[] { Rectangle(_board.Bounds) }), BoardSide.Top);
                AddLines(outline, Drawing.Color.FromArgb(200, 205, 212), 0, "Outline", movable: true);
                // Layers filled as on the finished board, with an edge; the bottom side faintly below.
                AddLayer(LayerKind.Copper, BoardSide.Bottom, Drawing.Color.FromArgb(58, 155, 240), 55, 110, "Copper bottom (showing through)", placement);
                AddLayer(LayerKind.Copper, BoardSide.Top, ToDrawing(StepItem.ColorOf(StepKind.Copper)), 140, 255, "Copper top", placement);
                AddLayer(LayerKind.Silk, BoardSide.Top, ToDrawing(StepItem.ColorOf(StepKind.Silk)), 200, 255, "Silkscreen top", placement);
                if (_board.Drills.Count > 0)
                {
                    Preview.AddHoles(_board.Drills.Select(d => d with { Center = placement.Map(d.Center, BoardSide.Top) }).ToList(), ToDrawing(StepItem.ColorOf(StepKind.Drill)), movable: true);
                    Preview.AddLegend("Holes", ToDrawing(StepItem.ColorOf(StepKind.Drill)));
                }
                AddBlank(placement, muted);
                AddPinsAndAxis(placement);
                Preview.MovableBounds = BoardViewBounds(placement, BoardSide.Top);
            }
            else
            {
                var output = item.Output;
                bool movable = !item.Step.IsPreparation;
                if (movable) AddBlank(placement, muted);
                if (output != null)
                {
                    AddLines(output.Context, muted, 0, item.Step.IsPreparation ? "Blank" : "Copper and outline for orientation", movable);
                    var color = ToDrawing(item.Color);
                    if (output.Paths.Count > 0)
                    {
                        // Laser paths at real line width: this shows what is exposed.
                        bool milled = output.Tool == Tool.Spindle;
                        // Opaque: overlapping paths should not look brighter, the preview shows the exposed area.
                        var c = milled ? Drawing.Color.FromArgb(150, color) : Drawing.Color.FromArgb(255, color);
                        AddLines(output.Paths, c, (float)output.LineWidth, milled ? "Milling paths (cutter width)" : "Laser paths (line width)", movable, toolpath: true);
                    }
                    if (output.Tabs.Count > 0)
                        AddLines(output.Tabs, Drawing.Color.FromArgb(245, 245, 245), (float)output.LineWidth, "Tabs (break-off points)", movable, toolpath: true);
                    if (output.Holes.Count > 0)
                    {
                        Preview.AddHoles(output.Holes, color, movable, toolpath: true);
                        Preview.AddLegend(item.Step.IsPreparation ? "Holes for the alignment pins" : "Holes", color);
                    }
                }
                if (item.Step.Kind != StepKind.TableHoles)
                    AddPinsAndAxis(placement);
                if (movable)
                    Preview.MovableBounds = BoardViewBounds(placement, item.Step.Side == BoardSide.Bottom ? BoardSide.Bottom : BoardSide.Top);
            }
            UpdatePlayback(item, keepView);

            if (!keepView)
            {
                var fit = placement.ViewBounds;
                if (item.Output != null)
                {
                    fit = fit.Include(Bounds2D.Of(item.Output.Context.Concat(item.Output.Paths).SelectMany(l => l.Points)))
                             .Include(Bounds2D.Of(item.Output.Holes.Select(h => h.Center)));
                }
                Preview.ZoomToFit(fit.Inflate(5));
            }
        }

        private StepItem _playbackItem;

        /// <summary>Set up the playback bar for the step shown; the position stays if the step is unchanged.</summary>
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

        private void AddBlank(Placement placement, Drawing.Color color)
        {
            if (!placement.BlankBounds.IsEmpty)
                AddLines(Outlines(new[] { Rectangle(placement.BlankBounds) }), color, 0, "Blank " + placement.Blank);
        }

        /// <summary>The board as it lies in the preview: this is where it is grabbed for moving.</summary>
        private static Bounds2D BoardViewBounds(Placement placement, BoardSide side)
        {
            var b = placement.Board.Bounds;
            if (b.IsEmpty) return Bounds2D.Empty;
            return Bounds2D.Of(new[]
            {
                placement.Map(new Point2D(b.MinX, b.MinY), side),
                placement.Map(new Point2D(b.MaxX, b.MaxY), side),
                placement.Map(new Point2D(b.MinX, b.MaxY), side),
                placement.Map(new Point2D(b.MaxX, b.MinY), side),
            });
        }

        /// <summary>
        /// The board was moved in the preview. On the bottom side the view is mirrored,
        /// so a movement to the right counts as an offset to the left there.
        /// </summary>
        private void OnBoardMoved(Point2D delta)
        {
            if (_board == null || !(StepList.SelectedItem is StepItem item)) return;
            bool bottom = !item.IsOverview && item.Step.Side == BoardSide.Bottom;
            _settings.Job.OffsetX = Math.Round(_settings.Job.OffsetX + (bottom ? -delta.X : delta.X), 1);
            _settings.Job.OffsetY = Math.Round(_settings.Job.OffsetY + delta.Y, 1);
            SaveSettings();
            UpdateBoardInfo();
            RecomputeAll();
            if (item.IsOverview)
            {
                FormHost.Tag = null;
                ShowDetail(item, keepView: true);
            }
        }
        /// <summary>The fixed pins and the mirror axis through them.</summary>
        private void AddPinsAndAxis(Placement placement)
        {
            var pins = placement.Pins.Pins;
            if (pins.Count == 0) return;
            var pinColor = ToDrawing(StepItem.ColorOf(StepKind.TableHoles));
            var view = placement.ViewBounds;
            var axis = new Polyline(new[] { new Point2D(placement.MirrorAxisX, view.MinY - 8), new Point2D(placement.MirrorAxisX, view.MaxY + 8) });
            Preview.AddPolylines(new[] { axis }, Drawing.Color.FromArgb(110, pinColor));
            Preview.AddHoles(pins.Select(p => new Drill(p, placement.Pins.Diameter)).ToList(), pinColor);
            Preview.AddLegend("Alignment pins and mirror axis", pinColor);
        }
        /// <summary>A layer of the board as a filled area with an edge, as it lies on the top side.</summary>
        private void AddLayer(LayerKind kind, BoardSide side, Drawing.Color color, int fillAlpha, int edgeAlpha, string legend, Placement placement)
        {
            if (!_board.HasLayer(kind, side)) return;
            var polygons = _board.Layer(kind, side)
                .Select(p => new Polygon(p.Points.Select(v => placement.Map(v, BoardSide.Top)).ToList()))
                .ToList();
            Preview.AddAreas(polygons, Drawing.Color.FromArgb(fillAlpha, color), movable: true);
            Preview.AddPolylines(Outlines(polygons), Drawing.Color.FromArgb(edgeAlpha, color), 0, movable: true);
            Preview.AddLegend(legend, Drawing.Color.FromArgb(255, color));
        }

        private void AddLines(IReadOnlyList<Polyline> lines, Drawing.Color color, float width, string legend, bool movable = false, bool toolpath = false)
        {
            if (lines.Count == 0) return;
            Preview.AddPolylines(lines, color, width, movable, toolpath);
            Preview.AddLegend(legend, Drawing.Color.FromArgb(255, color));
        }

        private static IReadOnlyList<Polyline> Outlines(IEnumerable<Polygon> polygons) =>
            PCBMiniFactory.Toolpath.PolygonOperations.ToClosedPolylines(polygons);

        private static Polygon Rectangle(Bounds2D b) => PCBMiniFactory.Toolpath.PolygonOperations.Rectangle(b);

        private static Drawing.Color ToDrawing(Color c) => Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);

        // ---------- Saving ----------

        private string DefaultOutputFolder()
        {
            if (_boardPath == null) return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string parent = File.Exists(_boardPath) ? Path.GetDirectoryName(_boardPath) : Path.GetDirectoryName(_boardPath.TrimEnd('\\', '/'));
            return Path.Combine(parent ?? "", _board.Name + "_GCode");
        }

        private void SaveStep_Click(object sender, RoutedEventArgs e)
        {
            if (!(StepList.SelectedItem is StepItem item) || item.GCode == null) return;
            string folder = _lastSaveFolder ?? DefaultOutputFolder();
            var dialog = new SaveFileDialog
            {
                Title = "Save G-code",
                FileName = item.Step.FileStem + item.GCode.Extension,
                Filter = "G-code (*" + item.GCode.Extension + ")|*" + item.GCode.Extension + "|All files|*.*",
                InitialDirectory = Directory.Exists(folder) ? folder : Path.GetDirectoryName(folder),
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

        /// <summary>One file per step of the board. Steps with errors are left out and named.</summary>
        private void SaveAll_Click(object sender, RoutedEventArgs e)
        {
            if (_items.Any(i => i.IsBusy))
            {
                MessageBox.Show(this, "The toolpaths are still being calculated. Please wait a moment.", "Save", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var steps = BoardSteps();
            var failed = steps.Where(i => i.HasError).ToList();
            if (failed.Count > 0 && MessageBox.Show(this, "These steps have errors and will not be saved:\n" + string.Join("\n", failed.Select(i => i.Step + ": " + i.Error))
                + "\n\nSave the others anyway?", "Save", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
            var dialog = new OpenFolderDialog { Title = "Choose a folder for the G-code" };
            string folder = _lastSaveFolder ?? DefaultOutputFolder();
            try { Directory.CreateDirectory(folder); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
            if (dialog.ShowDialog(this) != true) return;

            var written = new List<string>();
            try
            {
                foreach (var item in steps.Where(i => i.GCode != null && !i.HasError))
                {
                    string path = Path.Combine(dialog.FolderName, item.Step.FileStem + item.GCode.Extension);
                    item.GCode.SaveTo(path);
                    written.Add(Path.GetFileName(path));
                    item.IsSaved = true;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ShowError("G-code could not be saved", ex);
            }
            // An empty folder that we created and nothing was written to is not left behind.
            TryRemoveEmpty(folder, dialog.FolderName);
            RememberSaveFolder(dialog.FolderName);
            OpenFolderButton.Visibility = Visibility.Visible;
            SetStatus(written.Count + " files saved in " + dialog.FolderName + ": " + string.Join(", ", written));
        }

        /// <summary>Upload the selected step. The others follow once the board has been moved or etched or the tool changed.</summary>
        private async void SendToOctoPrint_Click(object sender, RoutedEventArgs e)
        {
            if (!(StepList.SelectedItem is StepItem item) || item.IsOverview || item.IsBusy || item.GCode == null) return;
            var gcode = item.GCode;
            var program = new OctoPrintProgram(item.Step.FileStem + gcode.Extension, item.Output.Tool, () => gcode);
            string result = await OctoPrintSender.SendAsync(this, Profile, new[] { program }, SetStatus, SetBusy, Connection.Connection);
            if (result != null) SetStatus(result);
        }

        /// <summary>Start the selected step directly, with laser or spindle.</summary>
        private async void StartLaser_Click(object sender, RoutedEventArgs e)
        {
            // A setting changed just now is still being calculated: do not start with the old paths.
            if (!(StepList.SelectedItem is StepItem item) || item.IsOverview || item.IsBusy || item.GCode == null) return;
            var (step, output, moves) = (item.Step, item.Output, item.Moves);
            if (output.Tool == Tool.Spindle)
            {
                string place = step.Kind switch
                {
                    StepKind.TableHoles => "The sacrificial board must be on the bed, without blank and without pins.",
                    StepKind.BlankHoles => "The blank must be clamped at the pre-drilling position.",
                    _ => "The blank must be on the alignment pins, with the " + (step.Side == BoardSide.Bottom ? "bottom side" : "top side") + " of the board facing up.",
                };
                await CncStarter.RunAsync(this, Connection, Photos, Profile, step.FileStem, item.Bit(_settings), step.MaterialHeightFor(_settings), output.BuildGCode, SetStatus, place);
                return;
            }
            string note = step.Kind == StepKind.PasteStencil ? "The foil for the stencil must be on the bed."
                : "The blank must be on the alignment pins, with the " + (step.Side == BoardSide.Bottom ? "bottom side" : "top side") + " of the board facing up.";
            FollowJob(await LaserStarter.RunAsync(this, Connection, Photos, Profile, step.FileStem, step.MaterialHeightFor(_settings), output.BuildGCode, SetStatus, note), moves);
        }

        private static void TryRemoveEmpty(string created, string chosen)
        {
            try
            {
                if (!string.Equals(Path.GetFullPath(created), Path.GetFullPath(chosen), StringComparison.OrdinalIgnoreCase)
                    && Directory.Exists(created) && !Directory.EnumerateFileSystemEntries(created).Any())
                    Directory.Delete(created);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            if (_lastSaveFolder != null && Directory.Exists(_lastSaveFolder))
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _lastSaveFolder + "\"") { UseShellExecute = true });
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
