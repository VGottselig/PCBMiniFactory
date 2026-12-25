using Clipper2Lib;
using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Toolpath
{
    public static class OffsetPolyLinesCalculator
    {
        // Must match the scaling in the import.
        private const double ClipperUnitsPerMm = 1E5;

        /// <summary>
        /// Contour and hatch: <paramref name="contourPasses"/> paths parallel to the contour, the first half a width
        /// inside, each further one another width inwards. The area inside the last path is hatched with parallel lines at a
        /// spacing of <paramref name="spacing"/> × line width at <paramref name="angleDegrees"/>; every line
        /// ends exactly on this path. Above 1, gaps remain between the lines. Parts narrower than one line get a strand on their centre line.
        /// With <paramref name="hatchRest"/> = false only the contour paths and strands: for the area around the copper this is
        /// an isolation of <paramref name="contourPasses"/> line widths.
        /// Area by area: first contour, strands and hatch of one area, then the next.
        /// </summary>
        public static ToolpathSet Hatch(IReadOnlyList<Polygon> polygons, double width, double angleDegrees, double spacing = 1.0,
            int contourPasses = 1, IProgress<double> progress = null, bool hatchRest = true)
        {
            RequireWidth(width);
            if (contourPasses < 1) throw new ArgumentOutOfRangeException(nameof(contourPasses), "There must be at least one contour path.");
            if (!(spacing > 0) || double.IsInfinity(spacing)) throw new ArgumentOutOfRangeException(nameof(spacing), "The line spacing must be greater than 0 %.");
            double w = Math.Abs(width);
            return PerIsland(ToClipper(polygons), (island, report) => HatchIsland(island, w, contourPasses, angleDegrees, spacing, hatchRest, report), progress);
        }

        private static ToolpathSet HatchIsland(Paths64 area, double w, int contourPasses, double angleDegrees, double spacing, bool hatchRest, Action<double> report)
        {
            var rings = new List<Paths64>();
            var strands = new Paths64();
            var hatchParts = new List<Paths64>();
            FillShells(area, w, rings, strands, contourPasses, hatchRest ? hatchParts : null, report, fillRest: hatchRest);
            if (rings.Count == 0 && strands.Count == 0) return new ToolpathSet();

            var closed = rings.SelectMany(p => p).Where(p => p.Count > 0).ToList();
            var open = new HashSet<Path64>(strands.Where(s => s.Count > 0));
            var passes = SortByNearestStart(new Paths64(closed.Concat(open)))
                .Select(p => ToPolyline(p, close: !open.Contains(p))).ToList();
            // Inner pieces one after the other, always the closest first.
            var remaining = hatchParts.Select(part => HatchLines(part, w * spacing, angleDegrees)).Where(l => l.Count > 0).ToList();
            while (remaining.Count > 0)
            {
                var here = passes.Count > 0 ? passes[^1].Points[^1] : remaining[0][0].Points[0];
                var next = remaining.OrderBy(l => Distance(here, l[0].Points[0])).First();
                remaining.Remove(next);
                passes.AddRange(next);
            }
            return new ToolpathSet
            {
                Outlines = ToPolylines(SortByNearestStart(rings.Count > 0 ? rings[0] : new Paths64())),
                Passes = passes,
            };
        }

        private static double Distance(Point2D a, Point2D b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        /// <summary>
        /// Paths from outside to inside. With <paramref name="maxRings"/> it ends after that many levels; the partial areas
        /// inside the last path that are wider than one line end up in <paramref name="hatchParts"/>.
        /// The first path is a round offset: the same distance from the contour everywhere, around corners too, without spikes.
        /// Without <paramref name="fillRest"/> only the paths, and the strands where not even the first path fits through;
        /// whatever is left inside the paths stays.
        /// </summary>
        private static void FillShells(Paths64 area, double w, List<Paths64> rings, Paths64 strands,
            int maxRings = int.MaxValue, List<Paths64> hatchParts = null, Action<double> report = null, bool fillRest = true)
        {
            double half = w / 2 * ClipperUnitsPerMm;
            double reach = half * 1.02;                       // Coverage of a path, with a touch of margin against rounding
            double hairline = 0.025 * w * ClipperUnitsPerMm;  // below this, nothing visible is left
            double cornerTip = 0.1 * w * ClipperUnitsPerMm;   // Tip of a right-angled corner: 0.086 line widths
            double pixel = w / 6 * ClipperUnitsPerMm;          // Raster for the centre line
            double total = Math.Max(AreaOf(area), 1);

            // First path along the contour. Whatever it does not reach is narrower than one line (fine strokes, tapers):
            // there a strand runs along the centre line.
            var ring = PolygonOperations.RoundOffset(area, -half);
            strands.AddRange(ThinStrands(area, ring, w));

            // Inwards, for each partial area: a full path one width further in, as long as it covers the rest.
            for (int guard = 0; ring.Count > 0 && guard < 100000; guard++)
            {
                // Progress: share of the area outside the current path. Within the level it advances proportionally per partial
                // area, because a large isolation area is often a single partial area.
                double done = 1 - Math.Min(1, AreaOf(ring) / total);
                report?.Invoke(done);
                rings.Add(ring);
                var next = new Paths64();
                // Decide for each connected area inside the path.
                foreach (var inside in Components(ring))
                {
                    double insideShare = AreaOf(inside) / total;
                    var rest = PolygonOperations.RoundOffset(inside, -half);
                    if (rest.Count == 0 || PolygonOperations.MiterOffset(rest, -hairline).Count == 0)
                    {
                        done += insideShare;
                        report?.Invoke(done);
                        continue;
                    }
                    if (PolygonOperations.MiterOffset(inside, -1.02 * w * ClipperUnitsPerMm).Count == 0)
                    {
                        if (!fillRest)
                        {
                            done += insideShare;
                            report?.Invoke(done);
                            continue;
                        }
                        // The rest is nowhere wider than one path: a continuous strand on the centre line of the
                        // area inside the path covers it completely. The centre line of this area does not break off,
                        // even where the rest itself falls apart in narrow places.
                        strands.AddRange(MedialAxis.Compute(inside, pixel, half));
                        done += insideShare;
                        report?.Invoke(done);
                        continue;
                    }
                    if (rings.Count >= maxRings)
                    {
                        // Last contour path reached: the hatch ends exactly on this path and covers everything inside it.
                        hatchParts?.Add(inside);
                        done += insideShare;
                        report?.Invoke(done);
                        continue;
                    }
                    // The next path one width further in, made from the previous one with mitre joins: the first path is round, its
                    // arcs only have flat kinks and so remain arcs. With a round offset every arc point would get another
                    // arc, and the number of points would grow from path to path (10 paths: minutes instead of seconds).
                    var inner = PolygonOperations.MiterOffset(inside, -w * ClipperUnitsPerMm);
                    // This level covers the partial area up to the next path.
                    double share = Math.Max(0, insideShare - AreaOf(inner) / total), start = done;
                    void Step(double f) { done = start + share * f; report?.Invoke(done); }
                    if (!fillRest)
                    {
                        Step(1);
                        next.AddRange(inner);
                        continue;
                    }
                    Step(0.2);
                    var gap = Subtract(rest, PolygonOperations.RoundOffset(inner, reach));
                    Step(0.4);
                    var significant = Components(gap).Where(g => PolygonOperations.MiterOffset(g, -cornerTip).Count > 0).ToList();
                    Step(0.5);
                    if (significant.Count > 0)
                    {
                        // Too narrow in places for the next full path. If the area is stroke-like (nowhere thicker than
                        // eight paths), one continuous strand through its middle; in large areas only through the narrow places.
                        // The thick places still get full paths; overlap with the strand is accepted.
                        if (PolygonOperations.MiterOffset(inside, -4 * w * ClipperUnitsPerMm).Count == 0)
                            strands.AddRange(MedialAxis.Compute(inside, pixel, half));
                        else
                            for (int i = 0; i < significant.Count; i++)
                            {
                                strands.AddRange(MedialAxis.Compute(significant[i], pixel, half));
                                if (i % 16 == 15) Step(0.5 + 0.5 * (i + 1) / significant.Count);
                            }
                    }
                    Step(1);
                    next.AddRange(inner);
                }
                ring = next;
            }
        }
        /// <summary>
        /// Strands on the centre line of the parts the contour path does not reach: strokes and tapers narrower than
        /// one line. Tips of right-angled outer corners stay free, otherwise the corner would be overexposed outwards.
        /// </summary>
        private static Paths64 ThinStrands(Paths64 area, Paths64 ring, double w)
        {
            double half = w / 2 * ClipperUnitsPerMm;
            double reach = half * 1.02;
            double hairline = 0.025 * w * ClipperUnitsPerMm;
            double cornerTip = 0.1 * w * ClipperUnitsPerMm;
            var strands = new Paths64();
            // With Clipper's fine rounding here: with coarser arcs the remainders in acute corners fall into splinters, which
            // the filter below discards, and the strand in the tip is missing. This step runs only once per area.
            var thin = ring.Count == 0 ? area : Subtract(area, PolygonOperations.FineRoundOffset(ring, reach));
            foreach (var piece in Components(thin))
            {
                if (PolygonOperations.MiterOffset(piece, -hairline).Count == 0) continue;
                if (ring.Count > 0 && PolygonOperations.MiterOffset(piece, -cornerTip).Count == 0
                    && Math.Abs(piece.Sum(p => Clipper.Area(p))) < 0.2 * w * w * ClipperUnitsPerMm * ClipperUnitsPerMm)
                    continue;
                strands.AddRange(MedialAxis.Compute(piece, w / 6 * ClipperUnitsPerMm, half));
            }
            return strands;
        }

        /// <summary>
        /// Parallel lines, clipped exactly to the area (even/odd), in zigzag. Strip by strip instead of row by row:
        /// if a row has several pieces (left and right of a pad), one connected strip is first followed
        /// row by row to its end, then the next. Otherwise the laser would jump back and forth in every row.
        /// </summary>
        private static List<Polyline> HatchLines(Paths64 region, double spacingMm, double angleDegrees)
        {
            var result = new List<Polyline>();
            if (region.Count == 0) return result;
            double a = angleDegrees * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
            var rows = HatchRows(region, spacingMm, cos, sin);
            var done = rows.Select(r => new bool[r.Segments.Count]).ToArray();
            int remaining = rows.Sum(r => r.Segments.Count);

            // Position in the rotated system: row, x of the current position.
            int row = -1, dir = 1;
            double x = double.NegativeInfinity, y = double.NegativeInfinity;
            (double X0, double X1) last = default;
            while (remaining > 0)
            {
                int nextRow = -1, nextSeg = -1;
                if (row >= 0)
                {
                    // Stay in the strip: a piece of the neighbouring row that overlaps the last piece.
                    foreach (int r in new[] { row + dir, row - dir })
                    {
                        if (r < 0 || r >= rows.Count) continue;
                        double best = double.MaxValue;
                        var segs = rows[r].Segments;
                        for (int s = 0; s < segs.Count; s++)
                        {
                            if (done[r][s] || segs[s].X1 < last.X0 || segs[s].X0 > last.X1) continue;
                            double d = Math.Min(Math.Abs(segs[s].X0 - x), Math.Abs(segs[s].X1 - x));
                            if (d < best) { best = d; nextRow = r; nextSeg = s; }
                        }
                        if (nextSeg >= 0) { dir = r - row; break; }
                    }
                }
                if (nextSeg < 0)
                {
                    // End of the strip: jump to the closest open piece.
                    double best = double.MaxValue;
                    for (int r = 0; r < rows.Count; r++)
                    {
                        var segs = rows[r].Segments;
                        for (int s = 0; s < segs.Count; s++)
                        {
                            if (done[r][s]) continue;
                            double dy = rows[r].Y - y;
                            double d = row < 0 ? r * 1e6 + segs[s].X0 : Math.Min(Hypot(segs[s].X0 - x, dy), Hypot(segs[s].X1 - x, dy));
                            if (d < best) { best = d; nextRow = r; nextSeg = s; }
                        }
                    }
                    dir = 1;
                }
                var seg = rows[nextRow].Segments[nextSeg];
                done[nextRow][nextSeg] = true;
                remaining--;
                // Start at the closer end.
                bool fromLeft = row < 0 || Math.Abs(seg.X0 - x) <= Math.Abs(seg.X1 - x);
                double ry = rows[nextRow].Y;
                Point2D Back(double px) => new Point2D(px * cos - ry * sin, px * sin + ry * cos);
                result.Add(fromLeft ? new Polyline(new[] { Back(seg.X0), Back(seg.X1) }) : new Polyline(new[] { Back(seg.X1), Back(seg.X0) }));
                row = nextRow;
                y = ry;
                x = fromLeft ? seg.X1 : seg.X0;
                last = seg;
            }
            return result;
        }

        private static double Hypot(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);

        /// <summary>Clipped pieces per row in the rotated system, in which the lines are horizontal.</summary>
        private static List<(double Y, List<(double X0, double X1)> Segments)> HatchRows(Paths64 region, double spacingMm, double cos, double sin)
        {
            var rows = new List<(double Y, List<(double X0, double X1)> Segments)>();
            var rotated = region.Select(p => p.Select(v =>
            {
                double x = v.X / ClipperUnitsPerMm, y = v.Y / ClipperUnitsPerMm;
                return (X: x * cos + y * sin, Y: -x * sin + y * cos);
            }).ToList()).ToList();
            double minY = rotated.SelectMany(p => p).Min(v => v.Y), maxY = rotated.SelectMany(p => p).Max(v => v.Y);
            var xs = new List<double>();
            for (double y = minY + spacingMm / 2; y < maxY; y += spacingMm)
            {
                xs.Clear();
                foreach (var poly in rotated)
                {
                    for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                    {
                        double y1 = poly[j].Y, y2 = poly[i].Y;
                        if ((y1 > y) == (y2 > y)) continue;
                        xs.Add(poly[j].X + (y - y1) * (poly[i].X - poly[j].X) / (y2 - y1));
                    }
                }
                xs.Sort();
                var segments = new List<(double, double)>();
                for (int k = 0; k + 1 < xs.Count; k += 2)
                    if (xs[k + 1] - xs[k] >= 1e-6) segments.Add((xs[k], xs[k + 1]));
                rows.Add((y, segments));
            }
            return rows;
        }

        /// <summary>
        /// Processes area by area (outline with its holes), each one completely before moving on to the next.
        /// The next is always the one whose first path starts closest to the last position: little travel.
        /// Reports the progress as the share 0…1 of the area processed so far. This is only
        /// an estimate: the computing time of an area also depends on its shape.
        /// </summary>
        private static ToolpathSet PerIsland(Paths64 area, Func<Paths64, Action<double>, ToolpathSet> fill, IProgress<double> progress = null)
        {
            if (area.Count == 0) { progress?.Report(1); return new ToolpathSet(); }
            var islands = Islands(area);
            var weights = islands.Select(i => Math.Abs(i.Sum(p => Clipper.Area(p)))).ToList();
            double total = Math.Max(weights.Sum(), 1e-12), done = 0;
            var sets = new List<ToolpathSet>();
            for (int i = 0; i < islands.Count; i++)
            {
                double before = done, weight = weights[i];
                var set = fill(islands[i], progress == null ? null : f => progress.Report((before + weight * Math.Clamp(f, 0, 1)) / total));
                if (set.Passes.Count > 0) sets.Add(set);
                done += weights[i];
                progress?.Report(done / total);
            }
            var passes = new List<Polyline>();
            var outlines = new List<Polyline>();
            var position = new Point2D(0, 0);
            while (sets.Count > 0)
            {
                int best = 0;
                double bestDistance = double.MaxValue;
                for (int i = 0; i < sets.Count; i++)
                {
                    var start = sets[i].Passes[0].Points[0];
                    double d = (start.X - position.X) * (start.X - position.X) + (start.Y - position.Y) * (start.Y - position.Y);
                    if (d < bestDistance) { bestDistance = d; best = i; }
                }
                var set = sets[best];
                sets.RemoveAt(best);
                passes.AddRange(set.Passes);
                outlines.AddRange(set.Outlines);
                position = set.Passes[^1].Points[^1];
            }
            return new ToolpathSet { Outlines = outlines, Passes = passes };
        }

        /// <summary>Individual areas: each outline with exactly the holes directly inside it. Islands in holes are areas of their own.</summary>
        private static List<Paths64> Islands(Paths64 area)
        {
            var clipper = new Clipper64();
            clipper.AddSubject(area);
            var tree = new PolyTree64();
            clipper.Execute(ClipType.Union, FillRule.NonZero, tree);
            var islands = new List<Paths64>();
            static IEnumerable<PolyPath64> Children(PolyPath64 node) => Enumerable.Range(0, node.Count).Select(i => node[i]);
            void Visit(PolyPath64 node)
            {
                foreach (var child in Children(node))
                {
                    if (child.IsHole)
                    {
                        Visit(child);
                        continue;
                    }
                    var island = new Paths64 { child.Polygon };
                    island.AddRange(Children(child).Where(h => h.IsHole).Select(h => h.Polygon));
                    islands.Add(island);
                    foreach (var hole in Children(child).Where(h => h.IsHole)) Visit(hole);
                }
            }
            Visit(tree);
            return islands;
        }

        /// <summary>Splits polygons into connected partial areas, each with its holes.</summary>
        private static IEnumerable<Paths64> Components(Paths64 polygons)
        {
            if (polygons.Count == 0) yield break;
            if (polygons.Count(p => Clipper.IsPositive(p)) == 1)
            {
                yield return polygons;
                yield break;
            }
            // In one pass over the polygon tree instead of clipping the whole area for each outline: with thousands of small
            // gap pieces of a large isolation area that would be quadratic and take minutes.
            foreach (var island in Islands(polygons))
                yield return island;
        }
        /// <summary>Area in Clipper units², holes subtracted.</summary>
        private static double AreaOf(Paths64 polygons) => Math.Abs(polygons.Sum(p => Clipper.Area(p)));


        private static Paths64 Subtract(Paths64 subject, Paths64 clip)
        {
            return Clipper.Difference(subject, clip, FillRule.NonZero);
        }

        private static void RequireWidth(double width)
        {
            if (width == 0) throw new ArgumentOutOfRangeException(nameof(width), width, "The line width must not be 0.");
        }

        private static Paths64 SortByNearestStart(Paths64 polygons)
        {
            var remaining = polygons.Where(p => p.Count > 0).ToList();
            var sorted = new Paths64(remaining.Count);
            var position = new Point64();
            while (remaining.Count > 0)
            {
                int nearest = 0;
                double nearestDistance = double.MaxValue;
                for (int i = 0; i < remaining.Count; i++)
                {
                    double distance = Distance(remaining[i][0], position);
                    if (distance < nearestDistance)
                    {
                        nearest = i;
                        nearestDistance = distance;
                    }
                }
                sorted.Add(remaining[nearest]);
                position = remaining[nearest][0];
                remaining.RemoveAt(nearest);
            }
            return sorted;
        }

        private static double Distance(Point64 a, Point64 b)
        {
            return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        }

        private static Paths64 ToClipper(IReadOnlyList<Polygon> polygons)
        {
            return PolygonOperations.ToClipper(polygons);
        }

        private static List<Polyline> ToPolylines(Paths64 polygons) => polygons.Select(p => ToPolyline(p)).ToList();

        private static Polyline ToPolyline(Path64 polygon, bool close = true)
        {
            var points = polygon.Select(p => new Point2D(p.X / ClipperUnitsPerMm, p.Y / ClipperUnitsPerMm)).ToList();
            if (close && points.Count > 0 && points[^1] != points[0]) points.Add(points[0]);
            return new Polyline(points);
        }
    }
}
