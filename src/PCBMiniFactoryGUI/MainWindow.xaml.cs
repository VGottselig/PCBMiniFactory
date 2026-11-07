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
        private MachineProfile _profile;

        public MainWindow()
        {
            InitializeComponent();
            _profile = LoadProfile();
            _toolpaths = GerberTest();
            var gdiRender = (GdiRender.GdiRenderControl)Host1.Child;
            gdiRender.AddPolylines(_toolpaths.Passes, System.Drawing.Color.Blue);
            gdiRender.AddPolylines(_toolpaths.Outlines, System.Drawing.Color.Red);

            SaveAllGCode();
        }

        private MachineProfile LoadProfile()
        {
            try
            {
                return MachineProfileStore.LoadOrDefault(MachineProfileStore.DefaultPath);
            }
            catch (Exception ex) when (ex is IOException || ex is System.Text.Json.JsonException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show("Das Maschinenprofil konnte nicht geladen werden, es gilt der Standard:\n" + ex.Message,
                    "Maschinenprofil", MessageBoxButton.OK, MessageBoxImage.Warning);
                return MachineProfile.Default;
            }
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
            var buffer = new GCodeBuffer();
            LaserJob.Run(new GCodeMachine(_profile, buffer), _toolpaths.Passes, speed);
            var gCodePath = @"D:\bottom_" + speed + ".gcode";
            try
            {
                buffer.SaveTo(gCodePath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "G-Code konnte nicht gespeichert werden:\n" + ex.Message, "Fehler",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void SaveGCode_Click(object sender, RoutedEventArgs e) => SaveAllGCode();

        private void MachineSettings_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new MachineProfileWindow(_profile) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            try
            {
                MachineProfileStore.Save(dialog.Result, MachineProfileStore.DefaultPath);
                _profile = dialog.Result;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "Das Maschinenprofil konnte nicht gespeichert werden:\n" + ex.Message, "Fehler",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
