using System;
using System.Collections.Generic;
using System.Linq;

namespace BimTd.Revit
{
    internal struct SheetPaperRect
    {
        internal readonly double Left, Bottom, Right, Top;

        internal SheetPaperRect(double left, double bottom, double right, double top)
        {
            Left = left;
            Bottom = bottom;
            Right = right;
            Top = top;
        }

        internal double Width { get { return Right - Left; } }
        internal double Height { get { return Top - Bottom; } }
        internal double Area { get { return Width * Height; } }
        internal double CenterX { get { return (Left + Right) / 2.0; } }
        internal double CenterY { get { return (Bottom + Top) / 2.0; } }
        internal bool HasArea { get { return Width > 0 && Height > 0; } }

        internal SheetPaperRect Expand(double distance)
        {
            return new SheetPaperRect(Left - distance, Bottom - distance, Right + distance, Top + distance);
        }

        internal SheetPaperRect Intersect(SheetPaperRect other)
        {
            return new SheetPaperRect(Math.Max(Left, other.Left), Math.Max(Bottom, other.Bottom),
                Math.Min(Right, other.Right), Math.Min(Top, other.Top));
        }

        internal SheetPaperRect Union(SheetPaperRect other)
        {
            return new SheetPaperRect(Math.Min(Left, other.Left), Math.Min(Bottom, other.Bottom),
                Math.Max(Right, other.Right), Math.Max(Top, other.Top));
        }

        internal bool Contains(SheetPaperRect other, double tolerance)
        {
            return other.Left >= Left - tolerance && other.Right <= Right + tolerance
                && other.Bottom >= Bottom - tolerance && other.Top <= Top + tolerance;
        }
    }

    internal static class SheetViewPaperLayout
    {
        internal const double Clearance = 2.0 / 304.8;
        internal const double BoundsTolerance = 0.05 / 304.8;
        private const double LineTolerance = 0.7 / 304.8;

        private struct Stroke
        {
            internal double Axis, Start, End;

            internal bool Covers(double start, double end)
            {
                return Start <= start + LineTolerance && End >= end - LineTolerance;
            }
        }

        internal static bool TryReadFrame(SheetPaperRect paper, IList<SheetPaperRect> marks,
            out SheetPaperRect frame, out List<SheetPaperRect> blocked)
        {
            frame = default(SheetPaperRect);
            blocked = new List<SheetPaperRect>();
            if (!paper.HasArea) return false;

            var horizontal = StraightStrokes(marks, true);
            var vertical = StraightStrokes(marks, false);
            double sideMargin = paper.Width * 0.15;
            double endMargin = paper.Height * 0.15;
            var sides = vertical.Where(line => line.End - line.Start >= paper.Height * 0.70).ToList();
            var ends = horizontal.Where(line => line.End - line.Start >= paper.Width * 0.70).ToList();
            var sharedEdgeFrame = default(SheetPaperRect);
            foreach (var left in sides.Where(line => NearEdge(line.Axis, paper.Left, sideMargin)))
            foreach (var right in sides.Where(line => NearEdge(line.Axis, paper.Right, sideMargin)))
            foreach (var bottom in ends.Where(line => NearEdge(line.Axis, paper.Bottom, endMargin)))
            foreach (var top in ends.Where(line => NearEdge(line.Axis, paper.Top, endMargin)))
            {
                if (!left.Covers(bottom.Axis, top.Axis) || !right.Covers(bottom.Axis, top.Axis)
                    || !bottom.Covers(left.Axis, right.Axis) || !top.Covers(left.Axis, right.Axis)) continue;
                // An interior border must have its own edges. The paper border plus a panel divider
                // would otherwise look like a smaller frame with three coincident sides.
                var candidate = new SheetPaperRect(left.Axis, bottom.Axis, right.Axis, top.Axis).Intersect(paper);
                int inset = (left.Axis > paper.Left + LineTolerance ? 1 : 0)
                    + (right.Axis < paper.Right - LineTolerance ? 1 : 0)
                    + (bottom.Axis > paper.Bottom + LineTolerance ? 1 : 0)
                    + (top.Axis < paper.Top - LineTolerance ? 1 : 0);
                if (!candidate.HasArea) continue;
                if (inset > 0 && inset < 3)
                {
                    if (candidate.Area > sharedEdgeFrame.Area) sharedEdgeFrame = candidate;
                    continue;
                }
                if (!frame.HasArea || candidate.Area < frame.Area) frame = candidate;
            }
            if (!frame.HasArea) frame = sharedEdgeFrame;
            if (!frame.HasArea) return false;

            foreach (var mark in marks)
            {
                if (OnFrame(mark, frame)) continue;
                var obstacle = mark.Expand(Clearance).Intersect(frame);
                if (obstacle.HasArea) blocked.Add(obstacle);
            }
            ReservePanels(frame, horizontal, vertical, blocked);
            return true;
        }

