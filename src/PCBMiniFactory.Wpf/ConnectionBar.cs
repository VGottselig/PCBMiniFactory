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
    /// Verbindung zum Gerät in der Statuszeile: Zustand, Position und „Verbinden / Trennen“. Unsichtbar, wenn im
    /// Maschinenprofil keine Adresse steht.
    /// </summary>
    public sealed class ConnectionBar : UserControl
    {
        private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
        private readonly MachineMonitor _monitor = new MachineMonitor();
        private readonly Ellipse _dot = new Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 460, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _caption = new TextBlock();
        private readonly Button _button;
        private readonly Button _pause = new Button { Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed };
        private readonly Button _stop = new Button { Content = "Stopp", FontWeight = FontWeights.Bold, Margin = new Thickness(4, 0, 0, 0), Visibility = Visibility.Collapsed, ToolTip = "Bricht den Auftrag sofort ab" };
        private readonly Button _light = new Button { Margin = new Thickness(8, 0, 0, 0), Visibility = Visibility.Collapsed, ToolTip = "Licht im Gehäuse umschalten" };
        private readonly Button _fan = new Button { Margin = new Thickness(4, 0, 0, 0), Visibility = Visibility.Collapsed, ToolTip = "Lüfter im Gehäuse umschalten" };
        private EnclosureStatus _enclosure;
        private DateTime _enclosureRead;
        private bool _enclosureBusy;
        private readonly OriginTracker _origin = new OriginTracker();
        private MachineProfile _profile;

        public ConnectionBar()
        {
            _button = new Button { Content = _caption, Margin = new Thickness(8, 0, 0, 0) };
            _button.SetResourceReference(StyleProperty, "ToolButton");
            _button.Click += async (s, e) => await Toggle();
            _text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) };
            panel.Children.Add(_dot);
            panel.Children.Add(_text);
            foreach (var b in new[] { _light, _fan, _pause, _stop })
            {
                b.SetResourceReference(StyleProperty, "ToolButton");
                panel.Children.Add(b);
            }
            _stop.Foreground = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C));
            _stop.Click += async (s, e) => await Control(_stop, "Stopp", c => c.StopAsync());
            _pause.Click += async (s, e) => await Control(_pause, _pause.Content + "", c =>
                _monitor.State.Status?.State == MachineState.Paused ? c.ResumeAsync() : c.PauseAsync());
            _light.Click += async (s, e) => await Switch("Licht", (c, now) => c.SetLightAsync(!now.Light));
            _fan.Click += async (s, e) => await Switch("Lüfter", (c, now) => c.SetFanAsync(!now.Fan));
            panel.Children.Add(_button);
            Content = panel;
            Visibility = Visibility.Collapsed;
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
            Visibility = MachineConnections.IsConfigured(profile) ? Visibility.Visible : Visibility.Collapsed;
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
            _light.Visibility = _fan.Visibility = status == null ? Visibility.Collapsed : Visibility.Visible;
            if (status == null) return;
            _light.Content = "Licht: " + (status.Light ? "an" : "aus");
            _fan.Content = "Lüfter: " + (status.Fan ? "an" : "aus");
        }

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
                _button.IsEnabled = false;
                try { await _monitor.StopAsync(); }
                finally { _button.IsEnabled = true; }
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
            _text.Text = Describe(state);
            _text.ToolTip = _text.Text;
            _caption.Text = state.Phase switch
            {
                MonitorPhase.Connected => "Trennen",
                MonitorPhase.Connecting or MonitorPhase.Waiting => "Abbrechen",
                _ => "Verbinden",
            };
            System.Windows.Automation.AutomationProperties.SetName(_button, _caption.Text);
            _button.ToolTip = state.Phase == MonitorPhase.Connected
                ? "Gibt das Gerät für andere Programme frei"
                : "Verbindet und bleibt verbunden. Beim Snapmaker sind Luban, sm2uploader und n8n so lange ausgesperrt.";
            var job = state.Phase == MonitorPhase.Connected && _monitor.Connection is IJobControl ? state.Status?.State : null;
            _pause.Visibility = _stop.Visibility = job is MachineState.Running or MachineState.Paused ? Visibility.Visible : Visibility.Collapsed;
            _pause.Content = job == MachineState.Paused ? "Weiter" : "Pause";
            _dot.Fill = new SolidColorBrush(state.Phase switch
            {
                MonitorPhase.Connected => Color.FromRgb(0x2E, 0x9E, 0x44),
                MonitorPhase.Connecting or MonitorPhase.Waiting => Color.FromRgb(0xE0, 0x9A, 0x1A),
                MonitorPhase.Failed => Color.FromRgb(0xC4, 0x2B, 0x1C),
                _ => Color.FromRgb(0xB0, 0xB6, 0xBF),
            });
            HeadMoved?.Invoke(state.Status is { Homed: not false, Position: MachinePosition p } ? new Point2D(p.X, p.Y) : null);
        }

        private static string Describe(MonitorState state)
        {
            switch (state.Phase)
            {
                case MonitorPhase.Disconnected: return "Nicht verbunden";
                case MonitorPhase.Connecting: return "Verbinde …";
                case MonitorPhase.Waiting: return "Warte: " + state.Message;
                case MonitorPhase.Failed: return state.Message;
            }
            var status = state.Status;
            string text = state.Info.Name + " · " + status.State switch
            {
                MachineState.Idle => "bereit",
                MachineState.Running => "läuft",
                MachineState.Paused => "Pause",
                MachineState.Unknown => "Status unbekannt",
                _ => status.Text.Length > 0 ? status.Text : "nicht bereit",
            };
            if (status.State is MachineState.Running or MachineState.Paused)
            {
                if (status.CurrentLine is int line && status.TotalLines is int total && total > 0)
                    text += " " + Math.Clamp(100 * (long)line / total, 0, 100) + " %";
                if (status.Remaining is TimeSpan rest && rest > TimeSpan.Zero)
                    text += ", noch " + (rest.TotalMinutes >= 1 ? Math.Ceiling(rest.TotalMinutes) + " min" : "unter 1 min");
            }
            if (status.Homed == false) return text + " · nicht referenziert";
            if (status.Position is MachinePosition p)
                text += string.Format(De, " · X {0:0.0}  Y {1:0.0}  Z {2:0.0}", p.X, p.Y, p.Z);
            return text;
        }
    }
}
