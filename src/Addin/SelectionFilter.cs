using System;
using System.Collections.Generic;

namespace BimTd.Revit
{
    internal enum SelectionFieldKind { Choice, Text, Number }
    internal enum SelectionComparison { Equal, NotEqual, Contains, DoesNotContain, StartsWith, EndsWith, Greater, GreaterOrEqual, Less, LessOrEqual, IsEmpty, HasValue }
    internal sealed class SelectionField
    {
        public string Key, Label, UnitHint = null;
        public SelectionFieldKind Kind;
        public bool IsInteger = false;
        public string AliasOf = null;
        public string FilterKey { get { return AliasOf ?? Key; } }
        public override string ToString() { return Label; }
    }
    internal sealed class SelectionValue
    {
        public string Key, Text;
        public double? Number;
        public bool HasValue;
        public override string ToString() { return Text; }
    }
    internal sealed class SelectionRecord
    {
        public string Id, Label;
        public string Category
        {
            get
            {
                var value = Get("category");
                return value == null ? "" : value.Text;
            }
        }
        private readonly Func<string, SelectionValue> resolver;
        private readonly Dictionary<string, SelectionValue> cache = new Dictionary<string, SelectionValue>(StringComparer.Ordinal);
        public SelectionRecord(string id, string label, Func<string, SelectionValue> resolver)
        {
            if (resolver == null) throw new ArgumentNullException("resolver");
            Id = id;
            Label = label;
            this.resolver = resolver;
        }
        public SelectionValue Get(string fieldKey)
        {
            if (fieldKey == null) throw new ArgumentNullException("fieldKey");
            SelectionValue value;
            if (!cache.TryGetValue(fieldKey, out value))
            {
                value = resolver(fieldKey);
                cache.Add(fieldKey, value);
            }
            return value;
        }
    }
    internal sealed class SelectionRule
    {
        public string FieldKey = null, ChoiceKey, Text;
        public SelectionComparison Comparison;
        public double? Number;
    }
    internal static class SelectionFilter
    {
        public static string Validate(SelectionField field, SelectionRule rule)
        {
            if (field == null || string.IsNullOrEmpty(field.Key)) return "Choose a property.";
            if (rule == null) return "Complete the filter rule.";
            if (!string.IsNullOrEmpty(rule.FieldKey) && !string.Equals(rule.FieldKey, field.Key, StringComparison.Ordinal)) return "The rule does not match this property.";
            if (!Enum.IsDefined(typeof(SelectionComparison), rule.Comparison)) return "Choose a valid comparison.";
            if (field.Kind == SelectionFieldKind.Choice)
            {
                if (rule.Comparison != SelectionComparison.Equal) return "Choice properties support Equals only.";
                return string.IsNullOrEmpty(rule.ChoiceKey) ? "Choose a value." : null;
            }
            if (field.Kind != SelectionFieldKind.Text && field.Kind != SelectionFieldKind.Number) return "Choose a valid property type.";
            if (rule.Comparison == SelectionComparison.IsEmpty || rule.Comparison == SelectionComparison.HasValue) return null;
            if (field.Kind == SelectionFieldKind.Number)
            {
                if (rule.Comparison != SelectionComparison.Equal && rule.Comparison != SelectionComparison.NotEqual &&
                    rule.Comparison != SelectionComparison.Greater && rule.Comparison != SelectionComparison.GreaterOrEqual &&
                    rule.Comparison != SelectionComparison.Less && rule.Comparison != SelectionComparison.LessOrEqual) return "Choose a numeric comparison.";
                if (!rule.Number.HasValue || !IsFinite(rule.Number.Value)) return "Enter a finite number in the property units.";
                double number = rule.Number.Value;
                if (field.IsInteger && (number != Math.Truncate(number) || number < Int32.MinValue || number > Int32.MaxValue))
                    return "Enter a whole number within the integer range.";
                return null;
            }
            if (rule.Comparison != SelectionComparison.Equal && rule.Comparison != SelectionComparison.NotEqual &&
                rule.Comparison != SelectionComparison.Contains && rule.Comparison != SelectionComparison.DoesNotContain &&
                rule.Comparison != SelectionComparison.StartsWith && rule.Comparison != SelectionComparison.EndsWith) return "Choose a text comparison.";
            long id;
            if (field.Key == "element-id" && !Int64.TryParse(rule.Text, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out id))
                return "Enter digits for the Element ID.";
            return string.IsNullOrWhiteSpace(rule.Text) ? "Enter a text value, or choose Is Empty." : null;
        }
        public static IList<SelectionRecord> Apply(IEnumerable<SelectionRecord> records, SelectionField field, SelectionRule rule)
        {
            string error = Validate(field, rule);
            if (error != null) throw new ArgumentException(error, "rule");
            if (records == null) throw new ArgumentNullException("records");
            var result = new List<SelectionRecord>();
            foreach (SelectionRecord record in records)
                if (record != null && Matches(record.Get(field.Key), field, rule)) result.Add(record);
            return result;
        }
        public static IList<SelectionValue> Choices(IEnumerable<SelectionRecord> records, SelectionField field)
        {
            if (records == null) throw new ArgumentNullException("records");
            if (field == null || string.IsNullOrEmpty(field.Key)) throw new ArgumentException("Choose a property.", "field");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<SelectionValue>();
            foreach (SelectionRecord record in records)
            {
                if (record == null) continue;
                SelectionValue value = record.Get(field.Key);
                if (value != null && value.HasValue && !string.IsNullOrEmpty(value.Key) && seen.Add(value.Key)) result.Add(value);
            }
            result.Sort(delegate(SelectionValue a, SelectionValue b) {
                int labelOrder = StringComparer.OrdinalIgnoreCase.Compare(a.Text, b.Text);
                return labelOrder != 0 ? labelOrder : StringComparer.Ordinal.Compare(a.Key, b.Key);
            });
            return result;
        }
        private static bool IsFinite(double value) { return !double.IsNaN(value) && !double.IsInfinity(value); }
        private static bool HasContent(SelectionValue value, SelectionField field)
        {
            if (value == null || !value.HasValue) return false;
            return field.Kind == SelectionFieldKind.Number
                ? value.Number.HasValue && IsFinite(value.Number.Value)
                : !string.IsNullOrEmpty(value.Text);
        }
        private static bool Matches(SelectionValue value, SelectionField field, SelectionRule rule)
        {
            if (rule.Comparison == SelectionComparison.IsEmpty) return !HasContent(value, field);
            if (rule.Comparison == SelectionComparison.HasValue) return HasContent(value, field);
            // Missing values are not ordinary values, including for negative comparisons.
            if (value == null || !value.HasValue) return false;
            if (field.Kind == SelectionFieldKind.Choice) return string.Equals(value.Key, rule.ChoiceKey, StringComparison.Ordinal);
            if (field.Kind == SelectionFieldKind.Number)
            {
                if (!value.Number.HasValue || !IsFinite(value.Number.Value)) return false;
                double actual = value.Number.Value;
                double expected = rule.Number.Value;
                double tolerance = field.IsInteger ? 0 : Math.Max(1e-9, Math.Max(Math.Abs(actual), Math.Abs(expected)) * 1e-9);
                bool equal = Math.Abs(actual - expected) <= tolerance;
                switch (rule.Comparison)
                {
                    case SelectionComparison.Equal: return equal;
                    case SelectionComparison.NotEqual: return !equal;
                    case SelectionComparison.Greater: return actual > expected && !equal;
                    case SelectionComparison.GreaterOrEqual: return actual > expected || equal;
                    case SelectionComparison.Less: return actual < expected && !equal;
                    case SelectionComparison.LessOrEqual: return actual < expected || equal;
                    default: return false;
                }
            }
            string text = value.Text ?? string.Empty;
            switch (rule.Comparison)
            {
                case SelectionComparison.Equal: return string.Equals(text, rule.Text, StringComparison.OrdinalIgnoreCase);
                case SelectionComparison.NotEqual: return !string.Equals(text, rule.Text, StringComparison.OrdinalIgnoreCase);
                case SelectionComparison.Contains: return text.IndexOf(rule.Text, StringComparison.OrdinalIgnoreCase) >= 0;
                case SelectionComparison.DoesNotContain: return text.IndexOf(rule.Text, StringComparison.OrdinalIgnoreCase) < 0;
                case SelectionComparison.StartsWith: return text.StartsWith(rule.Text, StringComparison.OrdinalIgnoreCase);
                case SelectionComparison.EndsWith: return text.EndsWith(rule.Text, StringComparison.OrdinalIgnoreCase);
                default: return false;
            }
        }
    }
}
