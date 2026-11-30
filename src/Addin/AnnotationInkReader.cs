using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Media = System.Windows.Media;
using RevitException = Autodesk.Revit.Exceptions.ApplicationException;

namespace BimTd.Revit
{
    internal sealed class AnnotationInk
    {
        internal readonly ElementId Id;
        internal readonly string Label;
        internal readonly XYZ[] Corners;
        internal readonly bool Estimated;

        internal AnnotationInk(ElementId id, string label, XYZ[] corners, bool estimated)
        {
            Id = id;
            Label = label;
            Corners = corners;
            Estimated = estimated;
        }
    }

    internal static class AnnotationInkReader
    {
        internal static IList<AnnotationInk> Read(Document document, View view, Element element, bool useActiveViewBounds)
        {
            var output = new List<AnnotationInk>();
            var scale = view is ViewSheet ? 1 : Math.Max(1, view.Scale);
            var boundsView = useActiveViewBounds ? view : null;
            try
            {
                var note = element as TextNote;
                var dimension = element as Dimension;
                var tag = element as IndependentTag;
                var spatial = element as SpatialElementTag;
                if (note != null) ReadNote(note, scale, output);
                else if (dimension != null) ReadDimension(view, dimension, scale, output);
                else if (tag != null && IsTag(tag))
                    ReadTag(document, view, tag, tag.TagHeadPosition, Safe(() => tag.TagText, tag.IsOrphaned ? "?" : ""),
                        tag.HasLeader, TagAngle(tag.TagOrientation.ToString(), () => tag.RotationAngle), scale, boundsView, output);
                else if (spatial != null)
                    ReadTag(document, view, spatial, spatial.TagHeadPosition,
                        Safe(() => spatial.TagText, spatial.IsOrphaned ? "?" : ""), spatial.HasLeader,
                        TagAngle(spatial.TagOrientation.ToString(), () => spatial.RotationAngle), scale, boundsView, output);
            }
            catch (RevitException) { }
            if (output.Count == 0) ReadGraphic(view, element, scale, boundsView, output);
            return output;
        }

        static void ReadGraphic(View view, Element element, int scale, View boundsView, ICollection<AnnotationInk> output)
        {
            var category = element.Category;
            if (category == null) return;
            var label = Label(category.Name, element.Name ?? "");
            var curve = element as CurveElement;
            if (curve != null)
            {
                // Use narrow strips so a diagonal or curved detail line does not fill its bounding rectangle.
                var points = curve.GeometryCurve.Tessellate();
                double width = 0.35 / 304.8 * scale;
                for (int index = 1; index < points.Count; index++)
                {
                    var direction = points[index] - points[index - 1];
                    var planar = direction - view.ViewDirection * direction.DotProduct(view.ViewDirection);
                    if (planar.GetLength() < 1e-8) continue;
                    var right = planar.Normalize();
                    var up = view.ViewDirection.CrossProduct(right).Normalize();
                    Add(output, element.Id, label, points[index - 1], right, up, 0, -width / 2,
                        planar.GetLength(), width, true);
                }
                return;
            }

            using (var bounds = element.get_BoundingBox(boundsView))
            {
                if (bounds == null) return;
                XYZ right = view.RightDirection, up = view.UpDirection;
                var points = (from x in new[] { bounds.Min.X, bounds.Max.X }
                              from y in new[] { bounds.Min.Y, bounds.Max.Y }
                              from z in new[] { bounds.Min.Z, bounds.Max.Z }
                              select bounds.Transform.OfPoint(new XYZ(x, y, z))).ToArray();
                var center = bounds.Transform.OfPoint((bounds.Min + bounds.Max) / 2);
                double width = points.Max(point => point.DotProduct(right)) - points.Min(point => point.DotProduct(right));
                double height = points.Max(point => point.DotProduct(up)) - points.Min(point => point.DotProduct(up));
                Add(output, element.Id, label, center, right, up, -width / 2, -height / 2, width, height, true);
            }
        }

        static bool IsTag(IndependentTag tag)
        {
            var category = tag.Category;
            return category != null && (category.IsTagCategory || category.Id == new ElementId(BuiltInCategory.OST_KeynoteTags));
        }

