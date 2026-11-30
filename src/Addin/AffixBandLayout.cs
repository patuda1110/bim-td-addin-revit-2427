using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace BimTd.Revit
{
    internal static class AffixBandLayout
    {
        internal static Dictionary<int, TBand> PairRanges<TRange, TBand>(IList<TRange> prefixes, IList<TRange> suffixes,
            Func<TRange, int> firstRow, Func<TRange, TRange, TBand> makeBand) where TRange : class
        {
            var bands = new Dictionary<int, TBand>();
            for (int index = 0; index < Math.Max(prefixes.Count, suffixes.Count); index++)
            {
                var prefix = index < prefixes.Count ? prefixes[index] : null;
                var suffix = index < suffixes.Count ? suffixes[index] : null;
                int start = prefix == null ? firstRow(suffix) : firstRow(prefix);
                if (suffix != null) start = Math.Min(start, firstRow(suffix));
                bands.Add(start, makeBand(prefix, suffix));
            }
            return bands;
        }
    }

    internal sealed class AffixHeaderPanel : Panel
    {
        protected override Size MeasureOverride(Size available)
        {
            var prefix = InternalChildren[0];
            var suffix = InternalChildren[1];
            var natural = new Size(Double.PositiveInfinity, available.Height);
            prefix.Measure(natural);
            suffix.Measure(natural);
            if (prefix.DesiredSize.Width + suffix.DesiredSize.Width > available.Width)
            {
                // Keep a short label at its natural width while the longer label wraps.
                double prefixWidth = Math.Min(prefix.DesiredSize.Width,
                    Math.Max(available.Width / 2, available.Width - suffix.DesiredSize.Width));
                prefix.Measure(new Size(prefixWidth, available.Height));
                suffix.Measure(new Size(available.Width - prefixWidth, available.Height));
            }
            return new Size(prefix.DesiredSize.Width + suffix.DesiredSize.Width,
                Math.Max(prefix.DesiredSize.Height, suffix.DesiredSize.Height));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double left = 0;
            foreach (UIElement child in InternalChildren)
            {
                double width = child.DesiredSize.Width;
                child.Arrange(new Rect(left, 0, width, finalSize.Height));
                left += width;
            }
            return finalSize;
        }
    }
}
