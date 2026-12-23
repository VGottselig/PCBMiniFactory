using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;

namespace PCBMiniFactory.Machine
{
    /// <summary>Was ein Detailfoto zeigen würde, zum Zielen vor der Aufnahme. Bewegt nichts.</summary>
    public sealed class DetailView
    {
        private readonly Func<Point2D, BedMapping> _mapping;
        private readonly int _width, _height;

        /// <param name="area">Stellen, die sich wählen lassen, in Maschinenkoordinaten.</param>
        /// <param name="mapping">Umrechnung des Fotos, das bei dieser Stelle entstünde.</param>
        public DetailView(Bounds2D area, int width, int height, BedMapping calibration, Func<Point2D, BedMapping> mapping)
        {
            Area = area;
            Calibration = calibration;
            (_width, _height, _mapping) = (width, height, mapping);
        }

        public Bounds2D Area { get; }

        /// <summary>Kalibrierung im Gerät, zu der eine Korrektur passen muss.</summary>
        public BedMapping Calibration { get; }

        /// <summary>Rand des Fotos auf dem Bett, geschlossen. Am Bettrand rückt er nach innen, weil der Kopf nicht weiter fährt.</summary>
        /// <param name="point">Gewählte Stelle in Maschinenkoordinaten.</param>
        /// <param name="correction">Korrektur aus dem Kalibriergitter oder null.</param>
        public Polyline Outline(Point2D point, BedCorrection correction = null)
        {
            const int steps = 4;
            var mapping = _mapping(point);
            if (correction != null) mapping = mapping.With(correction);
            double w = _width - 1, h = _height - 1;
            var corners = new[] { new Point2D(0, 0), new Point2D(w, 0), new Point2D(w, h), new Point2D(0, h), new Point2D(0, 0) };
            var points = new List<Point2D>();
            for (int i = 0; i < 4; i++)
                for (int k = 0; k < steps; k++)
                {
                    double t = k / (double)steps;
                    points.Add(mapping.ToBed(new Point2D(corners[i].X + (corners[i + 1].X - corners[i].X) * t, corners[i].Y + (corners[i + 1].Y - corners[i].Y) * t)));
                }
            points.Add(points[0]);
            return new Polyline(points);
        }
    }
}
