using ClipperLib;
using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Toolpath
{
    using ClipperPolygons = List<List<IntPoint>>;

    public static class OffsetPolyLinesCalculator
    {
        // Muss zur Skalierung im Import passen.
        private const double ClipperUnitsPerMm = 1E5;

        /// <summary>Legt Bahnen außen um die Polygone, zum Freistellen von Kupfer.</summary>
        public static ToolpathSet Negative(IReadOnlyList<Polygon> polygons, float width, int count)
        {
            RequireWidth(width);
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), count, "Die Anzahl darf nicht negativ sein.");
            return ToSortedSet(GetOutwardShells(ToClipper(polygons), Math.Abs(width), count));
        }

        /// <summary>Füllt die Polygone von außen nach innen vollständig.</summary>
        public static ToolpathSet Positive(IReadOnlyList<Polygon> polygons, float width)
        {
            RequireWidth(width);
            return ToSortedSet(GetInwardFill(ToClipper(polygons), Math.Abs(width)));
        }

        /// <summary>
        /// Kontur und Schraffur: <paramref name="contourPasses"/> Bahnen parallel zur Kontur, die erste eine halbe Breite
        /// innen, jede weitere eine Breite weiter innen. Die Fläche innerhalb der letzten Bahn wird mit parallelen Linien im
        /// Abstand <paramref name="spacing"/> × Linienbreite unter <paramref name="angleDegrees"/> schraffiert; jede Linie
        /// endet genau auf dieser Bahn. Teile schmaler als eine Linie bekommen einen Strang auf ihrer Mittellinie.
        /// Mit <paramref name="hatchRest"/> = false nur die Konturbahnen und Stränge: Bei der Fläche um das Kupfer ist das
        /// eine Isolation von <paramref name="contourPasses"/> Linienbreiten.
        /// Fläche für Fläche: erst Kontur, Stränge und Schraffur der einen Fläche, dann die nächste.
        /// </summary>
        public static ToolpathSet Hatch(IReadOnlyList<Polygon> polygons, double width, double angleDegrees, double spacing = 1.0,
            int contourPasses = 1, IProgress<double> progress = null, bool hatchRest = true)
        {
            RequireWidth((float)width);
            if (contourPasses < 1) throw new ArgumentOutOfRangeException(nameof(contourPasses), "Es muss mindestens eine Konturbahn geben.");
            if (spacing <= 0 || spacing > 1) throw new ArgumentOutOfRangeException(nameof(spacing), "Der Linienabstand muss zwischen 0 und 100 % der Linienbreite liegen.");
            double w = Math.Abs(width);
            return PerIsland(ToClipper(polygons), (island, report) => HatchIsland(island, w, contourPasses, angleDegrees, spacing, hatchRest, report), progress);
        }

        private static ToolpathSet HatchIsland(ClipperPolygons area, double w, int contourPasses, double angleDegrees, double spacing, bool hatchRest, Action<double> report)
        {
            var rings = new List<ClipperPolygons>();
            var strands = new ClipperPolygons();
            var hatchParts = new List<ClipperPolygons>();
            FillShells(area, w, rings, strands, contourPasses, hatchRest ? hatchParts : null, report, fillRest: hatchRest);
            if (rings.Count == 0 && strands.Count == 0) return new ToolpathSet();

            var closed = rings.SelectMany(p => p).Where(p => p.Count > 0).ToList();
            var open = new HashSet<List<IntPoint>>(strands.Where(s => s.Count > 0));
            var passes = SortByNearestStart(closed.Concat(open).ToList())
                .Select(p => ToPolyline(p, exact: true, close: !open.Contains(p))).ToList();
            // Innenstücke nacheinander, jeweils das nächstgelegene zuerst.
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
                Outlines = ToPolylines(SortByNearestStart(rings.Count > 0 ? rings[0] : new ClipperPolygons()), exact: true),
                Passes = passes,
            };
        }

        private static double Distance(Point2D a, Point2D b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        /// <summary>
        /// Bahnen von außen nach innen. Mit <paramref name="maxRings"/> endet es nach so vielen Ebenen; die Teilflächen
        /// innerhalb der letzten Bahn, die breiter als eine Linie sind, landen in <paramref name="hatchParts"/>.
        /// Die erste Bahn ist ein runder Versatz: überall genau gleich weit von der Kontur, auch um Ecken, ohne Spitzen.
        /// Ohne <paramref name="fillRest"/> nur die Bahnen und die Stränge, wo nicht einmal die erste Bahn hindurchpasst;
        /// was innerhalb der Bahnen übrig bleibt, bleibt stehen.
        /// </summary>
        private static void FillShells(ClipperPolygons area, double w, List<ClipperPolygons> rings, ClipperPolygons strands,
            int maxRings = int.MaxValue, List<ClipperPolygons> hatchParts = null, Action<double> report = null, bool fillRest = true)
        {
            double half = w / 2 * ClipperUnitsPerMm;
            double reach = half * 1.02;                       // Abdeckung einer Bahn, mit einem Hauch Reserve gegen Rundung
            double hairline = 0.025 * w * ClipperUnitsPerMm;  // darunter bleibt nichts Sichtbares übrig
            double cornerTip = 0.1 * w * ClipperUnitsPerMm;   // Spitze einer rechtwinkligen Ecke: 0,086 Linienbreiten
            double pixel = w / 6 * ClipperUnitsPerMm;          // Raster für die Mittellinie
            double total = Math.Max(AreaOf(area), 1);

            // Erste Bahn an der Kontur. Was sie nicht erreicht, ist schmaler als eine Linie (feine Striche, Ausläufer):
            // Dort läuft ein Strang auf der Mittellinie.
            var ring = PolygonOperations.RoundOffset(area, -half);
            strands.AddRange(ThinStrands(area, ring, w));

            // Nach innen, je Teilfläche: volle Bahn eine Breite weiter innen, solange sie den Rest abdeckt.
            for (int guard = 0; ring.Count > 0 && guard < 100000; guard++)
            {
                // Fortschritt: Anteil der Fläche außerhalb der aktuellen Bahn. Innerhalb der Ebene je Teilfläche
                // anteilig weiter, denn eine große Isolationsfläche ist oft eine einzige Teilfläche.
                double done = 1 - Math.Min(1, AreaOf(ring) / total);
                report?.Invoke(done);
                rings.Add(ring);
                var next = new ClipperPolygons();
                // Je zusammenhängender Fläche innerhalb der Bahn entscheiden.
                foreach (var inside in Components(ring))
                {
                    double insideShare = AreaOf(inside) / total;
                    var rest = PolygonOperations.RoundOffset(inside, -half);
                    if (rest.Count == 0 || Clipper.OffsetPolygons(rest, -hairline, JoinType.jtMiter).Count == 0)
                    {
                        done += insideShare;
                        report?.Invoke(done);
                        continue;
                    }
                    if (Clipper.OffsetPolygons(inside, -1.02 * w * ClipperUnitsPerMm, JoinType.jtMiter).Count == 0)
                    {
                        if (!fillRest)
                        {
                            done += insideShare;
                            report?.Invoke(done);
                            continue;
                        }
                        // Der Rest ist nirgends breiter als eine Bahn: ein durchgehender Strang auf der Mittellinie der
                        // Fläche innerhalb der Bahn deckt ihn ganz ab. Die Mittellinie dieser Fläche reißt nicht ab,
                        // auch wo der Rest selbst an schmalen Stellen in Stücke zerfällt.
                        strands.AddRange(MedialAxis.Compute(inside, pixel, half));
                        done += insideShare;
                        report?.Invoke(done);
                        continue;
                    }
                    if (rings.Count >= maxRings)
                    {
                        // Letzte Umrandung erreicht: Die Schraffur endet genau auf dieser Bahn und deckt alles darin ab.
                        hatchParts?.Add(inside);
                        done += insideShare;
                        report?.Invoke(done);
                        continue;
                    }
                    // Die nächste Bahn eine Breite weiter innen, aus der vorigen mit Gehrung: Die erste Bahn ist rund, ihre
                    // Bögen haben nur flache Knicke und bleiben so Bögen. Rund versetzt bekäme jeder Bogenpunkt erneut
                    // einen Bogen, die Punktzahl wüchse von Bahn zu Bahn (10 Bahnen: Minuten statt Sekunden).
                    var inner = Clipper.OffsetPolygons(inside, -w * ClipperUnitsPerMm, JoinType.jtMiter);
                    // Diese Ebene deckt die Teilfläche bis auf die nächste Bahn ab.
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
                    var significant = Components(gap).Where(g => Clipper.OffsetPolygons(g, -cornerTip, JoinType.jtMiter).Count > 0).ToList();
                    Step(0.5);
                    if (significant.Count > 0)
                    {
                        // Stellenweise zu schmal für die nächste volle Bahn. Ist die Fläche strichförmig (nirgends dicker als
                        // acht Bahnen), ein durchgehender Strang mittig durch sie; in großen Flächen nur durch die schmalen Stellen.
                        // Die dicken Stellen bekommen weiter volle Bahnen, Überlappung mit dem Strang wird in Kauf genommen.
                        if (Clipper.OffsetPolygons(inside, -4 * w * ClipperUnitsPerMm, JoinType.jtMiter).Count == 0)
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
        /// Stränge auf der Mittellinie der Teile, die die Konturbahn nicht erreicht: Striche und Ausläufer schmaler als
        /// eine Linie. Spitzen rechtwinkliger Außenecken bleiben frei, sonst würde die Ecke nach außen überbelichtet.
        /// </summary>
        private static ClipperPolygons ThinStrands(ClipperPolygons area, ClipperPolygons ring, double w)
        {
            double half = w / 2 * ClipperUnitsPerMm;
            double reach = half * 1.02;
            double hairline = 0.025 * w * ClipperUnitsPerMm;
            double cornerTip = 0.1 * w * ClipperUnitsPerMm;
            var strands = new ClipperPolygons();
            // Hier mit Clippers feiner Rundung: Mit gröberen Bögen zerfallen die Reste in spitzen Ecken in Splitter, die
            // der Filter unten verwirft, und der Strang in der Spitze fehlt. Der Schritt läuft nur einmal je Fläche.
            var thin = ring.Count == 0 ? area : Subtract(area, Clipper.OffsetPolygons(ring, reach, JoinType.jtRound));
            foreach (var piece in Components(thin))
            {
                if (Clipper.OffsetPolygons(piece, -hairline, JoinType.jtMiter).Count == 0) continue;
                if (ring.Count > 0 && Clipper.OffsetPolygons(piece, -cornerTip, JoinType.jtMiter).Count == 0
                    && Math.Abs(piece.Sum(p => Clipper.Area(p))) < 0.2 * w * w * ClipperUnitsPerMm * ClipperUnitsPerMm)
                    continue;
                strands.AddRange(MedialAxis.Compute(piece, w / 6 * ClipperUnitsPerMm, half));
            }
            return strands;
        }

        private static ClipperPolygons Union(ClipperPolygons a, ClipperPolygons b)
        {
            var clipper = new Clipper();
            clipper.AddPolygons(a, PolyType.ptSubject);
            clipper.AddPolygons(b, PolyType.ptClip);
            var result = new ClipperPolygons();
            clipper.Execute(ClipType.ctUnion, result, PolyFillType.pftNonZero, PolyFillType.pftNonZero);
            return result;
        }
        /// <summary>
        /// Parallele Linien, exakt an der Fläche geschnitten (gerade/ungerade), im Zickzack. Streifenweise statt zeilenweise:
        /// Liegen in einer Zeile mehrere Stücke (links und rechts eines Pads), wird erst ein zusammenhängender Streifen
        /// Zeile für Zeile bis zu seinem Ende gefahren, dann der nächste. Sonst spränge der Laser in jeder Zeile hin und her.
        /// </summary>
        private static List<Polyline> HatchLines(ClipperPolygons region, double spacingMm, double angleDegrees)
        {
            var result = new List<Polyline>();
            if (region.Count == 0) return result;
            double a = angleDegrees * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
            var rows = HatchRows(region, spacingMm, cos, sin);
            var done = rows.Select(r => new bool[r.Segments.Count]).ToArray();
            int remaining = rows.Sum(r => r.Segments.Count);

            // Lage im gedrehten System: Zeile, x der aktuellen Position.
            int row = -1, dir = 1;
            double x = double.NegativeInfinity, y = double.NegativeInfinity;
            (double X0, double X1) last = default;
            while (remaining > 0)
            {
                int nextRow = -1, nextSeg = -1;
                if (row >= 0)
                {
                    // Im Streifen bleiben: ein Stück der Nachbarzeile, das sich mit dem letzten Stück überlappt.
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
                    // Streifen zu Ende: zum nächstgelegenen offenen Stück springen.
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
                // Am näheren Ende beginnen.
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

        /// <summary>Schnittstücke je Zeile im gedrehten System, in dem die Linien waagerecht liegen.</summary>
        private static List<(double Y, List<(double X0, double X1)> Segments)> HatchRows(ClipperPolygons region, double spacingMm, double cos, double sin)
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
        /// Bearbeitet Fläche für Fläche (Umriss mit seinen Löchern), jede vollständig, bevor es zur nächsten geht.
        /// Die nächste ist jeweils die, deren erste Bahn am nächsten an der letzten Position beginnt: wenig Leerfahrt.
        /// Meldet den Fortschritt als Anteil 0…1 der schon bearbeiteten Fläche. Das ist nur
        /// eine Schätzung: Die Rechenzeit einer Fläche hängt auch von ihrer Form ab.
        /// </summary>
        private static ToolpathSet PerIsland(ClipperPolygons area, Func<ClipperPolygons, Action<double>, ToolpathSet> fill, IProgress<double> progress = null)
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

        /// <summary>Einzelne Flächen: jeder Umriss mit genau den Löchern, die direkt in ihm liegen. Inseln in Löchern sind eigene Flächen.</summary>
        private static List<ClipperPolygons> Islands(ClipperPolygons area)
        {
            var clipper = new Clipper();
            clipper.AddPolygons(area, PolyType.ptSubject);
            var tree = new PolyTree();
            clipper.Execute(ClipType.ctUnion, tree, PolyFillType.pftNonZero, PolyFillType.pftNonZero);
            var islands = new List<ClipperPolygons>();
            void Visit(PolyNode node)
            {
                foreach (var child in node.Childs)
                {
                    if (child.IsHole)
                    {
                        Visit(child);
                        continue;
                    }
                    var island = new ClipperPolygons { child.Contour };
                    island.AddRange(child.Childs.Where(h => h.IsHole).Select(h => h.Contour));
                    islands.Add(island);
                    foreach (var hole in child.Childs.Where(h => h.IsHole)) Visit(hole);
                }
            }
            Visit(tree);
            return islands;
        }

        /// <summary>Zerlegt Polygone in zusammenhängende Teilflächen, jede mit ihren Löchern.</summary>
        private static IEnumerable<ClipperPolygons> Components(ClipperPolygons polygons)
        {
            if (polygons.Count == 0) yield break;
            if (polygons.Count(p => Clipper.Orientation(p)) == 1)
            {
                yield return polygons;
                yield break;
            }
            // In einem Durchgang über den Polygonbaum, nicht je Umriss die ganze Fläche schneiden: Bei Tausenden kleiner
            // Lückenstücke einer großen Isolationsfläche wäre das quadratisch und dauerte Minuten.
            foreach (var island in Islands(polygons))
                yield return island;
        }
        /// <summary>Fläche in Clipper-Einheiten², Löcher abgezogen.</summary>
        private static double AreaOf(ClipperPolygons polygons) => Math.Abs(polygons.Sum(p => Clipper.Area(p)));

        private static ClipperPolygons Intersect(ClipperPolygons subject, ClipperPolygons clip)
        {
            var clipper = new Clipper();
            clipper.AddPolygons(subject, PolyType.ptSubject);
            clipper.AddPolygons(clip, PolyType.ptClip);
            var result = new ClipperPolygons();
            clipper.Execute(ClipType.ctIntersection, result, PolyFillType.pftNonZero, PolyFillType.pftNonZero);
            return result;
        }

        private static ClipperPolygons Subtract(ClipperPolygons subject, ClipperPolygons clip)
        {
            var clipper = new Clipper();
            clipper.AddPolygons(subject, PolyType.ptSubject);
            clipper.AddPolygons(clip, PolyType.ptClip);
            var result = new ClipperPolygons();
            clipper.Execute(ClipType.ctDifference, result, PolyFillType.pftNonZero, PolyFillType.pftNonZero);
            return result;
        }

        private static void RequireWidth(float width)
        {
            if (width == 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Die Linienbreite darf nicht 0 sein.");
        }

        private static ToolpathSet ToSortedSet(List<ClipperPolygons> shells, bool exact = false)
        {
            if (shells.Count == 0) return new ToolpathSet();
            ClipperPolygons passes = SortByNearestStart(shells.SelectMany(p => p).ToList());
            ClipperPolygons outlines = SortByNearestStart(shells.First());
            return new ToolpathSet { Outlines = ToPolylines(outlines, exact), Passes = ToPolylines(passes, exact) };
        }

        private static List<ClipperPolygons> GetOutwardShells(ClipperPolygons polygons, float width, int count)
        {
            var shells = new List<ClipperPolygons>();
            double offset = width * ClipperUnitsPerMm;
            for (int i = 0; i < count && polygons.Count > 0; i++)
            {
                polygons = Clipper.OffsetPolygons(polygons, offset, JoinType.jtMiter);
                if (polygons.Count == 0) break;
                shells.Add(polygons);
            }
            return shells;
        }

        private static List<ClipperPolygons> GetInwardFill(ClipperPolygons polygons, float width)
        {
            var shells = new List<ClipperPolygons>();
            if (polygons.Count == 0) return shells;

            double offset = -width * ClipperUnitsPerMm;
            // Eine nach innen schrumpfende Fläche ist spätestens nach der halben Ausdehnung leer.
            // Die Grenze schützt nur vor einer Endlosschleife, im Normalfall wird sie nicht erreicht.
            int maxSteps = (int)Math.Ceiling(LargestExtent(polygons) / 2 / -offset) + 2;
            while (true)
            {
                polygons = Clipper.OffsetPolygons(polygons, offset, JoinType.jtMiter);
                if (polygons.Count == 0) return shells;
                if (shells.Count >= maxSteps)
                    throw new InvalidOperationException("Die Fläche wird beim Füllen nicht kleiner.");
                shells.Add(polygons);
            }
        }

        private static double LargestExtent(ClipperPolygons polygons)
        {
            var points = polygons.SelectMany(p => p).ToList();
            return Math.Max(
                points.Max(p => p.X) - points.Min(p => p.X),
                points.Max(p => p.Y) - points.Min(p => p.Y));
        }

        private static ClipperPolygons SortByNearestStart(ClipperPolygons polygons)
        {
            var remaining = polygons.Where(p => p.Count > 0).ToList();
            var sorted = new ClipperPolygons(remaining.Count);
            var position = new IntPoint();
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

        private static double Distance(IntPoint a, IntPoint b)
        {
            return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        }

        private static ClipperPolygons ToClipper(IReadOnlyList<Polygon> polygons)
        {
            return polygons
                .Select(p => p.Points
                    .Select(v => new IntPoint((long)Math.Round(v.X * ClipperUnitsPerMm), (long)Math.Round(v.Y * ClipperUnitsPerMm)))
                    .ToList())
                .ToList();
        }

        private static List<Polyline> ToPolylines(ClipperPolygons polygons, bool exact)
        {
            return polygons.Select(p => ToPolyline(p, exact)).ToList();
        }

        private static Polyline ToPolyline(List<IntPoint> polygon, bool exact, bool close = true)
        {
            // Die Division über float entspricht dem bisherigen Verhalten von Negative und Positive und bestimmt
            // dort die Werte im G-Code. Siehe TODO.md: Sie kostet bei 100 mm rund 8 µm Genauigkeit.
            // Neue Verfahren rechnen genau.
            var points = polygon.Select(p => exact
                    ? new Point2D(p.X / ClipperUnitsPerMm, p.Y / ClipperUnitsPerMm)
                    : new Point2D(p.X / 100000.0f, p.Y / 100000.0f))
                .ToList();
            if (close && points.Count > 0 && points[^1] != points[0]) points.Add(points[0]);
            return new Polyline(points);
        }
    }
}
