using PCBMiniFactory.Core;
using PCBMiniFactory.Import;
using PCBMiniFactory.Machine;
using PCBMiniFactory.Toolpath;
using System;
using System.IO;
using System.Windows;

namespace PCBMiniFactoryGUI
{
    /// <summary>
    /// Interaktionslogik für MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly ToolpathSet _toolpaths;
        private MachineLibrary _machines;

        public MainWindow()
        {
            InitializeComponent();
            OpenMachines();
            _toolpaths = GerberTest();
            var gdiRender = (GdiRender.GdiRenderControl)Host1.Child;
            gdiRender.AddPolylines(_toolpaths.Passes, System.Drawing.Color.Blue);
            gdiRender.AddPolylines(_toolpaths.Outlines, System.Drawing.Color.Red);

            SaveAllGCode();
        }

        private MachineProfile Profile => _machines.Selected ?? MachineProfile.Default;

        private void OpenMachines()
        {
            try
            {
                _machines = MachineLibrary.Open(MachineLibrary.DefaultRoot);
                if (_machines.LoadErrors.Count > 0)
                    MessageBox.Show("Einige Maschinenprofile konnten nicht gelesen werden:\n" + string.Join("\n", _machines.LoadErrors),
                        "Maschinen", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show("Die Maschinenprofile konnten nicht geöffnet werden:\n" + ex.Message,
                    "Maschinen", MessageBoxButton.OK, MessageBoxImage.Error);
                throw;
            }
            UpdateTitle();
        }

        private void UpdateTitle()
        {
            Title = "PCBMiniFactory – " + Profile.Name;
        }

        private static ToolpathSet GerberTest()
        {
            var path = @"C:\Users\me\Downloads\Gerber_PCB_MicroscopeLamp_2021-12-23.zip";
            GerberBoard board = GerberBoard.Load(path, Console.WriteLine);
            var w = 0.050f;
            var isolation = 0.5f;
            int layers = (int)(isolation / w);
            return OffsetPolyLinesCalculator.Negative(board.GetCopperPolygons(BoardSide.Top), w, layers);
        }

        private void SaveAllGCode()
        {
            foreach (var speed in new[] { 300, 600 })
            {
                SaveGCode(speed);
            }
        }

        private void SaveGCode(int speed)
        {
            var file = GCodeFile.Build(Profile, machine => LaserJob.Run(machine, _toolpaths.Passes, speed));
            var gCodePath = @"D:\bottom_" + speed + file.Extension;
            try
            {
                file.SaveTo(gCodePath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ShowError("G-Code konnte nicht gespeichert werden", ex);
            }
        }

        private void SaveGCode_Click(object sender, RoutedEventArgs e) => SaveAllGCode();

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SettingsWindow(_machines) { Owner = this };
            dialog.ShowDialog();
            UpdateTitle();
        }
        private void ShowError(string message, Exception ex)
        {
            MessageBox.Show(this, message + ":\n" + ex.Message, "Fehler", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