        static void ReadNote(TextNote note, int scale, ICollection<AnnotationInk> output)
        {
            if (string.IsNullOrWhiteSpace(note.Text)) return;
            // Coord is the top edge of the text content. Width and Height are paper-space feet.
            var width = note.Width * scale;
            var height = note.Height * scale;
            var left = note.HorizontalAlignment == HorizontalTextAlignment.Left ? 0
                : note.HorizontalAlignment == HorizontalTextAlignment.Center ? -width / 2 : -width;
            Add(output, note.Id, Label("Text", note.Text), note.Coord, note.BaseDirection, note.UpDirection,
                left, -height, width, height, false);
        }

        static void ReadDimension(View view, Dimension dim, int scale, ICollection<AnnotationInk> output)
        {
            var type = dim.DimensionType;
            var style = TextStyle.Read(type, null, false);
            var spot = dim as SpotDimension;
            if (dim.NumberOfSegments > 0 && spot == null)
            {
                int index = 0;
                foreach (DimensionSegment segment in dim.Segments)
                {
                    index++;
                    try
                    {
                        var position = Safe(() => segment.TextPosition, null);
                        var anchor = position ?? segment.Origin;
                        var text = DimensionText(segment.ValueOverride, segment.ValueString, segment.Prefix, segment.Suffix);
                        ReadDimensionLabel(view, dim, style, text, segment.Above, segment.Below, anchor, position == null,
                            "Dimension " + index.ToString(CultureInfo.InvariantCulture), scale, output);
                    }
                    catch (RevitException) { }
                }
                return;
            }

            var head = Safe(() => dim.TextPosition, null);
            var value = Safe(() => dim.ValueString, "");
            if (spot != null)
            {
                value = SpotValue(spot);
                if (head == null && Safe(() => spot.LeaderHasShoulder, false)) head = Safe(() => spot.LeaderShoulderPosition, null);
                if (head == null || string.IsNullOrWhiteSpace(value)) return;
            }
            var label = DimensionText(Safe(() => dim.ValueOverride, ""), value, Safe(() => dim.Prefix, ""),
                Safe(() => dim.Suffix, ""));
            ReadDimensionLabel(view, dim, style, label, Safe(() => dim.Above, ""), Safe(() => dim.Below, ""),
                head ?? Safe(() => dim.Origin, null), head == null, spot == null ? "Dimension" : "Spot Dimension", scale, output);
        }

        static string SpotValue(SpotDimension spot)
        {
            string upper = ParameterText(spot.get_Parameter(BuiltInParameter.SPOT_ELEV_SINGLE_OR_UPPER_VALUE));
            if (string.IsNullOrWhiteSpace(upper))
                upper = ParameterText(spot.get_Parameter(BuiltInParameter.SPOT_ELEV_TOP_VALUE));
            var lower = ParameterText(spot.get_Parameter(BuiltInParameter.SPOT_ELEV_LOWER_VALUE));
            return string.IsNullOrWhiteSpace(lower) || lower == upper ? upper : upper + "\n" + lower;
        }

        static string ParameterText(Parameter parameter)
        {
            if (parameter == null || !parameter.HasValue) return "";
            return parameter.StorageType == StorageType.String ? parameter.AsString() : parameter.AsValueString();
        }

        static string DimensionText(string replacement, string value, string prefix, string suffix)
        {
            var text = string.IsNullOrEmpty(replacement) ? value : replacement;
            if (string.IsNullOrWhiteSpace(text)) return "";
            if (!string.IsNullOrEmpty(prefix) && !text.StartsWith(prefix, StringComparison.Ordinal)) text = prefix + text;
            if (!string.IsNullOrEmpty(suffix) && !text.EndsWith(suffix, StringComparison.Ordinal)) text += suffix;
            return text;
        }

