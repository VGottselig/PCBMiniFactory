using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Maschine in der Kopfzeile: Name und Zustand, ein Klick öffnet das Menü mit Position, Licht, Lüfter und Trennen.
    /// „Verbinden“ sowie „Pause“ und „Stopp“ stehen direkt daneben. Ohne Adresse im Maschinenprofil nur der Name.
    /// </summary>
    public sealed class ConnectionBar : UserControl
    {
        private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
        private static readonly Brush StopBrush = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C));
        private readonly MachineMonitor _monitor = new MachineMonitor();
        private readonly Ellipse _dot = new Ellipse { Width = 10, Height = 10, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _name = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _short = new TextBlock { Margin = new Thickness(8, 0, 0, 0), MaxWidth = 230, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _arrow = new TextBlock { Text = "▾", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _text = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        private readonly Button _chip = new Button { Padding = new Thickness(10, 6, 10, 6) };
        private readonly Button _connect = new Button { Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(6, 0, 0, 0) };
        private readonly Button _disconnect = new Button { Content = "Trennen", Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 10, 0, 0), ToolTip = "Gibt das Gerät für andere Programme frei" };
        private readonly Button _pause = new Button { Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(6, 0, 0, 0) };
        private readonly Button _stop = new Button { Content = "Stopp", FontWeight = FontWeights.Bold, Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Bricht den Auftrag sofort ab" };
        private readonly Button _light = new Button { Padding = new Thickness(8, 6, 8, 6), Content = Label(Icons.Light, "Licht") };
        private readonly Button _fan = new Button { Padding = new Thickness(8, 6, 8, 6), Content = Label(Icons.Fan, "Lüfter") };
        private readonly ProgressBar _progress = new ProgressBar { Height = 6, Margin = new Thickness(0, 8, 0, 0), Maximum = 100 };
        private readonly FrameworkElement _switches;
        private readonly ContentControl _tools = new ContentControl { Focusable = false };
        private readonly System.Windows.Controls.Primitives.Popup _menu;
        private EnclosureStatus _enclosure;
        private DateTime _enclosureRead;
        private bool _enclosureBusy;
        private readonly OriginTracker _origin = new OriginTracker();
        private MachineProfile _profile;

        public ConnectionBar()
        {
            _connect.Click += async (s, e) => await Toggle();
            _disconnect.Click += async (s, e) => { _menu.IsOpen = false; await Toggle(); };
            _name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            foreach (var text in new[] { _text, _short, _arrow }) text.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            foreach (var b in new[] { _chip, _connect, _disconnect, _light, _fan, _pause, _stop }) b.SetResourceReference(StyleProperty, "FlatButton");
            _stop.Background = _stop.BorderBrush = StopBrush;
            // Die Vorlage hellt den Grund unter der Maus auf, dort bleibt rote Schrift lesbar.
            _stop.Foreground = Brushes.White;
            _stop.MouseEnter += (s, e) => _stop.Foreground = StopBrush;
            _stop.MouseLeave += (s, e) => _stop.Foreground = Brushes.White;
            _stop.Click += async (s, e) => await Control(_stop, "Stopp", c => c.StopAsync());
            _pause.Click += async (s, e) => await Control(_pause, _pause.Content + "", c =>
                _monitor.State.Status?.State == MachineState.Paused ? c.ResumeAsync() : c.PauseAsync());
            _light.Click += async (s, e) => await Switch("Licht", (c, now) => c.SetLightAsync(!now.Light));
            _fan.Click += async (s, e) => await Switch("Lüfter", (c, now) => c.SetFanAsync(!now.Fan));

            var chip = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var e in new UIElement[] { _dot, _name, _short, _arrow }) chip.Children.Add(e);
            _chip.Content = chip;
            var bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var e in new UIElement[] { _chip, _connect, _pause, _stop }) bar.Children.Add(e);
            Content = bar;

            _switches = Pair(_light, _fan, 10);
            var items = new StackPanel();
            foreach (var e in new UIElement[] { _text, _progress, _switches, _tools, _disconnect }) items.Children.Add(e);
            var frame = new Border { Child = items, Width = 270, Padding = new Thickness(12), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) };
            frame.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            frame.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            _menu = new System.Windows.Controls.Primitives.Popup
            {
                Child = frame,
                PlacementTarget = _chip,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                VerticalOffset = 4,
                StaysOpen = false,
                AllowsTransparency = true,
            };
            // Der Klick, der das Menü schließt, soll es nicht gleich wieder öffnen.
            _menu.Opened += (s, e) => _chip.IsHitTestVisible = false;
            _menu.Closed += (s, e) => _chip.IsHitTestVisible = true;
            _chip.Click += (s, e) => _menu.IsOpen = _monitor.State.Phase == MonitorPhase.Connected;
            _tools.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => _menu.IsOpen = false));
            _monitor.Changed += state => Dispatcher.BeginInvoke(new Action(() =>
            {
                var before = _origin.Origin;
                _origin.Update(state.Status);
                if (_origin.Origin is Point2D now && now != before) OriginChanged?.Invoke(now);
                Refresh();
                _ = ReadEnclosure();
            }));
            Refresh();
        }

        /// <summary>Zwei gleich breite Knöpfe nebeneinander.</summary>
        private static FrameworkElement Pair(FrameworkElement left, FrameworkElement right, double top)
        {
            var grid = new Grid { Margin = new Thickness(0, top, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(right, 2);
            grid.Children.Add(left);
            grid.Children.Add(right);
            return grid;
        }

        internal static UIElement Label(ImageSource icon, string text)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(new Image { Source = icon, Width = 18, Height = 18, Margin = new Thickness(0, 0, 6, 0) });
            panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            return panel;
        }

        /// <summary>Weitere Einträge der App im Menü. Ohne Verbindung und während eines Auftrags verschwinden sie.</summary>
        public object Tools { get => _tools.Content; set => _tools.Content = value; }

        /// <summary>Verbunden, und es läuft kein Auftrag: Das Gerät nimmt Befehle der App an.</summary>
        public bool CanOperate => _monitor.State.Phase == MonitorPhase.Connected && !JobActive;

        private bool JobActive => _monitor.State is { Phase: MonitorPhase.Connected, Status.State: MachineState.Running or MachineState.Paused };

        /// <summary>Der zuletzt gemeldete Zustand; null, solange keine Verbindung steht.</summary>
        public MachineStatus Status => _monitor.State.Status;

        /// <summary>Verbindung oder Zustand haben sich geändert.</summary>
        public event Action StateChanged;

        /// <summary>Position des Kopfes in Werkstückkoordinaten; null, wenn sie nicht bekannt ist.</summary>
        public event Action<Point2D?> HeadMoved;

        /// <summary>Der X/Y-Nullpunkt des Werkstücks liegt jetzt hier auf dem Bett (Maschinenkoordinaten).</summary>
        public event Action<Point2D> OriginChanged;

        /// <summary>Der zuletzt verlässlich gemeldete Nullpunkt in Maschinenkoordinaten; null, solange er nicht bekannt ist.</summary>
        public Point2D? Origin => _origin.Origin;

        /// <summary>Liest den Nullpunkt neu und wartet, bis das Gerät ihn verlässlich meldet, höchstens 15 s.</summary>
        public async Task<Point2D> ReadOriginAsync()
        {
            _origin.Reset();
            for (int i = 0; i < 75; i++)
            {
                await Task.Delay(200);
                if (_origin.Origin is Point2D origin) return origin;
            }
            throw new MachineConnectionException("Das Gerät meldet seinen Nullpunkt nicht.");
        }

        /// <summary>Die offene Verbindung; null, solange keine steht.</summary>
        public IMachineConnection Connection => _monitor.Connection;

        /// <summary>Das verbundene Gerät; null, solange keine Verbindung steht.</summary>
        public MachineInfo Info => _monitor.State.Info;

        /// <summary>Neues oder geändertes Profil. Ändert sich die Adresse oder der Token, wird getrennt.</summary>
        public async void SetProfile(MachineProfile profile)
        {
            var old = _profile;
            _profile = profile;
            _name.Text = profile.Name;
            Refresh();
            if (old == null || !_monitor.IsActive) return;
            if (old.SnapmakerUrl != profile.SnapmakerUrl || old.SnapmakerToken != profile.SnapmakerToken
                || old.OctoPrintUrl != profile.OctoPrintUrl || old.OctoPrintApiKey != profile.OctoPrintApiKey)
                await _monitor.StopAsync();
        }

        /// <summary>Beim Schließen der App: trennt, damit das Gerät für andere frei ist. Wartet höchstens 4 s.</summary>
        public void Shutdown() => _monitor.StopAsync().Wait(TimeSpan.FromSeconds(4));

        /// <summary>Pause, Weiter oder Stopp ohne Rückfrage; ein Fehler darf nicht unbemerkt bleiben.</summary>
        private async Task Control(Button button, string caption, Func<IJobControl, Task> action)
        {
            button.IsEnabled = false;
            try
            {
                if (Connection is IJobControl jobs) await action(jobs);
                else throw new MachineConnectionException("Keine Verbindung.");
            }
            catch (MachineConnectionException ex)
            {
                MessageBox.Show(Window.GetWindow(this), caption + " ist nicht angekommen: " + ex.Message + "\n\nBitte am Gerät bedienen, im Notfall ausschalten.",
                    caption, MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                button.IsEnabled = true;
            }
        }

        /// <summary>
        /// Liest Licht und Lüfter alle paar Sekunden, denn auch der Touchscreen und jeder Auftrag schalten sie.
        /// </summary>
        private async Task ReadEnclosure(bool now = false)
        {
            if (Connection is not IEnclosure enclosure)
            {
                ShowEnclosure(null);
                return;
            }
            if (_enclosureBusy || (!now && DateTime.UtcNow - _enclosureRead < TimeSpan.FromSeconds(3))) return;
            _enclosureBusy = true;
            try
            {
                ShowEnclosure(await enclosure.GetEnclosureAsync());
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is ObjectDisposedException)
            {
                // Nur Anzeige; die Verbindung selbst überwacht der Monitor.
                ShowEnclosure(null);
            }
            finally
            {
                _enclosureBusy = false;
                _enclosureRead = DateTime.UtcNow;
            }
        }

        private void ShowEnclosure(EnclosureStatus status)
        {
            _enclosure = status;
            ShowSwitches();
            if (status == null) return;
            Show(_light, "Licht", status.Light);
            Show(_fan, "Lüfter", status.Fan);

            static void Show(Button button, string caption, bool on)
            {
                button.SetResourceReference(BackgroundProperty, on ? "SelectedBrush" : "PanelBrush");
                button.SetResourceReference(BorderBrushProperty, on ? "AccentBrush" : "LineBrush");
                button.ToolTip = caption + " im Gehäuse ist " + (on ? "an" : "aus") + ", Klick schaltet um";
                System.Windows.Automation.AutomationProperties.SetName(button, caption + ": " + (on ? "an" : "aus"));
            }
        }

        private void ShowSwitches() => _switches.Visibility = Shown(_enclosure != null);

        private static Visibility Shown(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

        private async Task Switch(string caption, Func<IEnclosure, EnclosureStatus, Task> action)
        {
            if (Connection is not IEnclosure enclosure || _enclosure is not EnclosureStatus now) return;
            _light.IsEnabled = _fan.IsEnabled = false;
            try
            {
                await action(enclosure, now);
                // Kurz warten, dann zeigen, was das Gerät wirklich meldet.
                await Task.Delay(400);
                await ReadEnclosure(now: true);
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is ObjectDisposedException)
            {
                MessageBox.Show(Window.GetWindow(this), caption + " ließ sich nicht schalten: " + ex.Message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _light.IsEnabled = _fan.IsEnabled = true;
            }
        }

        private async Task Toggle()
        {
            if (_monitor.IsActive)
            {
                _connect.IsEnabled = _disconnect.IsEnabled = false;
                try { await _monitor.StopAsync(); }
                finally { _connect.IsEnabled = _disconnect.IsEnabled = true; }
                return;
            }
            try
            {
                _monitor.Start(MachineConnections.Create(_profile));
            }
            catch (MachineConnectionException ex)
            {
                MessageBox.Show(Window.GetWindow(this), ex.Message + "\n\nEinstellungen → Maschine bearbeiten.", "Verbinden", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Refresh()
        {
            var state = _monitor.State;
            bool configured = _profile != null && MachineConnections.IsConfigured(_profile), connected = state.Phase == MonitorPhase.Connected;
            _text.Text = Describe(state, position: true);
            _short.Text = Describe(state, position: false);
            _chip.ToolTip = !configured ? "Für diese Maschine ist keine Adresse eingetragen (Einstellungen → Maschine bearbeiten)." : _text.Text;
            _chip.IsEnabled = configured;
            _dot.Visibility = _short.Visibility = Shown(configured);
            _arrow.Visibility = Shown(connected);
            System.Windows.Automation.AutomationProperties.SetName(_chip, "Maschine");
            if (!connected) _menu.IsOpen = false;
            _connect.Visibility = Shown(configured && !connected);
            _connect.Content = state.Phase is MonitorPhase.Connecting or MonitorPhase.Waiting ? "Abbrechen" : "Verbinden";
            _connect.ToolTip = "Verbindet und bleibt verbunden. Beim Snapmaker sind Luban, sm2uploader und n8n so lange ausgesperrt.";
            // Pause und Stopp ohne Umweg über das Menü.
            _pause.Visibility = _stop.Visibility = Shown(JobActive && _monitor.Connection is IJobControl);
            _pause.Content = state.Status?.State == MachineState.Paused ? "Weiter" : "Pause";
            _progress.Visibility = Shown(JobActive && Percent(state.Status) != null);
            _progress.Value = Percent(state.Status) ?? 0;
            ShowSwitches();
            _tools.Visibility = Shown(CanOperate);
            _dot.Fill = new SolidColorBrush(state.Phase switch
            {
                MonitorPhase.Connected => Color.FromRgb(0x2E, 0x9E, 0x44),
                MonitorPhase.Connecting or MonitorPhase.Waiting => Color.FromRgb(0xE0, 0x9A, 0x1A),
                MonitorPhase.Failed => Color.FromRgb(0xC4, 0x2B, 0x1C),
                _ => Color.FromRgb(0xB0, 0xB6, 0xBF),
            });
            HeadMoved?.Invoke(state.Status is { Homed: not false, Position: MachinePosition p } ? new Point2D(p.X, p.Y) : null);
            StateChanged?.Invoke();
        }

        private static double? Percent(MachineStatus status) =>
            status is { CurrentLine: int line, TotalLines: int total } && total > 0 ? Math.Clamp(100 * (long)line / total, 0, 100) : null;

        private static string Describe(MonitorState state, bool position)
        {
            switch (state.Phase)
            {
                case MonitorPhase.Disconnected: return "nicht verbunden";
                case MonitorPhase.Connecting: return "Verbinde …";
                case MonitorPhase.Waiting: return "Warte: " + state.Message;
                case MonitorPhase.Failed: return state.Message;
            }
            var status = state.Status;
            string text = status.State switch
            {
                MachineState.Idle => "bereit",
                MachineState.Running => "läuft",
                MachineState.Paused => "Pause",
                MachineState.Unknown => "Status unbekannt",
                _ => status.Text.Length > 0 ? status.Text : "nicht bereit",
            };
            if (status.State is MachineState.Running or MachineState.Paused)
            {
                if (Percent(status) is double percent) text += " " + percent + " %";
                if (status.Remaining is TimeSpan rest && rest > TimeSpan.Zero)
                    text += ", noch " + (rest.TotalMinutes >= 1 ? Math.Ceiling(rest.TotalMinutes) + " min" : "unter 1 min");
            }
            if (!position) return text;
            if (status.Homed == false) return text + " · nicht referenziert";
            if (status.Position is MachinePosition p)
                text += string.Format(De, " · X {0:0.0}  Y {1:0.0}  Z {2:0.0}", p.X, p.Y, p.Z);
            return text;
        }
    }
}
