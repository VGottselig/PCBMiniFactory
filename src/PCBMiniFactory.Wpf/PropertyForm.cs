using System;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Formular für die Eigenschaften eines Objekts mit DisplayName und Description. Änderungen werden sofort
    /// übernommen (Text nach Enter oder beim Verlassen des Felds) und mit <see cref="Changed"/> gemeldet.
    /// </summary>
    public sealed class PropertyForm : StackPanel
    {
        private static readonly Brush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0x3F, 0x3F));
        private static readonly Brush ErrorBackground = new SolidColorBrush(Color.FromRgb(0xFD, 0xEC, 0xEC));

        public event EventHandler Changed;

        private readonly System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyList<string>> _choices;

        /// <param name="choices">Für Texteigenschaften: Name der Eigenschaft → erlaubte Werte, als Auswahlliste.</param>
        /// <param name="hidden">Eigenschaften, die nicht gezeigt werden, z. B. weil die Maschine sie nicht kann.</param>
        /// <param name="isHidden">Wie <paramref name="hidden"/>, wird aber nach jeder Änderung neu gefragt.</param>
        public PropertyForm(object target, System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyList<string>> choices = null,
            System.Collections.Generic.IEnumerable<string> hidden = null, Func<string, bool> isHidden = null)
        {
            _isHidden = isHidden ?? (_ => false);
            _choices = choices;
            _hidden = new System.Collections.Generic.HashSet<string>(hidden ?? Array.Empty<string>());
            if (target == null) return;
            var properties = target.GetType()
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanWrite && p.GetCustomAttribute<DisplayNameAttribute>() != null)
                .OrderBy(p => p.MetadataToken);
            foreach (var property in properties)
            {
                var row = BuildRow(target, property);
                _rows.Add((row, property));
                Children.Add(row);
            }
            _target = target;
            // Nach jeder Änderung nur die Felder zeigen, die zum gewählten Verfahren gehören.
            Changed += (s, e) => UpdateVisibility();
            UpdateVisibility();
        }

        private readonly System.Collections.Generic.List<(UIElement Row, PropertyInfo Property)> _rows = new System.Collections.Generic.List<(UIElement, PropertyInfo)>();
        private readonly object _target;
        private readonly Func<string, bool> _isHidden;
        private readonly System.Collections.Generic.HashSet<string> _hidden;

        /// <summary>Setzt einen Knopf rechts neben das Eingabefeld einer Eigenschaft; er darf vorher in einem anderen Formular gesteckt haben.</summary>
        public void SetAction(string property, FrameworkElement action)
        {
            (action.Parent as Panel)?.Children.Remove(action);
            if (_rows.FirstOrDefault(r => r.Property.Name == property).Row is not StackPanel row || row.Children.Count < 2) return;
            var editor = row.Children[1];
            row.Children.RemoveAt(1);
            var line = new DockPanel();
            DockPanel.SetDock(action, Dock.Right);
            line.Children.Add(action);
            line.Children.Add(editor);
            row.Children.Insert(1, line);
        }

        private void UpdateVisibility()
        {
            foreach (var (row, property) in _rows)
                row.Visibility = !_hidden.Contains(property.Name) && !_isHidden(property.Name) && PCBMiniFactory.Workflow.ShowWhenAttribute.IsRelevant(_target, property) ? Visibility.Visible : Visibility.Collapsed;
        }

        private UIElement BuildRow(object target, PropertyInfo property)
        {
            string label = property.GetCustomAttribute<DisplayNameAttribute>().DisplayName;
            string description = property.GetCustomAttribute<DescriptionAttribute>()?.Description;
            var row = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var editor = BuildEditor(target, property);
            AutomationProperties.SetName(editor, label);

            if (property.PropertyType == typeof(bool))
            {
                ((CheckBox)editor).Content = label;
                row.Children.Add(editor);
            }
            else
            {
                row.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 3), Foreground = (Brush)Application.Current.Resources["TextBrush"] });
                row.Children.Add(editor);
            }
            if (description != null)
            {
                row.Children.Add(new TextBlock
                {
                    Text = description,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 11,
                    Margin = new Thickness(0, 3, 0, 0),
                    Foreground = (Brush)Application.Current.Resources["MutedBrush"],
                });
            }
            return row;
        }

        private FrameworkElement BuildEditor(object target, PropertyInfo property)
        {
            Type type = property.PropertyType;
            if (type == typeof(bool))
            {
                var check = new CheckBox { IsChecked = (bool)property.GetValue(target) };
                check.Click += (s, e) => { property.SetValue(target, check.IsChecked == true); Changed?.Invoke(this, EventArgs.Empty); };
                return check;
            }
            if (type.IsEnum)
            {
                var values = Enum.GetValues(type).Cast<object>().ToList();
                var combo = new ComboBox
                {
                    ItemsSource = values.Select(v => EnumText(type, v)).ToList(),
                    SelectedIndex = values.IndexOf(property.GetValue(target)),
                };
                combo.SelectionChanged += (s, e) =>
                {
                    if (combo.SelectedIndex < 0) return;
                    property.SetValue(target, values[combo.SelectedIndex]);
                    Changed?.Invoke(this, EventArgs.Empty);
                };
                return combo;
            }

            if (type == typeof(string) && _choices != null && _choices.TryGetValue(property.Name, out var options))
            {
                var list = new ComboBox { ItemsSource = options, SelectedItem = options.Contains((string)property.GetValue(target)) ? property.GetValue(target) : null };
                list.SelectionChanged += (s, e) =>
                {
                    if (list.SelectedItem is string value && value != (string)property.GetValue(target))
                    {
                        property.SetValue(target, value);
                        Changed?.Invoke(this, EventArgs.Empty);
                    }
                };
                return list;
            }

            var box = new TextBox { Text = Format(property.GetValue(target)) };
            var normalBorder = box.BorderBrush;
            var normalBackground = box.Background;
            void Commit()
            {
                if (!TryParse(type, box.Text, out object value))
                {
                    // Der alte Wert gilt weiter, bis eine gültige Zahl eingegeben ist.
                    box.BorderBrush = ErrorBrush;
                    box.Background = ErrorBackground;
                    box.ToolTip = "Ungültiger Wert – es gilt weiter " + Format(property.GetValue(target));
                    return;
                }
                box.BorderBrush = normalBorder;
                box.Background = normalBackground;
                box.ToolTip = null;
                if (Equals(value, property.GetValue(target))) return;
                property.SetValue(target, value);
                Changed?.Invoke(this, EventArgs.Empty);
            }
            box.LostKeyboardFocus += (s, e) => Commit();
            box.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { Commit(); box.SelectAll(); e.Handled = true; }
            };
            return box;
        }

        private static string EnumText(Type type, object value) =>
            type.GetField(value.ToString())?.GetCustomAttribute<DescriptionAttribute>()?.Description ?? value.ToString();

        private static string Format(object value) => value switch
        {
            null => "",
            IFormattable f => f.ToString(null, CultureInfo.CurrentCulture),
            _ => value.ToString(),
        };

        private static bool TryParse(Type type, string text, out object value)
        {
            string t = text.Trim();
            value = null;
            if (type == typeof(string)) { value = text; return true; }
            if (type == typeof(int))
            {
                bool ok = int.TryParse(t, NumberStyles.Integer, CultureInfo.CurrentCulture, out int i);
                value = i;
                return ok;
            }
            if (type == typeof(double))
            {
                bool ok = double.TryParse(t, NumberStyles.Float, CultureInfo.CurrentCulture, out double d)
                    || double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
                value = d;
                return ok && !double.IsNaN(d) && !double.IsInfinity(d);
            }
            return false;
        }
    }
}
