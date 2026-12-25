using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;

namespace PCBMiniFactory.Machine
{
    /// <summary>What a detail photo would show, for aiming before taking it. Moves nothing.</summary>
    public sealed class DetailView
    {
        private readonly Func<Point2D, BedMapping> _mapping;
        private readonly int _width, _height;

        /// <param name="area">Points that can be chosen, in machine coordinates.</param>
        /// <param name="mapping">Mapping of the photo that would be taken at this point.</param>
        public DetailView(Bounds2D area, int width, int height, BedMapping calibration, Func<Point2D, BedMapping> mapping)
        {
            Area = area;
            Calibration = calibration;
            (_width, _height, _mapping) = (width, height, mapping);
        }

        public Bounds2D Area { get; }

        /// <summary>Calibration in the device that a correction has to match.</summary>
        public BedMapping Calibration { get; }

        /// <summary>Border of the photo on the bed, closed. At the edge of the bed it moves inwards because the head cannot go further.</summary>
        /// <param name="point">Chosen point in machine coordinates.</param>
        /// <param name="correction">Correction from the calibration grid, or null.</param>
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
