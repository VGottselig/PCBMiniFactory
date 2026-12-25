using Microsoft.Win32;
using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Edits a <see cref="MachineProfile"/>. The fields are created from the properties of the profile
    /// with their attributes Category, DisplayName and Description.
    /// </summary>
    public sealed class MachineProfileWindow : Window
    {
        private static readonly PropertyInfo[] EditableProperties = typeof(MachineProfile)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite && p.GetCustomAttribute<DisplayNameAttribute>() != null)
            .ToArray();

        private readonly Dictionary<PropertyInfo, Func<object>> _readers = new Dictionary<PropertyInfo, Func<object>>();
        private readonly Dictionary<PropertyInfo, Action<object>> _writers = new Dictionary<PropertyInfo, Action<object>>();

        /// <summary>Has no field. Kept so that the access is not lost if only the address of the printer changes.</summary>
        private string _snapmakerToken;

        public MachineProfileWindow(MachineProfile profile)
        {
            _snapmakerToken = SnapmakerTokens.Default.For(profile) ?? "";
            Title = "Machine";
            Width = 720;
            Height = 760;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Content = BuildLayout();
            Show(profile);
        }

        /// <summary>The edited profile, after a click on OK.</summary>
        public MachineProfile Result { get; private set; }

        private UIElement BuildLayout()
        {
            var form = new StackPanel { Margin = new Thickness(12) };
            foreach (var group in EditableProperties.GroupBy(p => p.GetCustomAttribute<CategoryAttribute>()?.Category ?? "General"))
            {
                form.Children.Add(new TextBlock
                {
                    Text = group.Key,
                    FontWeight = FontWeights.Bold,
                    FontSize = 14,
                    Margin = new Thickness(0, 12, 0, 4),
                });
                foreach (var property in group)
                    form.Children.Add(BuildRow(property));
                if (group.Key == "OctoPrint") form.Children.Add(BuildOctoPrintSearch());
            }

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12) };
            buttons.Children.Add(MakeButton("Load …", (s, e) => LoadFromFile()));
            buttons.Children.Add(MakeButton("Save as …", (s, e) => SaveToFile()));
            // Choose a template: all fields are filled with the values of the template, including the name.
            var templates = new ComboBox
            {
                Margin = new Thickness(6, 0, 0, 0),
                MinWidth = 230,
                ItemsSource = new[] { "Load template …" }.Concat(MachineProfile.Templates.Select(t => t.Name)).ToList(),
                SelectedIndex = 0,
                ToolTip = "Fills all fields with the values of the template. Nothing is saved until OK.",
            };
            templates.SelectionChanged += (s, e) =>
            {
                if (templates.SelectedIndex <= 0) return;
                Show(MachineProfile.Templates[templates.SelectedIndex - 1]);
                templates.SelectedIndex = 0;
            };
            buttons.Children.Add(templates);
            var ok = MakeButton("OK", (s, e) => Accept());
            ok.IsDefault = true;
            buttons.Children.Add(ok);
            var cancel = MakeButton("Cancel", (s, e) => DialogResult = false);
            cancel.IsCancel = true;
            buttons.Children.Add(cancel);

            var root = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            root.Children.Add(new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            return root;
        }

        /// <summary>
        /// "Search network …": finds OctoPrint and sm2uploader via Zeroconf and enters the chosen address.
        /// For sm2uploader the key is cleared, because it reads it as a switch for its 3D post-processing.
        /// </summary>
        private UIElement BuildOctoPrintSearch()
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(200, 4, 0, 4) };
            var button = new Button { Content = "Search network …", Padding = new Thickness(10, 3, 10, 3) };
            var info = new TextBlock { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap };
            panel.Children.Add(button);
            panel.Children.Add(info);
            button.Click += async (s, e) =>
            {
                button.IsEnabled = false;
                info.Text = "Looking for OctoPrint on the network …";
                IReadOnlyList<OctoPrintService> found;
                try
                {
                    found = await OctoPrintDiscovery.FindAsync(TimeSpan.FromSeconds(3));
                }
                catch (Exception ex) when (ex is System.Net.Sockets.SocketException || ex is System.Net.NetworkInformation.NetworkInformationException)
                {
                    info.Text = "Search not possible: " + ex.Message;
                    button.IsEnabled = true;
                    return;
                }
                button.IsEnabled = true;
                if (found.Count == 0)
                {
                    info.Text = "Nothing found. OctoPrint (Discovery plugin) or sm2uploader has to announce itself via Zeroconf on the same network; otherwise enter the address by hand.";
                    return;
                }
                info.Text = found.Count == 1 ? "1 found." : found.Count + " found.";
                var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                foreach (var service in found)
                {
                    var item = new MenuItem { Header = (service.IsSm2uploader ? "sm2uploader · " : "OctoPrint · ") + service.Name + " – " + service.Url };
                    item.Click += (s2, e2) => Choose(service, info);
                    menu.Items.Add(item);
                }
                menu.IsOpen = true;
            };
            return panel;
        }

        private void Choose(OctoPrintService service, TextBlock info)
        {
            var url = EditableProperties.First(p => p.Name == nameof(MachineProfile.OctoPrintUrl));
            var key = EditableProperties.First(p => p.Name == nameof(MachineProfile.OctoPrintApiKey));
            _writers[url](service.Url);
            if (service.IsSm2uploader)
            {
                _writers[key]("");
                info.Text = "Entered: " + service.Url + ". sm2uploader needs no key.";
            }
            else
            {
                info.Text = "Entered: " + service.Url + ". Create the API key in OctoPrint under Settings → Application Keys and enter it above.";
            }
        }

        private static Button MakeButton(string text, RoutedEventHandler click)
        {
            var button = new Button { Content = text, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3) };
            button.Click += click;
            return button;
        }

        private UIElement BuildRow(PropertyInfo property)
        {
            string label = property.GetCustomAttribute<DisplayNameAttribute>().DisplayName;
            string description = property.GetCustomAttribute<DescriptionAttribute>()?.Description;

            var grid = new Grid { Margin = new Thickness(0, 2, 0, 2), ToolTip = description };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var caption = new StackPanel();
            caption.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            if (description != null)
                caption.Children.Add(new TextBlock { Text = description, FontSize = 10, Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) });
            grid.Children.Add(caption);

            UIElement editor = property.PropertyType == typeof(Point2D) ? BuildPointEditor(property)
                : property.PropertyType == typeof(bool) ? BuildCheckEditor(property)
                : BuildTextEditor(property);
            Grid.SetColumn(editor, 1);
            grid.Children.Add(editor);
            return grid;
        }

        private UIElement BuildTextEditor(PropertyInfo property)
        {
            bool multiline = property.Name.EndsWith("Commands", StringComparison.Ordinal)
                || property.Name.EndsWith("Header", StringComparison.Ordinal);
            var box = new TextBox
            {
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                AcceptsReturn = multiline,
                TextWrapping = TextWrapping.NoWrap,
                VerticalAlignment = VerticalAlignment.Top,
            };
            if (multiline)
            {
                // Two lines minimum height, longer content such as the file header scrolls inside the field.
                box.MinHeight = 40;
                box.MaxHeight = 110;
                box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                box.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            }
            _writers[property] = value => box.Text = FormatValue(value);
            _readers[property] = () => ParseValue(property, box.Text);
            return box;
        }

        private UIElement BuildCheckEditor(PropertyInfo property)
        {
            var check = new CheckBox { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
            _writers[property] = value => check.IsChecked = (bool)value;
            _readers[property] = () => check.IsChecked == true;
            return check;
        }

        private UIElement BuildPointEditor(PropertyInfo property)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
            var x = new TextBox { Width = 90, VerticalAlignment = VerticalAlignment.Center };
            var y = new TextBox { Width = 90, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(new TextBlock { Text = "X ", VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(x);
            panel.Children.Add(new TextBlock { Text = "  Y ", VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(y);
            _writers[property] = value =>
            {
                var p = (Point2D)value;
                x.Text = p.X.ToString(CultureInfo.InvariantCulture);
                y.Text = p.Y.ToString(CultureInfo.InvariantCulture);
            };
            _readers[property] = () => new Point2D(
                ParseDouble(x.Text, property),
                ParseDouble(y.Text, property));
            return panel;
        }

        private static string FormatValue(object value) => value switch
        {
            null => "",
            string s => s.Replace("\n", Environment.NewLine),
            double d => d.ToString(CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString(),
        };

        private static object ParseValue(PropertyInfo property, string text)
        {
            Type type = property.PropertyType;
            if (type == typeof(string))
                return text.Replace("\r\n", "\n").Replace("\r", "\n");
            if (type == typeof(int?))
                return string.IsNullOrWhiteSpace(text) ? null : (object)ParseInt(text, property);
            if (type == typeof(int))
                return ParseInt(text, property);
            if (type == typeof(double))
                return ParseDouble(text, property);
            if (type == typeof(double?))
                return string.IsNullOrWhiteSpace(text) ? null : (object)ParseDouble(text, property);
            throw new NotSupportedException("Type " + type.Name + " is not supported in the dialog.");
        }

        private static int ParseInt(string text, PropertyInfo property)
        {
            if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)) return value;
            throw new FormatException(Label(property) + ": \"" + text + "\" is not a whole number.");
        }

        private static double ParseDouble(string text, PropertyInfo property)
        {
            string t = text.Trim();
            if (double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) return value;
            throw new FormatException(Label(property) + ": \"" + text + "\" is not a number.");
        }

        private static string Label(PropertyInfo property) =>
            property.GetCustomAttribute<DisplayNameAttribute>().DisplayName;

        private void Show(MachineProfile profile)
        {
            foreach (var property in EditableProperties)
                _writers[property](property.GetValue(profile));
        }

        /// <summary>Reads all fields into a new profile. Throws a FormatException for invalid input.</summary>
        private MachineProfile ReadProfile()
        {
            // Copy via JSON so that properties not shown are kept as well.
            var profile = MachineProfileStore.FromJson(MachineProfileStore.ToJson(MachineProfile.Default));
            foreach (var property in EditableProperties)
                property.SetValue(profile, _readers[property]());
            return profile;
        }

        private bool TryReadProfile(out MachineProfile profile)
        {
            try
            {
                profile = ReadProfile();
                return true;
            }
            catch (FormatException ex)
            {
                MessageBox.Show(this, ex.Message, "Invalid input", MessageBoxButton.OK, MessageBoxImage.Warning);
                profile = null;
                return false;
            }
        }

        private void Accept()
        {
            if (!TryReadProfile(out var profile)) return;
            Result = profile with { SnapmakerToken = _snapmakerToken };
            DialogResult = true;
        }

        private void LoadFromFile()
        {
            var dialog = new OpenFileDialog { Filter = "Machine profile (*.json)|*.json|All files|*.*" };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                var loaded = MachineProfileStore.Load(dialog.FileName);
                Show(loaded);
                if (!string.IsNullOrWhiteSpace(loaded.SnapmakerToken)) _snapmakerToken = loaded.SnapmakerToken;
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "The profile could not be loaded:\n" + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SaveToFile()
        {
            if (!TryReadProfile(out var profile)) return;
            var dialog = new SaveFileDialog { Filter = "Machine profile (*.json)|*.json", FileName = profile.Name + ".json" };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                MachineProfileStore.Save(profile, dialog.FileName);
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "The profile could not be saved:\n" + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
