using Microsoft.Win32;
using PCBMiniFactory.Core;
using PCBMiniFactory.Import;
using PCBMiniFactory.Machine;
using PCBMiniFactory.Workflow;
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
    /// Hauptfenster: Gerber laden, Schritte links, Vorschau in der Mitte, Einstellungen des gewählten Schritts rechts.
    /// </summary>
    public partial class MainWindow : Window
    {
        private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
        private static readonly string ProcessSettingsPath = Path.Combine(MachineLibrary.DefaultRoot, "process.json");
        private static readonly string RecentPath = Path.Combine(MachineLibrary.DefaultRoot, "recent.txt");
        private static readonly string UiStatePath = Path.Combine(MachineLibrary.DefaultRoot, "ui.json");
        private readonly UiState _ui = UiState.Load(UiStatePath, RecentPath);

        private readonly ObservableCollection<StepItem> _items = new ObservableCollection<StepItem>();
        private readonly ProcessSettings _settings = ProcessSettings.LoadOrDefault(ProcessSettingsPath);
        private MachineLibrary _machines;
        private PinLayout _pins;
        private BoardData _board;
        private string _boardPath;
        private ProcessPlan _plan;
        private string _lastSaveFolder;
        private int _loadVersion;
        private readonly Dictionary<StepItem, int> _computeVersion = new Dictionary<StepItem, int>();

        public MainWindow()
        {
            InitializeComponent();
            StepList.ItemsSource = _items;
            Preview.EmptyText = "Gerber-ZIP oder Gerber-Ordner hierher ziehen\noder oben „Gerber öffnen …“ wählen";
            RestoreWindow();
            Closing += (s, e) =>
            {
                // Ein Feld, das gerade bearbeitet wird, übernimmt seinen Wert beim Verlassen; so geht beim Schließen nichts verloren.
                System.Windows.Input.Keyboard.ClearFocus();
                SaveWindow();
            };
            OpenMachines();
            UpdatePins();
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
                    await LoadBoard(paths[0]);
            };
            // Die Vorschau ist ein WinForms-Steuerelement und bekommt die WPF-Ereignisse nicht; Ablegen geht dort direkt.
            Preview.AllowDrop = true;
            Preview.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(System.Windows.Forms.DataFormats.FileDrop) ? System.Windows.Forms.DragDropEffects.Copy : System.Windows.Forms.DragDropEffects.None;
            Preview.DragDrop += async (s, e) =>
            {
                if (e.Data.GetData(System.Windows.Forms.DataFormats.FileDrop) is string[] paths && paths.Length > 0)
                    await LoadBoard(paths[0]);
            };

            Loaded += async (s, e) =>
            {
                string start = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault() ?? _ui.LastBoard;
                if (!string.IsNullOrEmpty(start) && (File.Exists(start) || Directory.Exists(start)))
                    await LoadBoard(start);
            };
        }

        private MachineProfile Profile => _machines.Selected ?? MachineProfile.Default;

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
            Title = (_board != null && _board.Name.Length > 0 ? _board.Name + " – " : "") + "PCBMiniFactory";
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            string before = MachineProfileStore.ToJson(Profile);
            var dialog = new SettingsWindow(_machines) { Owner = this };
            dialog.ShowDialog();
            UpdateMachineText();
            if (MachineProfileStore.ToJson(Profile) == before) return;
            UpdatePins();
            if (_plan == null) return;
            // Steht der gewählte Rohling nicht mehr im Profil, neu wählen.
            if (_pins.Find(_settings.Job.Blank) == null) ProcessPlan.ChooseBlank(_board, _settings, _pins);
            SaveSettings();
            _plan = ProcessPlan.Create(_board, _settings, _pins);
            UpdateBoardInfo();
            RecomputeAll();
            ShowDetail(StepList.SelectedItem as StepItem);
        }

        /// <summary>Liest Stifte und Rohlinge aus dem Profil. Bei Eingabefehlern gelten die Vorgaben.</summary>
        private void UpdatePins()
        {
            try
            {
                _pins = PinLayout.From(Profile);
            }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException)
            {
                _pins = PinLayout.From(MachineProfile.Default with { PinCenter = Profile.PinCenter });
                MessageBox.Show(this, "Passstifte im Maschinenprofil: " + ex.Message + "\nEs gelten die Vorgaben.", "Maschine", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void UpdateBoardInfo()
        {
            if (_board == null) return;
            var b = _board.Bounds;
            var placement = ProcessPlan.For(_board, _settings, _pins);
            BoardInfo.Text = b.Width.ToString("0.0", De) + " × " + b.Height.ToString("0.0", De) + " mm · "
                + (_board.IsDoubleSided ? "doppelseitig" : "einseitig") + " · "
                + _board.Drills.Count + " Bohrungen" + (_board.HasOutline ? "" : " · keine Kontur, Rechteck angenommen")
                + " · Rohling " + (placement.Blank?.ToString() ?? "–") + (_settings.Job.Rotate ? ", gedreht" : "");
            BoardWarning.Text = placement.FitProblem ?? "";
            BoardWarning.Visibility = placement.FitProblem == null ? Visibility.Collapsed : Visibility.Visible;
        }

        // ---------- Laden ----------

        private async void Open_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Gerber-Daten öffnen",
                Filter = "Gerber-Daten (ZIP oder eine Datei des Ordners)|*.zip;*.gtl;*.gbl;*.gto;*.gbo;*.gts;*.gbs;*.gko;*.gm1;*.gbr;*.ger;*.drl;*.xln;*.txt|Alle Dateien|*.*",
            };
            if (_boardPath != null)
                dialog.InitialDirectory = File.Exists(_boardPath) ? Path.GetDirectoryName(_boardPath) : _boardPath;
            if (dialog.ShowDialog(this) != true) return;
            string path = dialog.FileName;
            // Eine einzelne Gerber-Datei steht für den ganzen Ordner.
            if (!string.Equals(Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase))
                path = Path.GetDirectoryName(path);
            await LoadBoard(path);
        }

        private async Task LoadBoard(string path)
        {
            int version = ++_loadVersion;
            SetBusy(true);
            SetStatus("Lade " + Path.GetFileName(path.TrimEnd('\\', '/')) + " …");
            BoardData board;
            try
            {
                board = await Task.Run(() => GerberBoard.LoadBoardData(path));
            }
            catch (Exception ex)
            {
                SetBusy(false);
                SetStatus("Laden fehlgeschlagen.");
                MessageBox.Show(this, "Die Gerber-Daten konnten nicht geladen werden:\n" + ex.Message, "Gerber öffnen", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            if (version != _loadVersion) return;
            SetBusy(false);

            if (!board.HasLayer(LayerKind.Copper, BoardSide.Top) && !board.HasLayer(LayerKind.Copper, BoardSide.Bottom))
            {
                SetStatus("Keine Kupferlage gefunden.");
                MessageBox.Show(this, "In \"" + path + "\" wurde keine Kupferlage gefunden.", "Gerber öffnen", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _board = board;
            _boardPath = path;
            _ui.LastBoard = path;
            _ui.TrySave(UiStatePath);
            // Den gewählten Rohling behalten, solange die Platine darauf passt.
            if (!ProcessPlan.KeepOrChooseBlank(board, _settings, _pins) && _pins.Find(_settings.Job.Blank) == null && _pins.Blanks.Count > 0)
                _settings.Job.Blank = _pins.Blanks.OrderByDescending(x => x.Width * x.Length).First().Name;
            SaveSettings();
            _plan = ProcessPlan.Create(board, _settings, _pins);
            _lastSaveFolder = _ui.SaveFolders.TryGetValue(path, out var folder) && Directory.Exists(folder) ? folder : null;
            OpenFolderButton.Visibility = Visibility.Collapsed;

            _items.Clear();
            _computeVersion.Clear();
            _items.Add(StepItem.Overview());
            foreach (var step in _plan.Steps)
            {
                var item = StepItem.For(step);
                item.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName != nameof(StepItem.Enabled)) return;
                    _settings.EnabledSteps[item.Step.Key] = item.Enabled;
                    SaveSettings();
                    UpdateTotals();
                };
                _items.Add(item);
            }

            BoardName.Text = board.Name;
            UpdateBoardInfo();
            UpdateMachineText();
            SaveAllButton.IsEnabled = true;
            StepList.SelectedIndex = 0;
            SetStatus("Geladen: " + path);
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
                SetStatus("Einstellungen konnten nicht gespeichert werden: " + ex.Message);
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
                // Nur übernehmen, wenn das Fenster noch auf einem sichtbaren Bildschirmbereich liegt.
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

        private void Recompute(IEnumerable<StepItem> items)
        {
            if (_board == null) return;
            // Berechnet wird mit einer Kopie der Einstellungen, damit während der Rechnung weiter bearbeitet werden kann.
            var plan = ProcessPlan.Create(_board, _settings.Clone(), _pins);
            var profile = Profile;
            foreach (var item in items.ToList())
            {
                var step = plan.Steps.Single(s => s.Kind == item.Step.Kind && s.Side == item.Step.Side);
                _ = ComputeAsync(item, plan, step, profile);
            }
            UpdateTotals();
        }

        private async Task ComputeAsync(StepItem item, ProcessPlan plan, ProcessStep step, MachineProfile profile)
        {
            int version = _computeVersion.TryGetValue(item, out int v) ? v + 1 : 1;
            _computeVersion[item] = version;
            item.IsBusy = true;
            item.Error = null;
            item.Summary = "wird berechnet …";
            UpdateBusy();
            try
            {
                var (output, gcode) = await Task.Run(() =>
                {
                    var o = StepPlanner.Plan(plan, step);
                    return (o, o.IsEmpty ? null : o.BuildGCode(profile));
                });
                if (_computeVersion[item] != version) return;
                item.Output = output;
                item.GCode = gcode;
                item.Summary = output.Summary + (gcode != null ? " · " + Duration(gcode.Statistics.EstimatedSeconds) : "");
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

        private void UpdateBusy()
        {
            bool busy = _items.Any(i => i.IsBusy);
            SetBusy(busy);
            if (!busy && _board != null) SetStatus(_lastSaveFolder != null ? StatusText.Text : "Fertig berechnet.");
            else if (busy) SetStatus("Berechne Werkzeugwege …");
        }

        private void UpdateTotals()
        {
            var active = _items.Where(i => !i.IsOverview && i.Enabled).ToList();
            double seconds = active.Where(i => i.GCode != null).Sum(i => i.GCode.Statistics.EstimatedSeconds);
            TotalText.Text = active.Count + (active.Count == 1 ? " Schritt aktiv" : " Schritte aktiv")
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
            ShowDetail(StepList.SelectedItem as StepItem);
        }

        private void ShowDetail(StepItem item, bool keepView = false)
        {
            if (item == null)
            {
                DetailTitle.Text = _board == null ? "Willkommen" : "";
                DetailSubtitle.Text = _board == null ? "Zum Start eine Platine öffnen." : "";
                DetailBadge.Background = Brushes.Gray;
                InstructionText.Text = "Gerber-Daten öffnen: als ZIP, als Ordner oder per Ziehen und Ablegen auf das Fenster. "
                    + "Die Schritte werden aus den vorhandenen Lagen erstellt; bei doppelseitigen Platinen kommen Passlöcher zum Wenden dazu.";
                FormHost.Content = null;
                SharedHint.Visibility = Visibility.Collapsed;
                DetailStats.Text = "";
                SaveStepButton.IsEnabled = false;
                if (!keepView) { Preview.ClearLayers(); Preview.ZoomToFit(Bounds2D.Empty); }
                return;
            }

            DetailTitle.Text = item.Title + (item.HasSide ? " " + item.SideText : "");
            DetailBadge.Background = item.Brush;
            InstructionText.Text = item.Instructions();

            if (item.IsOverview)
            {
                DetailSubtitle.Text = "Rohling und Lage auf den Passstiften";
                SharedHint.Visibility = Visibility.Collapsed;
                var placement = ProcessPlan.For(_board, _settings, _pins);
                if (placement.FitProblem != null)
                    DetailStats.Text = "⚠ " + placement.FitProblem;
                else
                {
                    var (w, l) = _pins.UsableSize(placement.Blank);
                    DetailStats.Text = "Passt. Nutzbar auf " + placement.Blank + ": " + w.ToString("0.0", De) + " × " + l.ToString("0.0", De) + " mm";
                }
                SaveStepButton.IsEnabled = false;
            }
            else
            {
                var step = item.Step;
                string file = step.FileStem + (item.GCode?.Extension ?? Profile.FileExtensionFor(step.Tool));
                DetailSubtitle.Text = item.ToolText + " · " + file;
                bool shared = _plan.Steps.Count(s => s.Kind == step.Kind) > 1;
                SharedHint.Text = "Diese Einstellungen gelten für Ober- und Unterseite.";
                SharedHint.Visibility = shared ? Visibility.Visible : Visibility.Collapsed;
                DetailStats.Text = Stats(item);
                SaveStepButton.IsEnabled = item.GCode != null && !item.IsBusy;
            }

            if (!keepView || FormHost.Tag != (object)item)
            {
                object target = item.IsOverview ? _settings.Job : _settings.For(item.Step.Kind);
                var choices = new Dictionary<string, IReadOnlyList<string>> { [nameof(JobSettings.Blank)] = _pins.Blanks.Select(x => x.Name).ToList() };
                var form = new PropertyForm(target, choices);
                form.Changed += (s, e) => OnSettingsChanged(item);
                FormHost.Content = form;
                FormHost.Tag = item;
            }
            ShowPreview(item, keepView);
        }

        private string Stats(StepItem item)
        {
            if (item.HasError) return "Fehler: " + item.Error;
            if (item.IsBusy || item.Output == null) return "Wird berechnet …";
            if (item.GCode == null) return "Für diesen Schritt gibt es nichts zu tun.";
            var s = item.GCode.Statistics;
            return item.GCode.Lines.Count.ToString("N0", De) + " Zeilen · " + Duration(s.EstimatedSeconds) + "\n"
                + "X " + s.MinX.ToString("0.0", De) + " … " + s.MaxX.ToString("0.0", De)
                + " · Y " + s.MinY.ToString("0.0", De) + " … " + s.MaxY.ToString("0.0", De) + " mm";
        }

        private void OnSettingsChanged(StepItem item)
        {
            try
            {
                _settings.Save(ProcessSettingsPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                SetStatus("Einstellungen konnten nicht gespeichert werden: " + ex.Message);
            }
            if (item.IsOverview || item.Step.Kind == StepKind.Outline)
            {
                // Rohling, Drehung und Fräserradius bestimmen Lage und Passform und damit alle Schritte.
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
                AddLines(outline, Drawing.Color.FromArgb(200, 205, 212), 0, "Kontur");
                if (_board.HasLayer(LayerKind.Copper, BoardSide.Bottom))
                    AddLines(placement.Map(Outlines(_board.Layer(LayerKind.Copper, BoardSide.Bottom)), BoardSide.Top), Drawing.Color.FromArgb(120, 58, 155, 240), 0, "Kupfer unten (durchscheinend)");
                if (_board.HasLayer(LayerKind.Copper, BoardSide.Top))
                    AddLines(placement.Map(Outlines(_board.Layer(LayerKind.Copper, BoardSide.Top)), BoardSide.Top), ToDrawing(StepItem.ColorOf(StepKind.Copper)), 0, "Kupfer oben");
                if (_board.HasLayer(LayerKind.Silk, BoardSide.Top))
                    AddLines(placement.Map(Outlines(_board.Layer(LayerKind.Silk, BoardSide.Top)), BoardSide.Top), ToDrawing(StepItem.ColorOf(StepKind.Silk)), 0, "Beschriftung oben");
                if (_board.Drills.Count > 0)
                {
                    Preview.AddHoles(_board.Drills.Select(d => d with { Center = placement.Map(d.Center, BoardSide.Top) }).ToList(), ToDrawing(StepItem.ColorOf(StepKind.Drill)));
                    Preview.AddLegend("Bohrungen", ToDrawing(StepItem.ColorOf(StepKind.Drill)));
                }
                if (!placement.BlankBounds.IsEmpty)
                    AddLines(Outlines(new[] { Rectangle(placement.BlankBounds) }), muted, 0, "Rohling " + placement.Blank);
                AddPinsAndAxis(placement);
            }
            else
            {
                var output = item.Output;
                if (output != null)
                {
                    AddLines(output.Context, muted, 0, item.Step.IsPreparation ? "Rohling" : "Rohling, Kupfer und Kontur zur Orientierung");
                    var color = ToDrawing(item.Color);
                    if (output.Paths.Count > 0)
                    {
                        // Laserbahnen in echter Linienbreite: So sieht man, was belichtet wird.
                        var c = item.Step.Kind == StepKind.Outline ? Drawing.Color.FromArgb(150, color) : Drawing.Color.FromArgb(210, color);
                        AddLines(output.Paths, c, (float)output.LineWidth,
                            item.Step.Kind == StepKind.Outline ? "Fräsbahn (Fräserbreite)" : "Laserbahnen (Linienbreite)");
                    }
                    if (output.Tabs.Count > 0)
                        AddLines(output.Tabs, Drawing.Color.FromArgb(245, 245, 245), (float)output.LineWidth, "Haltestege (Sollbruchstellen)");
                    if (output.Holes.Count > 0)
                    {
                        Preview.AddHoles(output.Holes, color);
                        Preview.AddLegend(item.Step.IsPreparation ? "Löcher für die Passstifte" : "Bohrungen", color);
                    }
                }
                if (item.Step.Kind != StepKind.TableHoles)
                    AddPinsAndAxis(placement);
            }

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

        /// <summary>Die fest montierten Stifte und die Spiegelachse durch sie.</summary>
        private void AddPinsAndAxis(Placement placement)
        {
            var pins = placement.Pins.Pins;
            if (pins.Count == 0) return;
            var pinColor = ToDrawing(StepItem.ColorOf(StepKind.TableHoles));
            var view = placement.ViewBounds;
            var axis = new Polyline(new[] { new Point2D(placement.MirrorAxisX, view.MinY - 8), new Point2D(placement.MirrorAxisX, view.MaxY + 8) });
            Preview.AddPolylines(new[] { axis }, Drawing.Color.FromArgb(110, pinColor));
            Preview.AddHoles(pins.Select(p => new Drill(p, placement.Pins.Diameter)).ToList(), pinColor);
            Preview.AddLegend("Passstifte und Spiegelachse", pinColor);
        }
        private void AddLines(IReadOnlyList<Polyline> lines, Drawing.Color color, float width, string legend)
        {
            if (lines.Count == 0) return;
            Preview.AddPolylines(lines, color, width);
            Preview.AddLegend(legend, Drawing.Color.FromArgb(255, color));
        }

        private static IReadOnlyList<Polyline> Outlines(IEnumerable<Polygon> polygons) =>
            PCBMiniFactory.Toolpath.PolygonOperations.ToClosedPolylines(polygons);

        private static Polygon Rectangle(Bounds2D b) => PCBMiniFactory.Toolpath.PolygonOperations.Rectangle(b);

        private static Drawing.Color ToDrawing(Color c) => Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);

        // ---------- Speichern ----------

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
                Title = "G-Code speichern",
                FileName = item.Step.FileStem + item.GCode.Extension,
                Filter = "G-Code (*" + item.GCode.Extension + ")|*" + item.GCode.Extension + "|Alle Dateien|*.*",
                InitialDirectory = Directory.Exists(folder) ? folder : Path.GetDirectoryName(folder),
            };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                item.GCode.SaveTo(dialog.FileName);
                RememberSaveFolder(Path.GetDirectoryName(dialog.FileName));
                OpenFolderButton.Visibility = Visibility.Visible;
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
                MessageBox.Show(this, "Diese Schritte haben Fehler:\n" + string.Join("\n", failed.Select(i => i.Step + ": " + i.Error)),
                    "Speichern", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var dialog = new OpenFolderDialog { Title = "Ordner für den G-Code wählen" };
            string folder = _lastSaveFolder ?? DefaultOutputFolder();
            try { Directory.CreateDirectory(folder); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
            if (dialog.ShowDialog(this) != true) return;

            var written = new List<string>();
            try
            {
                foreach (var item in active.Where(i => i.GCode != null))
                {
                    string path = Path.Combine(dialog.FolderName, item.Step.FileStem + item.GCode.Extension);
                    item.GCode.SaveTo(path);
                    written.Add(Path.GetFileName(path));
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ShowError("G-Code konnte nicht gespeichert werden", ex);
            }
            // Ein leerer Ordner, den wir angelegt haben und in den nichts geschrieben wurde, bleibt nicht liegen.
            TryRemoveEmpty(folder, dialog.FolderName);
            RememberSaveFolder(dialog.FolderName);
            OpenFolderButton.Visibility = Visibility.Visible;
            SetStatus(written.Count + " Dateien gespeichert in " + dialog.FolderName + ": " + string.Join(", ", written));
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

        // ---------- Allgemein ----------

        private void SetStatus(string text) => StatusText.Text = text;

        private void SetBusy(bool busy) => BusyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;

        private void ShowError(string message, Exception ex)
        {
            MessageBox.Show(this, message + ":\n" + ex.Message, "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
