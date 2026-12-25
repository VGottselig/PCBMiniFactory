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
    /// Create, change and delete materials with their laser values. Every change applies immediately and is saved via
    /// <c>changed</c>.
    /// </summary>
    public sealed class MaterialWindow : Window
    {
        private readonly SvgSettings _settings;
        private readonly Action _changed;
        private readonly ListBox _list;
        private readonly ContentControl _form;

        public MaterialWindow(SvgSettings settings, Action changed)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _changed = changed ?? (() => { });
            Title = "Materials";
            Width = 640;
            Height = 660;
            MinWidth = 520;
            MinHeight = 380;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (System.Windows.Media.Brush)Application.Current.Resources["PanelBrush"];

            _list = new ListBox { Margin = new Thickness(0, 0, 0, 8) };
            AutomationProperties.SetName(_list, "Materials");
            _list.SelectionChanged += (s, e) => ShowSelected();

            var buttons = new WrapPanel();
            buttons.Children.Add(MakeButton("New", (s, e) => Add(new SvgMaterial())));
            buttons.Children.Add(MakeButton("Copy", (s, e) => CopySelected()));
            buttons.Children.Add(MakeButton("Delete", (s, e) => DeleteSelected()));

            var left = new DockPanel { Margin = new Thickness(12) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            left.Children.Add(buttons);
            left.Children.Add(_list);

            _form = new ContentControl { Margin = new Thickness(12), Focusable = false };
            var right = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _form };

            var close = MakeButton("Close", (s, e) => Close());
            close.IsCancel = true;
            close.IsDefault = true;
            var bottom = new DockPanel { Margin = new Thickness(12, 0, 12, 12) };
            DockPanel.SetDock(close, Dock.Right);
            bottom.Children.Add(close);
            bottom.Children.Add(new TextBlock
            {
                Text = "The material is selected under “Artwork and placement”. The material test helps you find good values.",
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

            Refresh(_settings.Materials.FirstOrDefault(m => m.Name == _settings.Placement.Material) ?? _settings.Materials.FirstOrDefault());
            // A field being edited applies its value when closing.
            Closing += (s, e) => System.Windows.Input.Keyboard.ClearFocus();
        }

        private SvgMaterial Selected => (_list.SelectedItem as ListBoxItem)?.Tag as SvgMaterial;

        private static Button MakeButton(string text, RoutedEventHandler click)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 3, 10, 3) };
            button.Click += click;
            return button;
        }

        private void Refresh(SvgMaterial select)
        {
            _list.Items.Clear();
            foreach (var p in _settings.Materials.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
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
            var material = Selected;
            if (material == null) { _form.Content = null; _form.Tag = null; return; }
            if (_form.Tag == material) return;
            string name = material.Name;
            var form = new PropertyForm(material);
            form.Changed += (s, e) =>
            {
                if (material.Name != name)
                {
                    _settings.RenameMaterial(material, name);
                    name = material.Name;
                    // The field may also apply its value only when switching to another entry.
                    foreach (var item in _list.Items.OfType<ListBoxItem>().Where(i => i.Tag == material))
                    {
                        item.Content = name;
                        AutomationProperties.SetName(item, name);
                    }
                }
                _changed();
            };
            _form.Content = form;
            _form.Tag = material;
        }

        private void Add(SvgMaterial material)
        {
            material.Name = _settings.UniqueMaterialName(material.Name);
            _settings.Materials.Add(material);
            _changed();
            Refresh(material);
        }

        private void CopySelected()
        {
            if (Selected is { } source) Add(source.Clone());
        }

        private void DeleteSelected()
        {
            var material = Selected;
            if (material == null) return;
            string text = "Delete material “" + material.Name + "” with its values?"
                + (_settings.Placement.Material == material.Name ? "\n\nIt is currently selected. Afterwards no material is selected and the laser steps use their own values." : "");
            if (MessageBox.Show(this, text, "Delete material", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _settings.RemoveMaterial(material);
            _changed();
            Refresh(null);
        }
    }
}
