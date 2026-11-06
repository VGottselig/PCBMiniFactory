using GerberLibrary.Core;
using PCBMiniFactory;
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
            PolyContainer polyContainer = GerberTest();
            var gdiRender = (GdiRender.GdiRenderControl)Host1.Child;
            gdiRender.AddPolylines(polyContainer.OffsetShapes, System.Drawing.Color.Blue);
            gdiRender.AddPolylines(polyContainer.Shapes, System.Drawing.Color.Red);

            foreach (var speed in new[] { 300, 600 })
            {
                SaveGCode(polyContainer, speed);
            }
        }

        private PolyContainer GerberTest()
        {
            var path = @"C:\Users\me\Downloads\Gerber_PCB_MicroscopeLamp_2021-12-23.zip";
            GerberSet gs = GrbToPolygonsConverter.Load(path, new GLogger());
            var topPolygons = GrbToPolygonsConverter.GetCopperPolygons(gs, BoardSide.Top);
            var w = 0.050f;
            var isolation = 0.5f;
            int layers = (int)(isolation / w);
            return OffsetPolyLinesCalculator.Negative(topPolygons, w, layers);
        }

        private void SaveGCode(PolyContainer polyContainer, int speed)
        {
            var generator = LaserGCodeWriter.Create(polyContainer.OffsetShapes, speed);
            var gCodePath = @"D:\bottom_" + speed + ".gcode";
            try
            {
                generator.Save(gCodePath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "G-Code konnte nicht gespeichert werden:\n" + ex.Message, "Fehler",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
