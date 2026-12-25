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
    /// Photos of the bed below the preview, for both apps: take, show and darken bed photo and detail photo, plus
    /// "Measure" for the material thickness and "Calibrate camera". The preview must draw in work coordinates.
    /// </summary>
    public sealed class BedPhotoBar : UserControl
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private readonly Button _photo = new Button { Padding = new Thickness(8, 5, 8, 5), Content = ConnectionBar.Label(Icons.Camera, "Bed photo") };
        private readonly ToggleButton _detail = new ToggleButton { Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(8, 0, 0, 0), Content = ConnectionBar.Label(Icons.Magnifier, "Detail photo") };
        private readonly Button _calibrate = new Button { Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 10, 0, 0), Content = "Calibrate camera …" };
        private readonly CheckBox _check = new CheckBox { Content = "Photo", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Show photos in the preview" };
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
            _photo.ToolTip = "Photographs the bed and places the image to scale in the preview, matching the surface of the material (material thickness on the right). The head immediately moves up over the bed for this, the laser stays off.";
            _detail.ToolTip = "Then click the point in the preview: the camera immediately moves close above it (about 9 cm above the material, leave nothing tall on the bed) and places a finer image of about 13 × 17 cm over the bed photo. The laser stays off. Esc cancels.";
            _calibrate.ToolTip = "Lasers a grid on paper and uses it to measure how accurately the bed photo is placed. You are asked before it starts. The calibration in the device stays unchanged.";
            _brightness.ToolTip = "Brightness of the photos: darker if toolpaths are hard to see on bright material";
            void Name(DependencyObject e, string name) => System.Windows.Automation.AutomationProperties.SetName(e, name);
            Name(_photo, "Take bed photo");
            Name(_detail, "Detail photo");
            Name(MeasureButton, "Measure thickness");
            Name(_brightness, "Brightness of the photos");

            _photo.Click += (s, e) => TakePhoto();
            _calibrate.Click += (s, e) => Calibrate();
            _detail.Checked += (s, e) => Pick(MeasureButton);
            MeasureButton.Checked += (s, e) => Pick(_detail);
            // When switching to the other tool, that one is already pressed, so aiming continues.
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

        /// <summary>Connects the bar to the app. Once at start-up, before the first profile.</summary>
        /// <param name="thickness">Entered material thickness in mm.</param>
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
            // The app receives the same click and ignores it while PicksPoint applies.
            preview.EditUp += async (s, e) => { if (PicksPoint) await PickAt(e.Position); };
            // Depending on the focus, keys arrive in the preview (WinForms) or in the window.
            preview.KeyDown += (s, e) => { if (PicksPoint && e.KeyCode == System.Windows.Forms.Keys.Escape) { CancelPick(); e.Handled = true; } };
            window.PreviewKeyDown += (s, e) => { if (PicksPoint && e.Key == System.Windows.Input.Key.Escape) { CancelPick(); e.Handled = true; } };
        }

        /// <summary>"Measure"; the app places the button next to the field that receives the measured value.</summary>
        public ToggleButton MeasureButton { get; } = new ToggleButton
        {
            Content = "Measure",
            Padding = new Thickness(8, 5, 8, 5),
            Margin = new Thickness(6, 0, 0, 0),
            Visibility = Visibility.Collapsed,
            ToolTip = "Then click the measuring point in the preview: the head immediately moves there, measures the material thickness and enters it. Esc cancels.",
        };

        public event Action<string> StatusChanged;

        /// <summary>Beginning and end of a move, a photo or a start.</summary>
        public event Action<bool> BusyChanged;

        /// <summary>Measured material thickness in mm and the sentence for the status bar. The app enters it.</summary>
        public event Action<double, string> ThicknessMeasured;

        /// <summary>A tool is now waiting for a click in the preview, or no longer (<see cref="PicksPoint"/>).</summary>
        public event Action PickChanged;

        /// <summary>The next click in the preview moves to this point. The preview must then be in drawing mode.</summary>
        public bool PicksPoint => Measuring || Detailing;

        private bool Measuring => MeasureButton.IsChecked == true;

        private bool Detailing => _detail.IsChecked == true;

        /// <summary>Brightness of the photos in %.</summary>
        public double Brightness
        {
            get => Math.Round(_brightness.Value);
            set => _brightness.Value = Math.Clamp(value, _brightness.Minimum, _brightness.Maximum);
        }

        /// <summary>A photo, measurement or laser start is running; no second job to the machine until it is done.</summary>
        public bool IsBusy { get; private set; }

        public void SetBusy(bool busy)
        {
            IsBusy = busy;
            _photo.IsEnabled = _calibrate.IsEnabled = MeasureButton.IsEnabled = _detail.IsEnabled = !busy;
            BusyChanged?.Invoke(busy);
            if (!busy) ShowBedPhoto();
        }

        /// <summary>Different machine: the photos do not show its bed.</summary>
        public void Clear()
        {
            _bedImage = null;
            _details.Clear();
            ShowBedPhoto();
        }

        /// <summary>Put the selected tool away without moving.</summary>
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
            if (_pickHint) SetStatus("Ready.");
            _pickHint = false;
            PickChanged?.Invoke();
        }

        /// <summary>Click in the preview: from here on the machine moves.</summary>
        private async Task PickAt(Point2D point)
        {
            if (_preview.Limits?.Contains(point) == false)
            {
                SetStatus((Detailing ? "A detail photo is not possible there." : "The head cannot measure there.") + " Please choose a point inside the orange line.");
                return;
            }
            if (Measuring) await MeasureThickness(point);
            else await TakeDetailPhoto(point);
        }

        private void SetStatus(string text) => StatusChanged?.Invoke(text);

        internal static string Duration(double seconds)
        {
            if (seconds < 60) return "under 1 min";
            int minutes = (int)Math.Round(seconds / 60);
            return minutes < 60 ? "approx. " + minutes + " min" : "approx. " + minutes / 60 + " h " + (minutes % 60).ToString("00") + " min";
        }

        private BedImage _bedImage;
        // Close-ups above the bed photo, the latest on top.
        private readonly List<BedImage> _details = new List<BedImage>();
        private const int MaxDetails = 12;

        private bool HasPhoto => _bedImage != null || _details.Count > 0;

        // Material thickness for which the photo was taken.
        private double _photoThickness;
        private Point2D _bedOrigin;

        /// <summary>Cross at the point, in work coordinates; for the detail photo also the field of view. Red means: not possible here.</summary>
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

        // Field of view of the detail photos, read from the device as soon as the tool is selected.
        private DetailView _detailView;
        private BedCorrection _detailCorrection;

        /// <summary>Shows where the selected tool can measure or take photos.</summary>
        private void ShowLimits()
        {
            Bounds2D? area = Measuring ? (_connection.Connection as IThicknessProbe)?.ProbeArea
                : Detailing ? _detailView?.Area : null;
            _preview.Limits = area is Bounds2D a && _connection.Origin is Point2D o ? new Bounds2D(a.MinX - o.X, a.MinY - o.Y, a.MaxX - o.X, a.MaxY - o.Y) : null;
        }

        // The status bar is currently asking for a click on a point.
        private bool _pickHint;

        /// <summary>Measuring and taking photos are only available while the device is connected and no job is running.</summary>
        private void UpdateMachineTools()
        {
            MeasureButton.Visibility = _connection.CanOperate && _connection.Connection is IThicknessProbe ? Visibility.Visible : Visibility.Collapsed;
            if (!_connection.CanOperate) CancelPick();
            UpdatePhotoBar();
        }

        /// <summary>Taking photos needs a connection, existing photos stay visible without one.</summary>
        private void UpdatePhotoBar()
        {
            static Visibility Shown(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
            bool camera = _connection.CanOperate && _connection.Connection is IBedCamera;
            _tools.Visibility = Shown(camera);
            _detail.Visibility = Shown(_connection.Connection is IDetailCamera);
            _view.Visibility = Shown(HasPhoto);
            Visibility = Shown(camera || HasPhoto);
        }

        /// <summary>Fetches the limits for the tool just selected and says what to do.</summary>
        private async Task PreparePick()
        {
            bool detail = Detailing;
            _detailView = null;
            ShowLimits();
            if (_connection.Connection == null)
            {
                SetStatus("Please connect to the Snapmaker at the top right first.");
                return;
            }
            try
            {
                if (detail && _connection.Connection is IDetailCamera camera)
                {
                    var view = await camera.GetDetailViewAsync();
                    // The correction only applies to the calibration in the device, so check it here as for the photo.
                    Corrected(view.Calibration, out var correction);
                    (_detailView, _detailCorrection) = (view, correction);
                }
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is OperationCanceledException || ex is ObjectDisposedException)
            {
                if (Detailing) SetStatus("Detail photo: " + ex.Message);
                return;
            }
            // Another tool may have been selected in the meantime.
            if (!PicksPoint || Detailing != detail) return;
            ShowLimits();
            if (_preview.Limits is Bounds2D limits && !HasPhoto) _preview.ZoomToFit(limits);
            _pickHint = true;
            SetStatus((detail ? "Click the point for the detail photo; the frame shows the field of view. The camera then immediately moves close above it."
                : "Click the measuring point in the preview. The head then immediately moves there.")
                + (_preview.Limits == null ? " The limits appear as soon as the origin has been read." : " Anything inside the orange line is possible."));
        }

        /// <summary>Measures the material thickness at the clicked point and enters it. One click, one measurement.</summary>
        private async Task MeasureThickness(Point2D point)
        {
            const string caption = "Measure thickness";
            // Otherwise every further click would move the machine again.
            CancelPick();
            ShowPick(point, detail: false);
            if (IsBusy) return;
            if (_connection.Connection is not IThicknessProbe probe)
            {
                MessageBox.Show(Window.GetWindow(this), "Please connect to the Snapmaker at the top right first.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SetBusy(true);
            try
            {
                SetStatus("Moving to the measuring point and measuring the material thickness …");
                var origin = await _connection.ReadOriginAsync();
                RequireSameOrigin(origin);
                double measured = await probe.MeasureThicknessAsync(new Point2D(point.X + origin.X, point.Y + origin.Y));
                double thickness = Math.Round(measured, 1);
                string at = " at X " + point.X.ToString("0.0", Inv) + " Y " + point.Y.ToString("0.0", Inv);
                if (thickness <= 0)
                    throw new InvalidOperationException("Measured" + at + " " + measured.ToString("0.0#", Inv) + " mm. That is not a material thickness, the previous value stays.");
                double before = _thickness();
                string result = "Material thickness" + at + " measured and entered: " + thickness.ToString("0.0", Inv) + " mm (previously " + before.ToString("0.##", Inv) + " mm)."
                    + (HasPhoto && Math.Abs(thickness - _photoThickness) > 0.5 ? " Please take the photos again so that they match the surface." : "");
                ThicknessMeasured?.Invoke(thickness, result);
                SetStatus(result);
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is ArgumentException || ex is InvalidOperationException)
            {
                string message = ex.Message.Split(" (Parameter")[0];
                SetStatus("Measure thickness: " + message);
                MessageBox.Show(Window.GetWindow(this), message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _preview.SetOverlay(null, null, default);
                SetBusy(false);
            }
        }

        /// <summary>If the origin has moved since the click, the point on the photo would be a different one.</summary>
        private void RequireSameOrigin(Point2D origin)
        {
            if (!HasPhoto || Math.Abs(origin.X - _bedOrigin.X) <= 0.1 && Math.Abs(origin.Y - _bedOrigin.Y) <= 0.1) return;
            _bedOrigin = origin;
            throw new InvalidOperationException("The origin has just been moved and the photo has followed. Please click the point again.");
        }

        /// <summary>Close-up of the clicked point. One click, one photo.</summary>
        private async Task TakeDetailPhoto(Point2D point)
        {
            const string caption = "Detail photo";
            // Otherwise every further click would move the machine again.
            CancelPick();
            ShowPick(point, detail: true);
            if (IsBusy) return;
            if (_connection.Connection is not IDetailCamera camera || _connection.Info?.WorkArea is not Bounds2D bed)
            {
                MessageBox.Show(Window.GetWindow(this), "Please connect to the Snapmaker at the top right first.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SetBusy(true);
            try
            {
                SetStatus("Moving the camera above the point and taking the photo …");
                var origin = await _connection.ReadOriginAsync();
                RequireSameOrigin(origin);
                double thickness = _thickness();
                var photo = await camera.TakeDetailPhotoAsync(new Point2D(point.X + origin.X, point.Y + origin.Y), thickness);
                SetStatus("Enhancing the photo …");
                var detail = await Task.Run(() => BedImage.Detail(photo.Jpeg, Corrected(photo.Mapping, out _), bed));
                if (!HasPhoto) _photoThickness = thickness;
                _bedOrigin = origin;
                if (_details.Count == MaxDetails) _details.RemoveAt(0);
                _details.Add(detail);
                NamePhotos();
                _check.IsChecked = true;
                SetStatus("The detail photo lies below the artwork, matching the surface of " + thickness.ToString("0.##", Inv) + " mm material. The head is still close above the point.");
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is ArgumentException || ex is InvalidOperationException)
            {
                string message = ex.Message.Split(" (Parameter")[0];
                SetStatus("Detail photo: " + message);
                MessageBox.Show(Window.GetWindow(this), message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _preview.SetOverlay(null, null, default);
                SetBusy(false);
            }
        }

        /// <summary>The mapping with the correction from the calibration grid, if there is a matching one.</summary>
        private static BedMapping Corrected(BedMapping mapping, out BedCorrection used)
        {
            var correction = BedCorrection.LoadOrNull(BedCorrection.DefaultPath);
            used = correction?.Fits(mapping) == true ? correction : null;
            return used == null ? mapping : mapping.With(used);
        }

        private void NamePhotos() => _check.Content = (_bedImage == null ? "Photo" : "Photo from " + _bedTime.ToString("HH:mm", Inv))
            + (_details.Count == 0 ? "" : " + " + _details.Count + (_details.Count == 1 ? " detail" : " details"));

        private DateTime _bedTime;

        /// <summary>
        /// Places the photo below the artwork. It is tied to the bed: if the origin is moved on the touchscreen, it moves along, so that
        /// the artwork always lies on the photo where it will be lasered.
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
            const string caption = "Take bed photo";
            if (IsBusy) return;
            if (_connection.Connection is not IBedCamera camera || _connection.Info?.WorkArea is not Bounds2D bed)
            {
                MessageBox.Show(Window.GetWindow(this), "Please connect to the Snapmaker at the top right first.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SetBusy(true);
            try
            {
                SetStatus("Moving to the photo position and taking the photo …");
                double thickness = _thickness();
                var photo = await camera.TakePhotoAsync(thickness);
                SetStatus("Rectifying the photo and reading the origin …");
                var mapping = Corrected(photo.Mapping, out var correction);
                await UsePhoto(photo.Jpeg, mapping, bed);
                _photoThickness = thickness;
                SetStatus("The bed photo lies below the artwork, matching the surface of " + thickness.ToString("0.##", Inv) + " mm material. "
                    + (correction != null ? "Accuracy there about " + correction.MeanError.ToString("0.0", Inv) + " mm."
                    : (!File.Exists(BedCorrection.DefaultPath) ? "" : "The laser has been recalibrated, the correction no longer fits. ") + "Towards the edge it can be off by about 2 mm; “Calibrate camera …” makes it more accurate."));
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
            // Taking the photo moves in machine coordinates; only afterwards does the device report the origin reliably again.
            var origin = await _connection.ReadOriginAsync();
            (_bedImage, _bedOrigin) = (await image, origin);
            // What lies on the bed may have changed in the meantime.
            _details.Clear();
            _bedTime = DateTime.Now;
            NamePhotos();
            _check.IsChecked = true;
            ShowBedPhoto();
            _preview.ZoomToFit(PhotoBounds(_bedImage));
        }

        /// <summary>
        /// Lasers a grid of crosses on paper, photographs it and remembers how far off the camera is. The
        /// calibration in the device stays unchanged.
        /// </summary>
        private async void Calibrate()
        {
            const string caption = "Calibrate camera";
            if (IsBusy) return;
            if (_connection.Connection is not IMachineConnection connection || connection is not IBedCamera camera || _connection.Info?.WorkArea is not Bounds2D bed)
            {
                MessageBox.Show(Window.GetWindow(this), "Please connect to the Snapmaker at the top right first.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var profile = _profile();
            SetBusy(true);
            try
            {
                SetStatus("Checking the Snapmaker …");
                var origin = await _connection.ReadOriginAsync();
                var settings = CrossGridSettings.LoadOrDefault(CrossGridSettings.DefaultPath);
                var file = CrossGrid.Build(profile, bed, origin, settings);
                var check = await LaserStart.CheckAsync(connection, file.Statistics, settings.PaperThickness, 0, bed);
                if (check.OutsideBed) throw new InvalidOperationException("The grid would not lie on the bed. Please try again.");
                var dialog = new CalibrationWindow(settings, CrossGrid.Centers(bed).Count,
                    () => Duration(CrossGrid.Build(profile, bed, origin, settings).Statistics.EstimatedSeconds)) { Owner = Window.GetWindow(this) };
                if (dialog.ShowDialog() != true)
                {
                    SetStatus("Calibration cancelled, nothing was moved.");
                    return;
                }
                settings.Save(CrossGridSettings.DefaultPath);
                file = CrossGrid.Build(profile, bed, origin, settings);
                await LaserStart.RunAsync(connection, new JobFile("PCBMF_Camera" + profile.FileExtensionFor(Tool.Laser), file.ToText(), Tool.Laser), settings.PaperThickness, 0, SetStatus);
                SetStatus("Lasering the calibration grid … Pause and stop at the top right");
                if (!await LaserStart.WaitUntilDoneAsync(connection))
                    throw new InvalidOperationException("The grid was not lasered to the end. The previous correction stays.");
                SetStatus("Taking the photo …");
                var photo = await camera.TakePhotoAsync();
                SetStatus("Measuring the crosses …");
                var correction = await Task.Run(() =>
                {
                    var (pixels, width, height) = BedImage.Decode(photo.Jpeg);
                    return BedCorrection.Fit(CrossGrid.Find(pixels, width, height, photo.Mapping, bed), photo.Mapping);
                });
                correction.Save(BedCorrection.DefaultPath);
                await UsePhoto(photo.Jpeg, photo.Mapping.With(correction), bed);
                _photoThickness = settings.PaperThickness;
                SetStatus("Camera calibrated: " + correction.Crosses + " crosses, accuracy about " + correction.MeanError.ToString("0.0#", Inv) + " mm.");
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is ArgumentException || ex is InvalidOperationException
                || ex is IOException || ex is UnauthorizedAccessException)
            {
                SetStatus("Calibrate camera: " + ex.Message);
                MessageBox.Show(Window.GetWindow(this), ex.Message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetBusy(false);
            }
        }
    }
}