        static void ReadDimensionLabel(View view, Dimension dimension, TextStyle style, string value, string above, string below,
            XYZ anchor, bool fromLine, string kind, int scale, ICollection<AnnotationInk> output)
        {
            if (anchor == null) return;
            var lines = string.Join("\n", new[] { above, value, below }.Where(text => !string.IsNullOrWhiteSpace(text)));
            if (lines.Length == 0) return;
            XYZ right = view.RightDirection;
            if (!(dimension is SpotDimension))
            {
                var curve = Safe(() => dimension.Curve, null);
                var line = curve as Line;
                var arc = curve as Arc;
                if (line != null) right = line.Direction;
                else if (arc != null) right = view.ViewDirection.CrossProduct(anchor - arc.Center);
            }
            right = InView(view, right);
            if (right.DotProduct(view.RightDirection) < -0.00001 ||
                Math.Abs(right.DotProduct(view.RightDirection)) < 0.00001 && right.DotProduct(view.UpDirection) < 0)
                right = right.Negate();
            var up = view.ViewDirection.CrossProduct(right).Normalize();
            if (up.DotProduct(view.UpDirection) < -0.00001) up = up.Negate();

            var size = style.Measure(lines, scale);
            var lineHeight = style.Measure("M", scale).Height;
            var rowOffset = (LineCount(above) - LineCount(below)) * lineHeight / 2;
            if (fromLine)
            {
                var gap = Number(dimension.DimensionType, BuiltInParameter.TEXT_DIST_TO_LINE, 0.5 / 304.8);
                rowOffset += gap * scale + lineHeight / 2;
            }
            Add(output, dimension.Id, Label(kind, lines), anchor, right, up, -size.Width / 2, rowOffset - size.Height / 2,
                size.Width, size.Height, true);
        }

        static int LineCount(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? 0 : text.Count(character => character == '\n') + 1;
        }

        static XYZ InView(View view, XYZ direction)
        {
            var inPlane = direction - view.ViewDirection.Multiply(direction.DotProduct(view.ViewDirection));
            return inPlane.GetLength() > 0.0000001 ? inPlane.Normalize() : view.RightDirection;
        }

        static double TagAngle(string orientation, Func<double> angle)
        {
            var rotation = Safe(angle, 0.0);
            if (Math.Abs(rotation) > 0.0000001) return rotation;
            return orientation == "Vertical" ? Math.PI / 2 : 0;
        }

        static void ReadTag(Document document, View view, Element tag, XYZ head, string text, bool hasLeader,
            double angle, int scale, View boundsView, ICollection<AnnotationInk> output)
        {
            if (head == null || string.IsNullOrWhiteSpace(text)) return;
            var style = TextStyle.Read(document.GetElement(tag.GetTypeId()), tag, true);
            var size = style.Measure(text, scale);
            var category = tag.Category;
            var label = Label(category == null ? "Tag" : category.Name, text);
            var right = view.RightDirection.Multiply(Math.Cos(angle)) + view.UpDirection.Multiply(Math.Sin(angle));
            var up = view.UpDirection.Multiply(Math.Cos(angle)) - view.RightDirection.Multiply(Math.Sin(angle));
            if (!hasLeader && Math.Abs(Math.Sin(2 * angle)) < 0.00001 &&
                TryTagBounds(tag, boundsView, head, right, up, size, label, output)) return;
            Add(output, tag.Id, label, head, right, up, -size.Width / 2, -size.Height / 2, size.Width, size.Height, true);
        }

        static bool TryTagBounds(Element tag, View view, XYZ head, XYZ right, XYZ up, System.Windows.Size size, string label,
            ICollection<AnnotationInk> output)
        {
            using (var bounds = tag.get_BoundingBox(view))
            {
                if (bounds == null) return false;
                var points = from x in new[] { bounds.Min.X, bounds.Max.X }
                             from y in new[] { bounds.Min.Y, bounds.Max.Y }
                             from z in new[] { bounds.Min.Z, bounds.Max.Z }
                             select bounds.Transform.OfPoint(new XYZ(x, y, z)) - head;
                var corners = points.ToArray();
                var minX = corners.Min(point => point.DotProduct(right));
                var minY = corners.Min(point => point.DotProduct(up));
                var maxX = corners.Max(point => point.DotProduct(right));
                var maxY = corners.Max(point => point.DotProduct(up));
                // A label box is useful only when it stays close to its head and plausible text size.
                if (minX > size.Width || maxX < -size.Width || minY > size.Height || maxY < -size.Height ||
                    maxX - minX > size.Width * 2.2 || maxY - minY > size.Height * 2.2)
                    return false;
                return Add(output, tag.Id, label, head, right, up, minX, minY, maxX - minX, maxY - minY, true);
            }
        }

