using PCBMiniFactory.Machine;
using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// Einstellungen: Hier wird die Maschine einmal gewählt und verwaltet. Die Auswahl gilt ab OK und wird gemerkt.
    /// </summary>
    public sealed class SettingsWindow : Window
    {
        private readonly MachineLibrary _machines;
        private readonly ComboBox _combo;

        public SettingsWindow(MachineLibrary machines)
        {
            _machines = machines ?? throw new ArgumentNullException(nameof(machines));
            Title = "Einstellungen";
            Width = 520;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            _combo = new ComboBox { Width = 260, DisplayMemberPath = "Name", Margin = new Thickness(0, 0, 8, 0) };
            TextSearch.SetTextPath(_combo, "Name");
            AutomationProperties.SetName(_combo, "Maschine");
            var itemStyle = new Style(typeof(ComboBoxItem));
            itemStyle.Setters.Add(new Setter(AutomationProperties.NameProperty, new System.Windows.Data.Binding("Name")));
            _combo.ItemContainerStyle = itemStyle;

            var machineRow = new StackPanel { Orientation = Orientation.Horizontal };
            machineRow.Children.Add(new Label { Content = "Maschine:", Width = 80, VerticalAlignment = VerticalAlignment.Center });
            machineRow.Children.Add(_combo);

            var manageRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(80, 8, 0, 0) };
            manageRow.Children.Add(MakeButton("Bearbeiten …", (s, e) => EditSelected()));
            manageRow.Children.Add(MakeButton("Neu …", (s, e) => CreateNew()));
            manageRow.Children.Add(MakeButton("Löschen", (s, e) => DeleteSelected()));

            var hint = new TextBlock
            {
                Text = "Die gewählte Maschine bestimmt Befehle, Versätze, Dateikopf und Dateiendung des erzeugten G-Codes.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = System.Windows.Media.Brushes.Gray,
                Margin = new Thickness(80, 8, 0, 0),
            };

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
            var ok = MakeButton("OK", (s, e) => Accept());
            ok.IsDefault = true;
            var cancel = MakeButton("Abbrechen", (s, e) => DialogResult = false);
            cancel.IsCancel = true;
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);

            var group = new GroupBox { Header = "Maschine", Padding = new Thickness(8) };
            var groupContent = new StackPanel();
            groupContent.Children.Add(machineRow);
            groupContent.Children.Add(manageRow);
            groupContent.Children.Add(hint);
            group.Content = groupContent;

            var root = new StackPanel { Margin = new Thickness(12) };
            root.Children.Add(group);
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
                DialogResult = true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ShowError("Die Auswahl konnte nicht gespeichert werden", ex);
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
            var template = (Current ?? MachineProfile.Default) with { Name = _machines.UniqueName("Neue Maschine") };
            EditAndSave(template, null);
        }

        private void DeleteSelected()
        {
            var current = Current;
            if (current == null) return;
            if (_machines.Profiles.Count <= 1)
            {
                MessageBox.Show(this, "Die letzte Maschine kann nicht gelöscht werden.", "Maschine löschen",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(this, "Maschine \"" + current.Name + "\" löschen?", "Maschine löschen",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            try
            {
                _machines.Delete(current.Name);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
            {
                ShowError("Die Maschine konnte nicht gelöscht werden", ex);
            }
            Refresh(_machines.Selected?.Name);
        }

        /// <summary>Öffnet den Bearbeitungsdialog und speichert, bis der Name gültig ist oder abgebrochen wird.</summary>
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
                    MessageBox.Show(this, ex.Message, "Maschine", MessageBoxButton.OK, MessageBoxImage.Warning);
                    profile = dialog.Result;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    ShowError("Die Maschine konnte nicht gespeichert werden", ex);
                    return;
                }
            }
        }

        private void ShowError(string message, Exception ex)
        {
            MessageBox.Show(this, message + ":\n" + ex.Message, "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