        private static bool NearEdge(double value, double edge, double margin)
        {
            return Math.Abs(value - edge) <= margin;
        }

        private static bool OnFrame(SheetPaperRect mark, SheetPaperRect frame)
        {
            return (mark.Height <= LineTolerance && (NearEdge(mark.CenterY, frame.Bottom, LineTolerance)
                    || NearEdge(mark.CenterY, frame.Top, LineTolerance)))
                || (mark.Width <= LineTolerance && (NearEdge(mark.CenterX, frame.Left, LineTolerance)
                    || NearEdge(mark.CenterX, frame.Right, LineTolerance)));
        }

        private static List<Stroke> StraightStrokes(IList<SheetPaperRect> marks, bool horizontal)
        {
            var lines = marks.Where(mark => horizontal ? mark.Height <= LineTolerance && mark.Width > LineTolerance
                    : mark.Width <= LineTolerance && mark.Height > LineTolerance)
                .Select(mark => new Stroke
                {
                    Axis = horizontal ? mark.CenterY : mark.CenterX,
                    Start = horizontal ? mark.Left : mark.Bottom,
                    End = horizontal ? mark.Right : mark.Top
                }).OrderBy(line => line.Axis).ToArray();
            var result = new List<Stroke>();
            for (int first = 0; first < lines.Length;)
            {
                int last = first + 1;
                while (last < lines.Length && lines[last].Axis - lines[first].Axis <= LineTolerance) last++;
                var sameAxis = lines.Skip(first).Take(last - first).OrderBy(line => line.Start).ToArray();
                var merged = sameAxis[0];
                foreach (var line in sameAxis.Skip(1))
                {
                    if (line.Start <= merged.End + LineTolerance)
                    {
                        merged.End = Math.Max(merged.End, line.End);
                        continue;
                    }
                    result.Add(merged);
                    merged = line;
                }
                result.Add(merged);
                first = last;
            }
            return result;
        }

        private static void ReservePanels(SheetPaperRect frame, IList<Stroke> horizontal, IList<Stroke> vertical,
            ICollection<SheetPaperRect> blocked)
        {
            ReserveEdgePanels(frame, horizontal, vertical, false, blocked);
            ReserveEdgePanels(frame, vertical, horizontal, true, blocked);
        }

        private static void ReserveEdgePanels(SheetPaperRect frame, IList<Stroke> parallel, IList<Stroke> perpendicular,
            bool transpose, ICollection<SheetPaperRect> blocked)
        {
            double axisMin = transpose ? frame.Left : frame.Bottom;
            double axisMax = transpose ? frame.Right : frame.Top;
            double acrossMin = transpose ? frame.Bottom : frame.Left;
            double acrossMax = transpose ? frame.Top : frame.Right;
            double maxDepth = (axisMax - axisMin) * 0.40;
            double minDepth = (axisMax - axisMin) * 0.025;
            double minSpan = (acrossMax - acrossMin) * 0.04;
            foreach (var edge in parallel)
            {
                foreach (double outer in new[] { axisMin, axisMax })
                {
                    double depth = Math.Abs(outer - edge.Axis);
                    if (edge.Axis <= axisMin || edge.Axis >= axisMax || depth < minDepth || depth > maxDepth) continue;
                    double start = Math.Min(outer, edge.Axis);
                    double end = Math.Max(outer, edge.Axis);
                    var ends = perpendicular.Where(line => line.Axis >= acrossMin - LineTolerance
                        && line.Axis <= acrossMax + LineTolerance && line.Covers(start, end) && edge.Covers(line.Axis, line.Axis)).ToList();
                    if (ends.Count < 2) continue;
                    double left = ends.Min(line => line.Axis);
                    double right = ends.Max(line => line.Axis);
                    if (right - left < minSpan) continue;
                    var panel = transpose ? new SheetPaperRect(start, left, end, right) : new SheetPaperRect(left, start, right, end);
                    blocked.Add(panel.Expand(Clearance).Intersect(frame));
                }
            }
        }