        static string Label(string kind, string text)
        {
            var caption = string.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            if (caption.Length > 48) caption = caption.Substring(0, 47) + "\u2026";
            return caption.Length == 0 ? kind : kind + " \u00b7 " + caption;
        }

        static bool Add(ICollection<AnnotationInk> results, ElementId id, string label, XYZ anchor, XYZ x, XYZ y,
            double left, double bottom, double width, double height, bool estimated)
        {
            if (!(width > 0.0000001 && height > 0.0000001) || double.IsInfinity(width) || double.IsInfinity(height))
                return false;
            var first = anchor + x.Multiply(left) + y.Multiply(bottom);
            var horizontal = x.Multiply(width);
            var vertical = y.Multiply(height);
            results.Add(new AnnotationInk(id, label, new[] { first, first + horizontal, first + horizontal + vertical, first + vertical },
                estimated));
            return true;
        }

        static T Safe<T>(Func<T> read, T fallback)
        {
            try { return read(); }
            catch (RevitException) { return fallback; }
        }

        static double Number(Element element, BuiltInParameter id, double fallback)
        {
            var parameter = element == null ? null : element.get_Parameter(id);
            return parameter == null || parameter.StorageType != StorageType.Double || !parameter.HasValue
                ? fallback : parameter.AsDouble();
        }

        sealed class TextStyle
        {
            readonly Media.Typeface typeface;
            readonly double emFeet;
            readonly double widthFactor;

            TextStyle(Media.Typeface typeface, double emFeet, double widthFactor)
            {
                this.typeface = typeface;
                this.emFeet = emFeet;
                this.widthFactor = widthFactor;
            }

            internal static TextStyle Read(Element type, Element instance, bool capHeight)
            {
                var font = type == null ? null : type.get_Parameter(BuiltInParameter.TEXT_FONT);
                var family = font == null || font.StorageType != StorageType.String ? "" : font.AsString();
                var fontName = string.IsNullOrWhiteSpace(family) ? "Arial" : family;
                var bold = type == null ? null : type.get_Parameter(BuiltInParameter.TEXT_STYLE_BOLD);
                var italic = type == null ? null : type.get_Parameter(BuiltInParameter.TEXT_STYLE_ITALIC);
                var typeface = new Media.Typeface(new Media.FontFamily(fontName),
                    italic != null && italic.StorageType == StorageType.Integer && italic.AsInteger() != 0
                        ? System.Windows.FontStyles.Italic : System.Windows.FontStyles.Normal,
                    bold != null && bold.StorageType == StorageType.Integer && bold.AsInteger() != 0
                        ? System.Windows.FontWeights.Bold : System.Windows.FontWeights.Normal, System.Windows.FontStretches.Normal);
                var size = Number(type, BuiltInParameter.TEXT_SIZE, Number(instance, BuiltInParameter.TEXT_SIZE, 2.5 / 304.8));
                var width = Number(type, BuiltInParameter.TEXT_WIDTH_SCALE, 1);
                Media.GlyphTypeface glyph;
                var ratio = typeface.TryGetGlyphTypeface(out glyph) ? (capHeight ? glyph.CapsHeight : glyph.Baseline) : 0.8;
                return new TextStyle(typeface, Math.Max(size, 0.5 / 304.8) / Math.Max(ratio, 0.25), width > 0 ? width : 1);
            }

            internal System.Windows.Size Measure(string text, int scale)
            {
                const double sampleSize = 64;
                var shaped = new Media.FormattedText(text, CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight,
                    typeface, sampleSize, Media.Brushes.Black, 1);
                var factor = emFeet * scale / sampleSize;
                return new System.Windows.Size(shaped.Width * factor * widthFactor, shaped.Height * factor);
            }
        }
    }
}
