using PCBMiniFactory.Machine;
using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Settings: the machine is selected once and managed here. The selection applies from OK on and is remembered.
    /// </summary>
    public sealed class SettingsWindow : Window
    {
        private readonly MachineLibrary _machines;
        private readonly ComboBox _combo;
        private readonly UpdateCheck _updates;
        private readonly CheckBox _checkUpdates;

        public SettingsWindow(MachineLibrary machines)
        {
            _machines = machines ?? throw new ArgumentNullException(nameof(machines));
            Title = "Settings";
            Width = 520;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            _combo = new ComboBox { Width = 260, DisplayMemberPath = "Name", Margin = new Thickness(0, 0, 8, 0) };
            TextSearch.SetTextPath(_combo, "Name");
            AutomationProperties.SetName(_combo, "Machine");
            var itemStyle = new Style(typeof(ComboBoxItem));
            itemStyle.Setters.Add(new Setter(AutomationProperties.NameProperty, new System.Windows.Data.Binding("Name")));
            _combo.ItemContainerStyle = itemStyle;

            var machineRow = new StackPanel { Orientation = Orientation.Horizontal };
            machineRow.Children.Add(new Label { Content = "Machine:", Width = 80, VerticalAlignment = VerticalAlignment.Center });
            machineRow.Children.Add(_combo);

            var manageRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(80, 8, 0, 0) };
            manageRow.Children.Add(MakeButton("Edit …", (s, e) => EditSelected()));
            manageRow.Children.Add(MakeButton("New …", (s, e) => CreateNew()));
            manageRow.Children.Add(MakeButton("Delete", (s, e) => DeleteSelected()));

            var hint = new TextBlock
            {
                Text = "The selected machine determines commands, offsets, file header and file extension of the generated G-code.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = System.Windows.Media.Brushes.Gray,
                Margin = new Thickness(80, 8, 0, 0),
            };

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var ok = MakeButton("OK", (s, e) => Accept());
            ok.IsDefault = true;
            var cancel = MakeButton("Cancel", (s, e) => DialogResult = false);
            cancel.IsCancel = true;
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);

            var group = new GroupBox { Header = "Machine", Padding = new Thickness(8) };
            var groupContent = new StackPanel();
            groupContent.Children.Add(machineRow);
            groupContent.Children.Add(manageRow);
            groupContent.Children.Add(hint);
            group.Content = groupContent;

            _updates = new UpdateCheck(machines.Root);
            _checkUpdates = new CheckBox { Content = "Look for a new version on GitHub once a day", IsChecked = _updates.Enabled };
            var updateContent = new StackPanel();
            updateContent.Children.Add(_checkUpdates);
            updateContent.Children.Add(new TextBlock
            {
                Text = "Only shows a notice, nothing is downloaded. GitHub sees your IP address, as with any visit. Applies to both apps.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = System.Windows.Media.Brushes.Gray,
                Margin = new Thickness(18, 4, 0, 0),
            });

            var root = new StackPanel { Margin = new Thickness(12) };
            root.Children.Add(group);
            root.Children.Add(new GroupBox { Header = "Updates", Padding = new Thickness(8), Margin = new Thickness(0, 12, 0, 0), Content = updateContent });
            root.Children.Add(buttons);
            Content = root;

            Refresh(_machines.Selected?.Name);
        }

        private MachineProfile Current => _combo.SelectedItem as MachineProfile ?? _machines.Selected;

        private static Button MakeButton(string text, RoutedEventHandler click)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(10, 3, 10, 3) };
            button.Click += click;
            return button;
        }

        private void Refresh(string selectName)
        {
            _combo.ItemsSource = null;
            _combo.ItemsSource = _machines.Profiles;
            _combo.SelectedItem = _machines.Find(selectName) ?? _machines.Selected;
        }

        private void Accept()
        {
            if (Current == null) return;
            try
            {
                _machines.Select(Current.Name);
                _updates.Enabled = _checkUpdates.IsChecked == true;
                DialogResult = true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ShowError("The settings could not be saved", ex);
            }
        }

        private void EditSelected()
        {
            var current = Current;
            if (current != null)
                EditAndSave(current, current.Name);
        }

        private void CreateNew()
        {
            var template = (Current ?? MachineProfile.Default) with { Name = _machines.UniqueName("New machine") };
            EditAndSave(template, null);
        }

        private void DeleteSelected()
        {
            var current = Current;
            if (current == null) return;
            if (_machines.Profiles.Count <= 1)
            {
                MessageBox.Show(this, "The last machine cannot be deleted.", "Delete machine",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(this, "Delete machine \"" + current.Name + "\"?", "Delete machine",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            try
            {
                _machines.Delete(current.Name);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
            {
                ShowError("The machine could not be deleted", ex);
            }
            Refresh(_machines.Selected?.Name);
        }

        /// <summary>Opens the edit dialog and saves until the name is valid or it is cancelled.</summary>
        private void EditAndSave(MachineProfile profile, string previousName)
        {
            while (true)
            {
                var dialog = new MachineProfileWindow(profile) { Owner = this };
                if (dialog.ShowDialog() != true) return;
                try
                {
                    _machines.Save(dialog.Result, previousName);
                    Refresh(dialog.Result.Name.Trim());
                    return;
                }
                catch (ArgumentException ex)
                {
                    MessageBox.Show(this, ex.Message, "Machine", MessageBoxButton.OK, MessageBoxImage.Warning);
                    profile = dialog.Result;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    ShowError("The machine could not be saved", ex);
                    return;
                }
            }
        }

        private void ShowError(string message, Exception ex)
        {
            MessageBox.Show(this, message + ":\n" + ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
