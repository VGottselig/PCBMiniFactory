using Clipper2Lib;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Toolpath
{
    /// <summary>
    /// Centre line of an area as open polylines: the area is rasterised finely, thinned to its skeleton
    /// (Zhang-Suen) and the skeleton is traced as connected polylines.
    /// </summary>
    internal static class MedialAxis
    {
        /// <summary>At most this many raster cells; larger areas are rasterised more coarsely.</summary>
        private const long MaxCells = 6_000_000;

        /// <param name="region">Area in Clipper units, holes with reversed winding direction.</param>
        /// <param name="pixel">Raster size in Clipper units.</param>
        /// <param name="spurLength">Side branches up to this length (Clipper units) are omitted.</param>
        public static Paths64 Compute(Paths64 region, double pixel, double spurLength)
        {
            var result = new Paths64();
            var points = region.SelectMany(p => p).ToList();
            if (points.Count == 0) return result;
            long minX = points.Min(p => p.X), maxX = points.Max(p => p.X);
            long minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
            while ((double)(maxX - minX) / pixel * ((maxY - minY) / pixel) > MaxCells) pixel *= 1.5;
            // A border of two cells so that thinning never touches the edge.
            int nx = (int)Math.Ceiling((maxX - minX) / pixel) + 4;
            int ny = (int)Math.Ceiling((maxY - minY) / pixel) + 4;
            double ox = minX - 2 * pixel, oy = minY - 2 * pixel;

            var grid = Rasterize(region, nx, ny, ox, oy, pixel);
            if (!grid.Any(b => b)) return CenterOfPoints(region);
            Thin(grid, nx, ny);
            // Cut off short side branches that thinning leaves at corners before tracing:
            // their area is within reach of the main strand, and without them one continuous line remains.
            PruneSpurs(grid, nx, (int)Math.Ceiling(spurLength / pixel));
            var lines = Trace(grid, nx, ny);
            // Remaining short appendages attached to a longer strand are within its reach.
            int spur = (int)Math.Ceiling(spurLength / pixel) + 1;
            var owner = new Dictionary<int, int>();
            for (int l = 0; l < lines.Count; l++)
                foreach (int i in lines[l]) owner.TryAdd(i, l);
            bool Touches(int l) => lines[l].Any(i => offsetsAround(nx).Any(o => owner.TryGetValue(i + o, out int other) && other != l && lines[other].Count > lines[l].Count));
            lines = lines.Where((line, l) => line.Count > spur || !Touches(l)).ToList();
            foreach (var line in lines)
            {
                var path = new Path64(line.Select(i => new Point64(
                        (long)Math.Round(ox + (i % nx + 0.5) * pixel),
                        (long)Math.Round(oy + (i / nx + 0.5) * pixel))));
                path = Simplify(path, pixel * 0.7);
                if (path.Count == 1) path.Add(new Point64(path[0].X + 1, path[0].Y));
                result.Add(path);
            }
            return result;
        }

        private static int[] offsetsAround(int nx) => new[] { 0, -nx, -nx + 1, 1, nx + 1, nx, nx - 1, -1, -nx - 1 };

        /// <summary>Too small for the raster: a short stroke in the middle.</summary>
        private static Paths64 CenterOfPoints(Paths64 region)
        {
            var pts = region.SelectMany(p => p).ToList();
            var c = new Point64((long)pts.Average(p => p.X), (long)pts.Average(p => p.Y));
            return new Paths64 { new Path64 { c, new Point64(c.X + 1, c.Y) } };
        }

        /// <summary>Even/odd fill for each row through the cell centres.</summary>
        private static bool[] Rasterize(Paths64 region, int nx, int ny, double ox, double oy, double pixel)
        {
            var grid = new bool[nx * ny];
            var crossings = new List<double>();
            for (int j = 0; j < ny; j++)
            {
                double y = oy + (j + 0.5) * pixel;
                crossings.Clear();
                foreach (var poly in region)
                {
                    for (int i = 0, k = poly.Count - 1; i < poly.Count; k = i++)
                    {
                        double y1 = poly[k].Y, y2 = poly[i].Y;
                        if ((y1 > y) == (y2 > y)) continue;
                        crossings.Add(poly[k].X + (y - y1) * (poly[i].X - poly[k].X) / (y2 - y1));
                    }
                }
                crossings.Sort();
                for (int c = 0; c + 1 < crossings.Count; c += 2)
                {
                    int from = Math.Max(0, (int)Math.Ceiling((crossings[c] - ox) / pixel - 0.5));
                    int to = Math.Min(nx - 1, (int)Math.Floor((crossings[c + 1] - ox) / pixel - 0.5));
                    for (int i = from; i <= to; i++) grid[j * nx + i] = true;
                }
            }
            return grid;
        }

        /// <summary>Zhang-Suen thinning down to a width of one cell.</summary>
        private static void Thin(bool[] g, int nx, int ny)
        {
            var remove = new List<int>();
            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int pass = 0; pass < 2; pass++)
                {
                    remove.Clear();
                    for (int y = 1; y < ny - 1; y++)
                    {
                        for (int x = 1; x < nx - 1; x++)
                        {
                            int i = y * nx + x;
                            if (!g[i]) continue;
                            // Neighbours clockwise from north: P2 … P9.
                            bool p2 = g[i - nx], p3 = g[i - nx + 1], p4 = g[i + 1], p5 = g[i + nx + 1];
                            bool p6 = g[i + nx], p7 = g[i + nx - 1], p8 = g[i - 1], p9 = g[i - nx - 1];
                            int b = (p2 ? 1 : 0) + (p3 ? 1 : 0) + (p4 ? 1 : 0) + (p5 ? 1 : 0) + (p6 ? 1 : 0) + (p7 ? 1 : 0) + (p8 ? 1 : 0) + (p9 ? 1 : 0);
                            if (b < 2 || b > 6) continue;
                            int a = (!p2 && p3 ? 1 : 0) + (!p3 && p4 ? 1 : 0) + (!p4 && p5 ? 1 : 0) + (!p5 && p6 ? 1 : 0)
                                  + (!p6 && p7 ? 1 : 0) + (!p7 && p8 ? 1 : 0) + (!p8 && p9 ? 1 : 0) + (!p9 && p2 ? 1 : 0);
                            if (a != 1) continue;
                            if (pass == 0 ? (p2 && p4 && p6) || (p4 && p6 && p8) : (p2 && p4 && p8) || (p2 && p6 && p8)) continue;
                            remove.Add(i);
                        }
                    }
                    foreach (int i in remove) g[i] = false;
                    if (remove.Count > 0) changed = true;
                }
            }
        }

        /// <summary>
        /// Number of branches at a cell: straight neighbours plus diagonal ones that are not already connected via a straight
        /// neighbour. This way the steps of a slanted line do not count as a junction. 1 is an end, 3 or more a junction.
        /// </summary>
        private static int Branches(bool[] g, int i, int[] ring)
        {
            int count = 0;
            for (int k = 0; k < 8; k += 2)
                if (g[i + ring[k]]) count++;
            for (int k = 1; k < 8; k += 2)
                if (g[i + ring[k]] && !g[i + ring[k - 1]] && !g[i + ring[(k + 1) % 8]]) count++;
            return count;
        }

        /// <summary>Removes branches that start at an end and reach a junction after at most <paramref name="maxLength"/> cells.</summary>
        private static void PruneSpurs(bool[] g, int nx, int maxLength)
        {
            int[] ring = { -nx, -nx + 1, 1, nx + 1, nx, nx - 1, -1, -nx - 1 };
            var ends = new List<int>();
            for (int i = nx + 1; i < g.Length - nx - 1; i++)
                if (g[i] && Branches(g, i, ring) == 1) ends.Add(i);
            foreach (int end in ends)
            {
                var path = new List<int>();
                int current = end, previous = -1;
                bool reachedJunction = false;
                while (path.Count <= maxLength)
                {
                    if (Branches(g, current, ring) >= 3) { reachedJunction = true; break; }
                    path.Add(current);
                    int next = -1;
                    // Straight neighbours before diagonal ones, never back.
                    foreach (int k in new[] { 0, 2, 4, 6, 1, 3, 5, 7 })
                    {
                        int n = current + ring[k];
                        if (g[n] && n != previous && !path.Contains(n)) { next = n; break; }
                    }
                    if (next < 0) break;
                    previous = current;
                    current = next;
                }
                // Shorten only real side branches; a short free-standing piece stays.
                if (reachedJunction)
                    foreach (int i in path) g[i] = false;
            }
        }

        /// <summary>
        /// Traces the skeleton as polylines that are as long as possible: starting at ends, step by step to the next
        /// unvisited neighbour, straight ahead preferred. Branches become polylines of their own that connect at the junction.
        /// </summary>
        private static List<List<int>> Trace(bool[] g, int nx, int ny)
        {
            int[] offsets = { -nx, -nx + 1, 1, nx + 1, nx, nx - 1, -1, -nx - 1 };
            var visited = new bool[g.Length];
            var lines = new List<List<int>>();
            int Unvisited(int i) => offsets.Count(o => g[i + o] && !visited[i + o]);

            // Candidates for starting points: initially all ends, later the neighbours of traced points (branches).
            // Do not search all points again for every polyline; that would be quadratic for large areas.
            var candidates = new Stack<int>();
            for (int i = 0; i < g.Length; i++) if (g[i] && Unvisited(i) <= 1) candidates.Push(i);
            int scan = 0;
            while (true)
            {
                // Start: an end, otherwise any remaining point (closed loop).
                int start = -1;
                while (candidates.Count > 0)
                {
                    int c = candidates.Pop();
                    if (!visited[c] && Unvisited(c) <= 1) { start = c; break; }
                }
                if (start < 0)
                {
                    while (scan < g.Length && (!g[scan] || visited[scan])) scan++;
                    if (scan >= g.Length) break;
                    start = scan;
                }

                var line = new List<int>();
                // If the branch connects to a point already traced, it starts there.
                int anchor = offsets.Select(o => start + o).FirstOrDefault(n => g[n] && visited[n], -1);
                if (anchor >= 0) line.Add(anchor);
                int current = start, direction = -1;
                while (true)
                {
                    visited[current] = true;
                    line.Add(current);
                    foreach (int o in offsets)
                        if (g[current + o] && !visited[current + o]) candidates.Push(current + o);
                    int next = -1, bestScore = int.MinValue;
                    for (int k = 0; k < 8; k++)
                    {
                        int n = current + offsets[k];
                        if (!g[n] || visited[n]) continue;
                        // Straight before slanted before turning; straight neighbours before diagonal ones.
                        int score = (direction < 0 ? 0 : 8 - Math.Min((k - direction + 8) % 8, (direction - k + 8) % 8) * 2) + (k % 2 == 0 ? 1 : 0);
                        if (score > bestScore) { bestScore = score; next = k; }
                    }
                    if (next < 0)
                    {
                        // At the end connect to a neighbour already traced so that no gap remains.
                        int previous = line.Count >= 2 ? line[^2] : -1;
                        int join = offsets.Select(o => current + o).FirstOrDefault(n => g[n] && visited[n] && n != previous && n != line[0], -1);
                        if (join >= 0) line.Add(join);
                        break;
                    }
                    direction = next;
                    current += offsets[next];
                }
                lines.Add(line);
            }
            return lines;
        }

        /// <summary>Douglas-Peucker: removes points that deviate less than <paramref name="tolerance"/> from the chord.</summary>
        private static Path64 Simplify(Path64 points, double tolerance)
        {
            if (points.Count < 3) return points;
            var keep = new bool[points.Count];
            keep[0] = keep[^1] = true;
            var stack = new Stack<(int, int)>();
            stack.Push((0, points.Count - 1));
            while (stack.Count > 0)
            {
                var (a, b) = stack.Pop();
                double best = -1;
                int index = -1;
                for (int i = a + 1; i < b; i++)
                {
                    double d = DistanceToSegment(points[i], points[a], points[b]);
                    if (d > best) { best = d; index = i; }
                }
                if (index >= 0 && best > tolerance)
                {
                    keep[index] = true;
                    stack.Push((a, index));
                    stack.Push((index, b));
                }
            }
            return new Path64(points.Where((p, i) => keep[i]));
        }

        private static double DistanceToSegment(Point64 p, Point64 a, Point64 b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, len = dx * dx + dy * dy;
            double t = len == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len, 0, 1);
            double ex = a.X + t * dx - p.X, ey = a.Y + t * dy - p.Y;
            return Math.Sqrt(ex * ex + ey * ey);
        }
    }
}
