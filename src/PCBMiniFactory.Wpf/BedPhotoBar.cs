using GdiRender;
using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Tool = PCBMiniFactory.Machine.Tool;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Fotos vom Bett unter der Vorschau, für beide Apps: Bettfoto und Detailfoto aufnehmen, anzeigen und abdunkeln, dazu
    /// „Messen“ für die Materialstärke und „Kamera kalibrieren“. Die Vorschau muss in Werkstückkoordinaten zeichnen.
    /// </summary>
    public sealed class BedPhotoBar : UserControl
    {
        private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
        private readonly Button _photo = new Button { Padding = new Thickness(8, 5, 8, 5), Content = ConnectionBar.Label(Icons.Camera, "Bettfoto") };
        private readonly ToggleButton _detail = new ToggleButton { Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(8, 0, 0, 0), Content = ConnectionBar.Label(Icons.Magnifier, "Detailfoto") };
        private readonly Button _calibrate = new Button { Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 10, 0, 0), Content = "Kamera kalibrieren …" };
        private readonly CheckBox _check = new CheckBox { Content = "Foto", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Fotos in der Vorschau zeigen" };
        private readonly Slider _brightness = new Slider { Minimum = 20, Maximum = 100, Value = 75, Width = 120, Margin = new Thickness(12, 0, 0, 0), SmallChange = 5, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center };
        private readonly StackPanel _tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 0) };
        private readonly StackPanel _view = new StackPanel { Orientation = Orientation.Horizontal };
        private GdiRenderControl _preview;
        private ConnectionBar _connection;
        private Func<double> _thickness;
        private Func<MachineProfile> _profile;

        public BedPhotoBar()
        {
            _photo.SetResourceReference(StyleProperty, "FlatButton");
            _calibrate.SetResourceReference(StyleProperty, "FlatButton");
            _detail.SetResourceReference(StyleProperty, "PanelToggle");
            MeasureButton.SetResourceReference(StyleProperty, "PanelToggle");
            _photo.ToolTip = "Fotografiert das Bett und legt das Bild maßstäblich in die Vorschau, passend zur Oberfläche des Materials (Materialstärke rechts). Der Kopf fährt dazu sofort nach oben über das Bett, der Laser bleibt aus.";
            _detail.ToolTip = "Danach die Stelle in der Vorschau anklicken: Die Kamera fährt sofort dicht darüber (etwa 9 cm über dem Material, nichts Hohes auf dem Bett lassen) und legt ein feineres Bild von rund 13 × 17 cm über das Bettfoto. Der Laser bleibt aus. Esc bricht ab.";
            _calibrate.ToolTip = "Lasert ein Gitter auf Papier und misst daran, wie genau das Bettfoto liegt. Vorher kommt eine Abfrage. Die Kalibrierung im Gerät bleibt unverändert.";
            _brightness.ToolTip = "Helligkeit der Fotos: dunkler, wenn Bahnen auf hellem Material schlecht zu sehen sind";
            void Name(DependencyObject e, string name) => System.Windows.Automation.AutomationProperties.SetName(e, name);
            Name(_photo, "Bettfoto aufnehmen");
            Name(_detail, "Detailfoto");
            Name(MeasureButton, "Dicke messen");
            Name(_brightness, "Helligkeit der Fotos");

            _photo.Click += (s, e) => TakePhoto();
            _calibrate.Click += (s, e) => Calibrate();
            _detail.Checked += (s, e) => Pick(MeasureButton);
            MeasureButton.Checked += (s, e) => Pick(_detail);
            // Beim Wechsel zum anderen Werkzeug ist jenes schon gedrückt, dann geht das Zielen weiter.
            _detail.Unchecked += (s, e) => { if (!PicksPoint) EndPick(); };
            MeasureButton.Unchecked += (s, e) => { if (!PicksPoint) EndPick(); };
            _check.Click += (s, e) => ShowBedPhoto();
            _brightness.ValueChanged += (s, e) => { if (_preview != null) _preview.BackgroundBrightness = e.NewValue / 100; };

            _tools.Children.Add(_photo);
            _tools.Children.Add(_detail);
            _view.Children.Add(_check);
            _view.Children.Add(_brightness);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(_tools);
            row.Children.Add(_view);
            var frame = new Border { Child = row, Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
            frame.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
            frame.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
            Content = frame;
            Visibility = Visibility.Collapsed;
        }

        /// <summary>Verbindet die Leiste mit der App. Einmal beim Start, vor dem ersten Profil.</summary>
        /// <param name="thickness">Eingetragene Materialstärke in mm.</param>
        public void Attach(Window window, GdiRenderControl preview, ConnectionBar connection, Func<MachineProfile> profile, Func<double> thickness)
        {
            (_preview, _connection, _profile, _thickness) = (preview, connection, profile, thickness);
            preview.BackgroundBrightness = _brightness.Value / 100;
            connection.Tools = _calibrate;
            connection.StateChanged += UpdateMachineTools;
            connection.OriginChanged += origin =>
            {
                _bedOrigin = origin;
                if (!IsBusy) ShowBedPhoto();
                ShowLimits();
            };
            preview.EditDown += (s, e) => { if (PicksPoint) ShowPick(e.Position, Detailing); };
            preview.EditDrag += (s, e) => { if (PicksPoint) ShowPick(e.Position, Detailing); };
            preview.EditHover += (s, e) => { if (PicksPoint) ShowPick(e.Position, Detailing); };
            // Die App bekommt denselben Klick und lässt ihn liegen, solange PicksPoint gilt.
            preview.EditUp += async (s, e) => { if (PicksPoint) await PickAt(e.Position); };
            // Tasten kommen je nach Fokus in der Vorschau (WinForms) oder im Fenster an.
            preview.KeyDown += (s, e) => { if (PicksPoint && e.KeyCode == System.Windows.Forms.Keys.Escape) { CancelPick(); e.Handled = true; } };
            window.PreviewKeyDown += (s, e) => { if (PicksPoint && e.Key == System.Windows.Input.Key.Escape) { CancelPick(); e.Handled = true; } };
        }

        /// <summary>„Messen“; die App setzt den Knopf neben das Feld, in das der Messwert kommt.</summary>
        public ToggleButton MeasureButton { get; } = new ToggleButton
        {
            Content = "Messen",
            Padding = new Thickness(8, 5, 8, 5),
            Margin = new Thickness(6, 0, 0, 0),
            Visibility = Visibility.Collapsed,
            ToolTip = "Danach den Messpunkt in der Vorschau anklicken: Der Kopf fährt sofort hin, misst die Materialstärke und trägt sie ein. Esc bricht ab.",
        };

        public event Action<string> StatusChanged;

        /// <summary>Beginn und Ende einer Fahrt, eines Fotos oder eines Starts.</summary>
        public event Action<bool> BusyChanged;

        /// <summary>Gemessene Materialstärke in mm und der Satz dazu für die Statuszeile. Die App trägt sie ein.</summary>
        public event Action<double, string> ThicknessMeasured;

        /// <summary>Ein Werkzeug wartet jetzt auf einen Klick in der Vorschau, oder nicht mehr (<see cref="PicksPoint"/>).</summary>
        public event Action PickChanged;

        /// <summary>Das nächste Anklicken der Vorschau fährt zu dieser Stelle. Die Vorschau muss dann im Zeichenmodus sein.</summary>
        public bool PicksPoint => Measuring || Detailing;

        private bool Measuring => MeasureButton.IsChecked == true;

        private bool Detailing => _detail.IsChecked == true;

        /// <summary>Helligkeit der Fotos in %.</summary>
        public double Brightness
        {
            get => Math.Round(_brightness.Value);
            set => _brightness.Value = Math.Clamp(value, _brightness.Minimum, _brightness.Maximum);
        }

        /// <summary>Foto, Messung oder Laserstart läuft gerade; so lange kein zweiter Auftrag an die Maschine.</summary>
        public bool IsBusy { get; private set; }

        public void SetBusy(bool busy)
        {
            IsBusy = busy;
            _photo.IsEnabled = _calibrate.IsEnabled = MeasureButton.IsEnabled = _detail.IsEnabled = !busy;
            BusyChanged?.Invoke(busy);
            if (!busy) ShowBedPhoto();
        }

        /// <summary>Andere Maschine: Deren Bett zeigen die Fotos nicht.</summary>
        public void Clear()
        {
            _bedImage = null;
            _details.Clear();
            ShowBedPhoto();
        }

        /// <summary>Das gewählte Werkzeug weglegen, ohne zu fahren.</summary>
        public void CancelPick() => MeasureButton.IsChecked = _detail.IsChecked = false;

        private void Pick(ToggleButton other)
        {
            other.IsChecked = false;
            PickChanged?.Invoke();
            _ = PreparePick();
        }

        private void EndPick()
        {
            _preview.SetOverlay(null, null, default);
            ShowLimits();
            if (_pickHint) SetStatus("Bereit.");
            _pickHint = false;
            PickChanged?.Invoke();
        }

        /// <summary>Klick in die Vorschau: Von hier an fährt die Maschine.</summary>
        private async Task PickAt(Point2D point)
        {
            if (_preview.Limits?.Contains(point) == false)
            {
                SetStatus((Detailing ? "Dort ist kein Detailfoto möglich." : "Dort kann der Kopf nicht messen.") + " Bitte eine Stelle innerhalb der orangen Linie wählen.");
                return;
            }
            if (Measuring) await MeasureThickness(point);
            else await TakeDetailPhoto(point);
        }

        private void SetStatus(string text) => StatusChanged?.Invoke(text);

        internal static string Duration(double seconds)
        {
            if (seconds < 60) return "unter 1 min";
            int minutes = (int)Math.Round(seconds / 60);
            return minutes < 60 ? "ca. " + minutes + " min" : "ca. " + minutes / 60 + " h " + (minutes % 60).ToString("00") + " min";
        }

        private BedImage _bedImage;
        // Nahaufnahmen über dem Bettfoto, die neueste liegt oben.
        private readonly List<BedImage> _details = new List<BedImage>();
        private const int MaxDetails = 12;

        private bool HasPhoto => _bedImage != null || _details.Count > 0;

        // Materialstärke, für die das Foto aufgenommen wurde.
        private double _photoThickness;
        private Point2D _bedOrigin;

        /// <summary>Kreuz an der Stelle, in Werkstückkoordinaten; beim Detailfoto auch der Ausschnitt. Rot heißt: geht hier nicht.</summary>
        private void ShowPick(Point2D p, bool detail)
        {
            Polyline Line(double dx, double dy) => new Polyline(new[] { new Point2D(p.X - dx, p.Y - dy), new Point2D(p.X + dx, p.Y + dy) });
            var lines = new List<Polyline> { Line(5, 0), Line(0, 5) };
            bool allowed = _preview.Limits?.Contains(p) != false;
            if (detail && allowed && _detailView != null && _connection.Origin is Point2D o)
                lines.Add(new Polyline(_detailView.Outline(new Point2D(p.X + o.X, p.Y + o.Y), _detailCorrection)
                    .Points.Select(q => new Point2D(q.X - o.X, q.Y - o.Y)).ToList()));
            _preview.SetOverlay(lines, null, allowed ? System.Drawing.Color.FromArgb(0, 220, 130) : System.Drawing.Color.FromArgb(255, 70, 60));
        }

        // Ausschnitt der Detailfotos, vom Gerät gelesen, sobald das Werkzeug gewählt wird.
        private DetailView _detailView;
        private BedCorrection _detailCorrection;

        /// <summary>Zeigt, wo sich mit dem gewählten Werkzeug messen oder fotografieren lässt.</summary>
        private void ShowLimits()
        {
            Bounds2D? area = Measuring ? (_connection.Connection as IThicknessProbe)?.ProbeArea
                : Detailing ? _detailView?.Area : null;
            _preview.Limits = area is Bounds2D a && _connection.Origin is Point2D o ? new Bounds2D(a.MinX - o.X, a.MinY - o.Y, a.MaxX - o.X, a.MaxY - o.Y) : null;
        }

        // Die Statuszeile fordert gerade auf, eine Stelle anzuklicken.
        private bool _pickHint;

        /// <summary>Messen und Fotografieren gibt es nur, solange das Gerät verbunden ist und kein Auftrag läuft.</summary>
        private void UpdateMachineTools()
        {
            MeasureButton.Visibility = _connection.CanOperate && _connection.Connection is IThicknessProbe ? Visibility.Visible : Visibility.Collapsed;
            if (!_connection.CanOperate) CancelPick();
            UpdatePhotoBar();
        }

        /// <summary>Aufnehmen geht nur mit Verbindung, vorhandene Fotos bleiben auch ohne sichtbar.</summary>
        private void UpdatePhotoBar()
        {
            static Visibility Shown(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
            bool camera = _connection.CanOperate && _connection.Connection is IBedCamera;
            _tools.Visibility = Shown(camera);
            _detail.Visibility = Shown(_connection.Connection is IDetailCamera);
            _view.Visibility = Shown(HasPhoto);
            Visibility = Shown(camera || HasPhoto);
        }

        /// <summary>Holt die Grenzen für das eben gewählte Werkzeug und sagt, was zu tun ist.</summary>
        private async Task PreparePick()
        {
            bool detail = Detailing;
            _detailView = null;
            ShowLimits();
            if (_connection.Connection == null)
            {
                SetStatus("Bitte zuerst rechts oben mit dem Snapmaker verbinden.");
                return;
            }
            try
            {
                if (detail && _connection.Connection is IDetailCamera camera)
                {
                    var view = await camera.GetDetailViewAsync();
                    // Die Korrektur gilt nur zur Kalibrierung im Gerät, deshalb hier wie beim Foto prüfen.
                    Corrected(view.Calibration, out var correction);
                    (_detailView, _detailCorrection) = (view, correction);
                }
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is OperationCanceledException || ex is ObjectDisposedException)
            {
                if (Detailing) SetStatus("Detailfoto: " + ex.Message);
                return;
            }
            // Inzwischen kann ein anderes Werkzeug gewählt sein.
            if (!PicksPoint || Detailing != detail) return;
            ShowLimits();
            if (_preview.Limits is Bounds2D limits && !HasPhoto) _preview.ZoomToFit(limits);
            _pickHint = true;
            SetStatus((detail ? "Stelle für das Detailfoto anklicken, der Rahmen zeigt den Ausschnitt. Die Kamera fährt dann sofort dicht darüber."
                : "Messpunkt in der Vorschau anklicken. Der Kopf fährt dann sofort hin.")
                + (_preview.Limits == null ? " Die Grenzen erscheinen, sobald der Nullpunkt gelesen ist." : " Möglich ist alles innerhalb der orangen Linie."));
        }

        /// <summary>Misst die Materialstärke am angeklickten Punkt und trägt sie ein. Ein Klick, eine Messung.</summary>
        private async Task MeasureThickness(Point2D point)
        {
            const string caption = "Dicke messen";
            // Sonst würde jeder weitere Klick wieder fahren.
            CancelPick();
            ShowPick(point, detail: false);
            if (IsBusy) return;
            if (_connection.Connection is not IThicknessProbe probe)
            {
                MessageBox.Show(Window.GetWindow(this), "Bitte zuerst rechts oben mit dem Snapmaker verbinden.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SetBusy(true);
            try
            {
                SetStatus("Fahre zum Messpunkt und messe die Materialstärke …");
                var origin = await _connection.ReadOriginAsync();
                RequireSameOrigin(origin);
                double measured = await probe.MeasureThicknessAsync(new Point2D(point.X + origin.X, point.Y + origin.Y));
                double thickness = Math.Round(measured, 1);
                string at = " bei X " + point.X.ToString("0.0", De) + " Y " + point.Y.ToString("0.0", De);
                if (thickness <= 0)
                    throw new InvalidOperationException("Gemessen wurden" + at + " " + measured.ToString("0.0#", De) + " mm. Das ist keine Materialstärke, der bisherige Wert bleibt.");
                double before = _thickness();
                string result = "Materialstärke" + at + " gemessen und eingetragen: " + thickness.ToString("0.0", De) + " mm (vorher " + before.ToString("0.##", De) + " mm)."
                    + (HasPhoto && Math.Abs(thickness - _photoThickness) > 0.5 ? " Fotos bitte neu aufnehmen, damit sie zur Oberfläche passen." : "");
                ThicknessMeasured?.Invoke(thickness, result);
                SetStatus(result);
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is ArgumentException || ex is InvalidOperationException)
            {
                string message = ex.Message.Split(" (Parameter")[0];
                SetStatus("Dicke messen: " + message);
                MessageBox.Show(Window.GetWindow(this), message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _preview.SetOverlay(null, null, default);
                SetBusy(false);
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
            CancelPick();
            ShowPick(point, detail: true);
            if (IsBusy) return;
            if (_connection.Connection is not IDetailCamera camera || _connection.Info?.WorkArea is not Bounds2D bed)
            {
                MessageBox.Show(Window.GetWindow(this), "Bitte zuerst rechts oben mit dem Snapmaker verbinden.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SetBusy(true);
            try
            {
                SetStatus("Fahre mit der Kamera über die Stelle und nehme das Foto auf …");
                var origin = await _connection.ReadOriginAsync();
                RequireSameOrigin(origin);
                double thickness = _thickness();
                var photo = await camera.TakeDetailPhotoAsync(new Point2D(point.X + origin.X, point.Y + origin.Y), thickness);
                SetStatus("Bereite das Foto auf …");
                var detail = await Task.Run(() => BedImage.Detail(photo.Jpeg, Corrected(photo.Mapping, out _), bed));
                if (!HasPhoto) _photoThickness = thickness;
                _bedOrigin = origin;
                if (_details.Count == MaxDetails) _details.RemoveAt(0);
                _details.Add(detail);
                NamePhotos();
                _check.IsChecked = true;
                SetStatus("Detailfoto liegt unter dem Motiv, passend zur Oberfläche von " + thickness.ToString("0.##", De) + " mm Material. Der Kopf steht noch dicht über der Stelle.");
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is ArgumentException || ex is InvalidOperationException)
            {
                string message = ex.Message.Split(" (Parameter")[0];
                SetStatus("Detailfoto: " + message);
                MessageBox.Show(Window.GetWindow(this), message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _preview.SetOverlay(null, null, default);
                SetBusy(false);
            }
        }

        /// <summary>Die Umrechnung mit der Korrektur aus dem Kalibriergitter, falls es eine passende gibt.</summary>
        private static BedMapping Corrected(BedMapping mapping, out BedCorrection used)
        {
            var correction = BedCorrection.LoadOrNull(BedCorrection.DefaultPath);
            used = correction?.Fits(mapping) == true ? correction : null;
            return used == null ? mapping : mapping.With(used);
        }

        private void NamePhotos() => _check.Content = (_bedImage == null ? "Foto" : "Foto von " + _bedTime.ToString("HH:mm", De))
            + (_details.Count == 0 ? "" : " + " + _details.Count + (_details.Count == 1 ? " Detail" : " Details"));

        private DateTime _bedTime;

        /// <summary>
        /// Legt das Foto unter das Motiv. Es hängt am Bett: Wird der Nullpunkt am Touchscreen versetzt, wandert es mit, sodass
        /// das Motiv immer dort auf dem Foto liegt, wo es gelasert wird.
        /// </summary>
        private void ShowBedPhoto()
        {
            UpdatePhotoBar();
            _preview.SetBackground(null, Bounds2D.Empty);
            if (_check.IsChecked != true) return;
            if (_bedImage != null) _preview.AddBackground(_bedImage.Image, PhotoBounds(_bedImage));
            foreach (var detail in _details) _preview.AddBackground(detail.Image, PhotoBounds(detail));
        }

        private Bounds2D PhotoBounds(BedImage image)
        {
            var a = image.Area;
            return new Bounds2D(a.MinX - _bedOrigin.X, a.MinY - _bedOrigin.Y, a.MaxX - _bedOrigin.X, a.MaxY - _bedOrigin.Y);
        }

        private async void TakePhoto()
        {
            const string caption = "Bettfoto aufnehmen";
            if (IsBusy) return;
            if (_connection.Connection is not IBedCamera camera || _connection.Info?.WorkArea is not Bounds2D bed)
            {
                MessageBox.Show(Window.GetWindow(this), "Bitte zuerst rechts oben mit dem Snapmaker verbinden.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SetBusy(true);
            try
            {
                SetStatus("Fahre zur Aufnahmeposition und nehme das Foto auf …");
                double thickness = _thickness();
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
                MessageBox.Show(Window.GetWindow(this), ex.Message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async Task UsePhoto(byte[] jpeg, BedMapping mapping, Bounds2D bed)
        {
            var image = Task.Run(() => BedImage.From(jpeg, mapping, bed));
            // Die Aufnahme fährt in Maschinenkoordinaten; erst danach meldet das Gerät den Nullpunkt wieder verlässlich.
            var origin = await _connection.ReadOriginAsync();
            (_bedImage, _bedOrigin) = (await image, origin);
            // Das Bett kann inzwischen anders belegt sein.
            _details.Clear();
            _bedTime = DateTime.Now;
            NamePhotos();
            _check.IsChecked = true;
            ShowBedPhoto();
            _preview.ZoomToFit(PhotoBounds(_bedImage));
        }

        /// <summary>
        /// Lasert ein Gitter aus Kreuzen auf Papier, fotografiert es und merkt sich, wie weit die Kamera danebenliegt. Die
        /// Kalibrierung im Gerät bleibt unverändert.
        /// </summary>
        private async void Calibrate()
        {
            const string caption = "Kamera kalibrieren";
            if (IsBusy) return;
            if (_connection.Connection is not IMachineConnection connection || connection is not IBedCamera camera || _connection.Info?.WorkArea is not Bounds2D bed)
            {
                MessageBox.Show(Window.GetWindow(this), "Bitte zuerst rechts oben mit dem Snapmaker verbinden.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var profile = _profile();
            SetBusy(true);
            try
            {
                SetStatus("Prüfe den Snapmaker …");
                var origin = await _connection.ReadOriginAsync();
                var settings = CrossGridSettings.LoadOrDefault(CrossGridSettings.DefaultPath);
                var file = CrossGrid.Build(profile, bed, origin, settings);
                var check = await LaserStart.CheckAsync(connection, file.Statistics, settings.PaperThickness, 0, bed);
                if (check.OutsideBed) throw new InvalidOperationException("Das Gitter läge nicht auf dem Bett. Bitte noch einmal versuchen.");
                var dialog = new CalibrationWindow(settings, CrossGrid.Centers(bed).Count,
                    () => Duration(CrossGrid.Build(profile, bed, origin, settings).Statistics.EstimatedSeconds)) { Owner = Window.GetWindow(this) };
                if (dialog.ShowDialog() != true)
                {
                    SetStatus("Kalibrieren abgebrochen, es wurde nichts bewegt.");
                    return;
                }
                settings.Save(CrossGridSettings.DefaultPath);
                file = CrossGrid.Build(profile, bed, origin, settings);
                await LaserStart.RunAsync(connection, new JobFile("PCBMF_Kamera" + profile.FileExtensionFor(Tool.Laser), file.ToText(), Tool.Laser), settings.PaperThickness, 0, SetStatus);
                SetStatus("Lasere das Kalibriergitter … Pause und Stopp rechts oben");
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
                MessageBox.Show(Window.GetWindow(this), ex.Message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetBusy(false);
            }
        }
    }
}
