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
    /// Bearbeitet ein <see cref="MachineProfile"/>. Die Felder entstehen aus den Eigenschaften des Profils
    /// mit ihren Attributen Category, DisplayName und Description.
    /// </summary>
    public sealed class MachineProfileWindow : Window
    {
        private static readonly PropertyInfo[] EditableProperties = typeof(MachineProfile)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite && p.GetCustomAttribute<DisplayNameAttribute>() != null)
            .ToArray();

        private readonly Dictionary<PropertyInfo, Func<object>> _readers = new Dictionary<PropertyInfo, Func<object>>();
        private readonly Dictionary<PropertyInfo, Action<object>> _writers = new Dictionary<PropertyInfo, Action<object>>();

        public MachineProfileWindow(MachineProfile profile)
        {
            Title = "Maschine";
            Width = 720;
            Height = 760;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Content = BuildLayout();
            Show(profile);
        }

        /// <summary>Das bearbeitete Profil, nach einem Klick auf OK.</summary>
        public MachineProfile Result { get; private set; }

        private UIElement BuildLayout()
        {
            var form = new StackPanel { Margin = new Thickness(12) };
            foreach (var group in EditableProperties.GroupBy(p => p.GetCustomAttribute<CategoryAttribute>()?.Category ?? "Allgemein"))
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
            buttons.Children.Add(MakeButton("Laden …", (s, e) => LoadFromFile()));
            buttons.Children.Add(MakeButton("Speichern unter …", (s, e) => SaveToFile()));
            // Vorlage wählen: Alle Felder werden mit den Werten der Vorlage gefüllt, auch der Name.
            var templates = new ComboBox
            {
                Margin = new Thickness(6, 0, 0, 0),
                MinWidth = 230,
                ItemsSource = new[] { "Vorlage laden …" }.Concat(MachineProfile.Templates.Select(t => t.Name)).ToList(),
                SelectedIndex = 0,
                ToolTip = "Füllt alle Felder mit den Werten der Vorlage. Erst mit OK wird gespeichert.",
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
            var cancel = MakeButton("Abbrechen", (s, e) => DialogResult = false);
            cancel.IsCancel = true;
            buttons.Children.Add(cancel);

            var root = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            root.Children.Add(new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            return root;
        }

        /// <summary>
        /// „Im Netz suchen …“: findet OctoPrint und sm2uploader per Zeroconf und trägt die gewählte Adresse ein.
        /// Bei sm2uploader wird der Schlüssel geleert, denn er liest ihn als Schalter für seine 3D-Nachbearbeitung.
        /// </summary>
        private UIElement BuildOctoPrintSearch()
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(200, 4, 0, 4) };
            var button = new Button { Content = "Im Netz suchen …", Padding = new Thickness(10, 3, 10, 3) };
            var info = new TextBlock { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap };
            panel.Children.Add(button);
            panel.Children.Add(info);
            button.Click += async (s, e) =>
            {
                button.IsEnabled = false;
                info.Text = "Suche OctoPrint im Netz …";
                IReadOnlyList<OctoPrintService> found;
                try
                {
                    found = await OctoPrintDiscovery.FindAsync(TimeSpan.FromSeconds(3));
                }
                catch (Exception ex) when (ex is System.Net.Sockets.SocketException || ex is System.Net.NetworkInformation.NetworkInformationException)
                {
                    info.Text = "Suche nicht möglich: " + ex.Message;
                    button.IsEnabled = true;
                    return;
                }
                button.IsEnabled = true;
                if (found.Count == 0)
                {
                    info.Text = "Nichts gefunden. OctoPrint (Discovery-Plugin) oder sm2uploader muss sich im selben Netz per Zeroconf melden; sonst Adresse von Hand eintragen.";
                    return;
                }
                info.Text = found.Count == 1 ? "1 gefunden." : found.Count + " gefunden.";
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
                info.Text = "Eingetragen: " + service.Url + ". sm2uploader braucht keinen Schlüssel.";
            }
            else
            {
                info.Text = "Eingetragen: " + service.Url + ". Den API-Schlüssel in OctoPrint unter Einstellungen → Anwendungsschlüssel erzeugen und oben eintragen.";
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
                // Zwei Zeilen Mindesthöhe, längere Inhalte wie der Dateikopf scrollen innerhalb des Feldes.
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
                x.Text = p.X.ToString(CultureInfo.CurrentCulture);
                y.Text = p.Y.ToString(CultureInfo.CurrentCulture);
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
            double d => d.ToString(CultureInfo.CurrentCulture),
            IFormattable f => f.ToString(null, CultureInfo.CurrentCulture),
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
            throw new NotSupportedException("Typ " + type.Name + " wird im Dialog nicht unterstützt.");
        }

        private static int ParseInt(string text, PropertyInfo property)
        {
            if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out int value)) return value;
            throw new FormatException(Label(property) + ": \"" + text + "\" ist keine ganze Zahl.");
        }

        private static double ParseDouble(string text, PropertyInfo property)
        {
            string t = text.Trim();
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.CurrentCulture, out double value)) return value;
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return value;
            throw new FormatException(Label(property) + ": \"" + text + "\" ist keine Zahl.");
        }

        private static string Label(PropertyInfo property) =>
            property.GetCustomAttribute<DisplayNameAttribute>().DisplayName;

        private void Show(MachineProfile profile)
        {
            foreach (var property in EditableProperties)
                _writers[property](property.GetValue(profile));
        }

        /// <summary>Liest alle Felder in ein neues Profil. Wirft eine FormatException bei ungültigen Eingaben.</summary>
        private MachineProfile ReadProfile()
        {
            // Kopie über JSON, damit auch nicht angezeigte Eigenschaften erhalten bleiben.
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
                MessageBox.Show(this, ex.Message, "Ungültige Eingabe", MessageBoxButton.OK, MessageBoxImage.Warning);
                profile = null;
                return false;
            }
        }

        private void Accept()
        {
            if (!TryReadProfile(out var profile)) return;
            Result = profile;
            DialogResult = true;
        }

        private void LoadFromFile()
        {
            var dialog = new OpenFileDialog { Filter = "Maschinenprofil (*.json)|*.json|Alle Dateien|*.*" };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                Show(MachineProfileStore.Load(dialog.FileName));
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "Das Profil konnte nicht geladen werden:\n" + ex.Message, "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SaveToFile()
        {
            if (!TryReadProfile(out var profile)) return;
            var dialog = new SaveFileDialog { Filter = "Maschinenprofil (*.json)|*.json", FileName = profile.Name + ".json" };
            if (dialog.ShowDialog(this) != true) return;
            try
            {
                MachineProfileStore.Save(profile, dialog.FileName);
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "Das Profil konnte nicht gespeichert werden:\n" + ex.Message, "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
