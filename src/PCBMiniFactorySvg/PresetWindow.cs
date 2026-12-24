using PCBMiniFactory.Workflow;
using PCBMiniFactory.Wpf;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace PCBMiniFactorySvg
{
    /// <summary>
    /// Vorlagen für Frässchritte anlegen, ändern und löschen. Jede Änderung gilt sofort und wird über
    /// <c>changed</c> gespeichert; Schritte, die eine Vorlage verwenden, folgen ihr.
    /// </summary>
    public sealed class PresetWindow : Window
    {
        private readonly SvgSettings _settings;
        private readonly Action _changed;
        private readonly ListBox _list;
        private readonly ContentControl _form;

        public PresetWindow(SvgSettings settings, Action changed)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _changed = changed ?? (() => { });
            Title = "Vorlagen für Fräser";
            Width = 640;
            Height = 520;
            MinWidth = 520;
            MinHeight = 380;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (System.Windows.Media.Brush)Application.Current.Resources["PanelBrush"];

            _list = new ListBox { Margin = new Thickness(0, 0, 0, 8) };
            AutomationProperties.SetName(_list, "Vorlagen");
            _list.SelectionChanged += (s, e) => ShowSelected();

            var buttons = new WrapPanel();
            buttons.Children.Add(MakeButton("Neu", (s, e) => Add()));
            buttons.Children.Add(MakeButton("Kopieren", (s, e) => CopySelected()));
            buttons.Children.Add(MakeButton("Löschen", (s, e) => DeleteSelected()));

            var left = new DockPanel { Margin = new Thickness(12) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            left.Children.Add(buttons);
            left.Children.Add(_list);

            _form = new ContentControl { Margin = new Thickness(12), Focusable = false };
            var right = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _form };

            var close = MakeButton("Schließen", (s, e) => Close());
            close.IsCancel = true;
            close.IsDefault = true;
            var bottom = new DockPanel { Margin = new Thickness(12, 0, 12, 12) };
            DockPanel.SetDock(close, Dock.Right);
            bottom.Children.Add(close);
            bottom.Children.Add(new TextBlock
            {
                Text = "Frässchritte wählen eine Vorlage im Feld „Vorlage“. Änderungen hier gelten sofort für alle Schritte, die sie verwenden.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = (System.Windows.Media.Brush)Application.Current.Resources["MutedBrush"],
                VerticalAlignment = VerticalAlignment.Center,
            });

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(right, 1);
            Grid.SetRow(bottom, 1);
            Grid.SetColumnSpan(bottom, 2);
            grid.Children.Add(left);
            grid.Children.Add(right);
            grid.Children.Add(bottom);
            Content = grid;

            Refresh(_settings.Presets.FirstOrDefault());
            // Ein Feld, das gerade bearbeitet wird, übernimmt seinen Wert beim Schließen.
            Closing += (s, e) => System.Windows.Input.Keyboard.ClearFocus();
        }

        private SvgPreset Selected => (_list.SelectedItem as ListBoxItem)?.Tag as SvgPreset;

        private static Button MakeButton(string text, RoutedEventHandler click)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 3, 10, 3) };
            button.Click += click;
            return button;
        }

        private void Refresh(SvgPreset select)
        {
            _list.Items.Clear();
            foreach (var p in _settings.Presets.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var item = new ListBoxItem { Content = p.Name, Tag = p };
                AutomationProperties.SetName(item, p.Name);
                _list.Items.Add(item);
                if (p == select) _list.SelectedItem = item;
            }
            if (_list.SelectedItem == null && _list.Items.Count > 0) _list.SelectedIndex = 0;
            ShowSelected();
        }

        private void ShowSelected()
        {
            var preset = Selected;
            if (preset == null) { _form.Content = null; return; }
            if (_form.Tag == preset) return;
            string name = preset.Name;
            var form = new PropertyForm(preset);
            form.Changed += (s, e) =>
            {
                if (preset.Name != name)
                {
                    preset.Name = _settings.UniquePresetName(preset.Name, preset);
                    _settings.RenamePreset(name, preset.Name);
                    name = preset.Name;
                }
                ((ListBoxItem)_list.SelectedItem).Content = preset.Name;
                _changed();
            };
            _form.Content = form;
            _form.Tag = preset;
        }

        private void Add()
        {
            var preset = new SvgPreset { Tool = SvgPresetTool.Mill, Name = _settings.UniquePresetName("Fräser"), Feed = 300 };
            _settings.Presets.Add(preset);
            _changed();
            _form.Tag = null;
            Refresh(preset);
        }

        private void CopySelected()
        {
            var source = Selected;
            if (source == null) return;
            var copy = source.Clone();
            copy.Name = _settings.UniquePresetName(source.Name);
            _settings.Presets.Add(copy);
            _changed();
            _form.Tag = null;
            Refresh(copy);
        }

        private void DeleteSelected()
        {
            var preset = Selected;
            if (preset == null) return;
            int users = _settings.UsersOf(preset.Name).Count;
            string text = "Vorlage „" + preset.Name + "“ löschen?"
                + (users > 0 ? "\n\n" + users + (users == 1 ? " Schritt verwendet" : " Schritte verwenden") + " sie und " + (users == 1 ? "behält" : "behalten") + " ihre Werte als eigene Werte." : "");
            if (MessageBox.Show(this, text, "Vorlage löschen", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _settings.DetachPreset(preset);
            _settings.Presets.Remove(preset);
            _changed();
            _form.Tag = null;
            Refresh(null);
        }
    }
}
