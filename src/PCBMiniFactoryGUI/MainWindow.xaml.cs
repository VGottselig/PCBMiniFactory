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
        public MainWindow()
        {
            InitializeComponent();
            ToolpathSet toolpaths = GerberTest();
            var gdiRender = (GdiRender.GdiRenderControl)Host1.Child;
            gdiRender.AddPolylines(toolpaths.Passes, System.Drawing.Color.Blue);
            gdiRender.AddPolylines(toolpaths.Outlines, System.Drawing.Color.Red);

            foreach (var speed in new[] { 300, 600 })
            {
                SaveGCode(toolpaths, speed);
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

        private void SaveGCode(ToolpathSet toolpaths, int speed)
        {
            var buffer = new GCodeBuffer();
            LaserJob.Run(new MarlinMachine(MachineProfile.Default, buffer), toolpaths.Passes, speed);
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
    }
}