        internal static bool TryLargestClear(SheetPaperRect frame, IEnumerable<SheetPaperRect> obstacles,
            double minWidth, double minHeight, out SheetPaperRect best)
        {
            best = default(SheetPaperRect);
            if (!frame.HasArea || frame.Width < minWidth || frame.Height < minHeight) return false;
            var blocked = obstacles.Select(obstacle => obstacle.Intersect(frame)).Where(obstacle => obstacle.HasArea).ToArray();
            var xs = blocked.SelectMany(rect => new[] { rect.Left, rect.Right })
                .Concat(new[] { frame.Left, frame.Right }).Distinct().OrderBy(value => value).ToArray();
            var ys = blocked.SelectMany(rect => new[] { rect.Bottom, rect.Top })
                .Concat(new[] { frame.Bottom, frame.Top }).Distinct().OrderBy(value => value).ToArray();
            var events = new List<SweepChange>[xs.Length];
            foreach (var obstacle in blocked)
            {
                int start = Array.BinarySearch(ys, obstacle.Bottom);
                int end = Array.BinarySearch(ys, obstacle.Top);
                AddSweepChange(events, Array.BinarySearch(xs, obstacle.Left), start, end, 1);
                AddSweepChange(events, Array.BinarySearch(xs, obstacle.Right), start, end, -1);
            }

            var differences = new int[ys.Length];
            var widths = new double[ys.Length];
            var stack = new int[ys.Length];
            for (int x = 0; x + 1 < xs.Length; x++)
            {
                if (events[x] != null)
                    foreach (var change in events[x])
                    {
                        differences[change.Start] += change.Step;
                        differences[change.End] -= change.Step;
                    }
                int count = 0;
                double step = xs[x + 1] - xs[x];
                for (int y = 0; y + 1 < ys.Length; y++)
                {
                    count += differences[y];
                    widths[y] = count == 0 ? widths[y] + step : 0;
                }

                // Each bar stores the clear width ending at this column. The stack finds the
                // full vertical span over which that width fits, using the actual paper dimensions.
                int size = 0;
                for (int y = 0; y < ys.Length; y++)
                {
                    while (size > 0 && widths[stack[size - 1]] > widths[y])
                    {
                        double width = widths[stack[--size]];
                        double bottom = ys[size == 0 ? 0 : stack[size - 1] + 1];
                        if (width < minWidth || ys[y] - bottom < minHeight) continue;
                        var candidate = new SheetPaperRect(xs[x + 1] - width, bottom, xs[x + 1], ys[y]);
                        if (candidate.Area > best.Area + BoundsTolerance * BoundsTolerance
                            || (Math.Abs(candidate.Area - best.Area) <= BoundsTolerance * BoundsTolerance
                                && CenterDistance(candidate, frame) < CenterDistance(best, frame)))
                            best = candidate;
                    }
                    stack[size++] = y;
                }
            }
            return best.HasArea;
        }

        private struct SweepChange
        {
            internal int Start, End, Step;
        }

        private static void AddSweepChange(List<SweepChange>[] events, int index, int start, int end, int step)
        {
            if (events[index] == null) events[index] = new List<SweepChange>();
            events[index].Add(new SweepChange { Start = start, End = end, Step = step });
        }

        private static double CenterDistance(SheetPaperRect rect, SheetPaperRect frame)
        {
            double x = rect.CenterX - frame.CenterX;
            double y = rect.CenterY - frame.CenterY;
            return x * x + y * y;
        }
    }
}
