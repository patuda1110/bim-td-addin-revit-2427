using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class SheetViewParameterOption
    {
        readonly HashSet<ElementId> sourceIds = new HashSet<ElementId>();
        readonly HashSet<string> suggestedValues = new HashSet<string>(StringComparer.Ordinal);

        public string Key { get; set; }
        public string Name { get; set; }
        public string Hint { get; set; }

        internal void AddSource(ElementId id) { sourceIds.Add(id); }
        internal bool AppliesTo(ElementId id) { return sourceIds.Contains(id); }
        internal IEnumerable<string> SuggestedValues { get { return suggestedValues.OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase); } }

        internal void AddSuggestedValue(string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) suggestedValues.Add(value);
        }
    }

    internal interface ISheetViewParameterRow
    {
        int RowNumber { get; set; }
        SheetViewParameterValues Parameters { get; }
    }

    internal sealed class SheetViewParameterValues : INotifyPropertyChanged
    {
        readonly Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.Ordinal);

        public string this[string key]
        {
            get
            {
                string value;
                return values.TryGetValue(key, out value) ? value : "";
            }
            set
            {
                value = value ?? "";
                if (this[key] == value) return;
                if (value.Length == 0) values.Remove(key);
                else values[key] = value;
                var changed = PropertyChanged;
                if (changed != null) changed(this, new PropertyChangedEventArgs("Item[]"));
            }
        }

        internal IEnumerable<KeyValuePair<string, string>> Entries { get { return values; } }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    internal static class SheetViewParameters
    {
        internal static IList<SheetViewParameterOption> Collect(IEnumerable<Element> elements, params BuiltInParameter[] excluded)
        {
            var options = new Dictionary<string, SheetViewParameterOption>(StringComparer.Ordinal);
            var ignore = new HashSet<long>(excluded.Select(parameter => (long)parameter));
            foreach (var element in elements)
            {
                if (element == null) continue;
                foreach (Parameter parameter in element.Parameters)
                {
                    var definition = parameter.Definition;
                    if (parameter.IsReadOnly || parameter.StorageType == StorageType.None || definition == null ||
                        string.IsNullOrWhiteSpace(definition.Name) || ignore.Contains(RevitDispatcher.Id(parameter.Id))) continue;
                    var key = Key(parameter);
                    SheetViewParameterOption option;
                    if (!options.TryGetValue(key, out option))
                    {
                        option = new SheetViewParameterOption { Key = key, Name = definition.Name, Hint = Hint(parameter) };
                        options.Add(key, option);
                    }
                    option.AddSource(element.Id);
                    AddSuggestion(option, parameter);
                }
            }
            var sharedNames = options.Values.GroupBy(option => option.Name, StringComparer.CurrentCultureIgnoreCase)
                .Where(group => group.Count() > 1).ToArray();
            foreach (var duplicates in sharedNames)
            foreach (var option in duplicates)
                option.Name += " (" + option.Key + ")";
            return options.Values.OrderBy(option => option.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        internal static void CollectSuggestedValues(IEnumerable<Element> elements, IList<SheetViewParameterOption> options)
        {
            if (options.Count == 0) return;
            var byKey = options.ToDictionary(option => option.Key, StringComparer.Ordinal);
            foreach (var element in elements)
            foreach (Parameter parameter in element.Parameters)
            {
                SheetViewParameterOption option;
                if (byKey.TryGetValue(Key(parameter), out option)) AddSuggestion(option, parameter);
            }
        }

        static void AddSuggestion(SheetViewParameterOption option, Parameter parameter)
        {
            switch (parameter.StorageType)
            {
                case StorageType.String:
                    if (parameter.HasValue) option.AddSuggestedValue(parameter.AsString());
                    break;
                case StorageType.Integer:
                    if (parameter.Definition.GetDataType().Equals(SpecTypeId.Boolean.YesNo))
                    {
                        option.AddSuggestedValue("Yes");
                        option.AddSuggestedValue("No");
                    }
                    else if (parameter.HasValue)
                        option.AddSuggestedValue(parameter.AsInteger().ToString(CultureInfo.CurrentCulture));
                    break;
                case StorageType.Double:
                    if (!parameter.HasValue) break;
                    var type = parameter.Definition.GetDataType();
                    option.AddSuggestedValue(UnitUtils.IsMeasurableSpec(type)
                        ? parameter.AsValueString()
                        : parameter.AsDouble().ToString("R", CultureInfo.CurrentCulture));
                    break;
                case StorageType.ElementId:
                    var id = parameter.HasValue ? parameter.AsElementId() : null;
                    if (id != null && id != ElementId.InvalidElementId)
                        option.AddSuggestedValue(RevitDispatcher.Id(id).ToString(CultureInfo.InvariantCulture));
                    break;
            }
        }

        internal static void Apply(Element element, SheetViewParameterValues values)
        {
            var entries = values.Entries.Where(entry => !string.IsNullOrWhiteSpace(entry.Value)).ToArray();
            if (entries.Length == 0) return;
            var available = new Dictionary<string, Parameter>(StringComparer.Ordinal);
            foreach (Parameter parameter in element.Parameters)
                if (!available.ContainsKey(Key(parameter))) available.Add(Key(parameter), parameter);

            foreach (var entry in entries)
            {
                Parameter parameter;
                if (!available.TryGetValue(entry.Key, out parameter) || parameter.IsReadOnly)
                {
                    var definition = FindDefinitionName(element.Document, entry.Key);
                    throw new InvalidOperationException("Parameter " + (definition ?? entry.Key) + " is unavailable or read-only on this item.");
                }
                if (!SetValue(element.Document, parameter, entry.Value))
                    throw new ArgumentException("Enter a valid value for " + parameter.Definition.Name + ". " + Hint(parameter) + ".");
            }
        }

        static bool SetValue(Document document, Parameter parameter, string value)
        {
            if (parameter.StorageType == StorageType.String)
                return parameter.AsString() == value || parameter.Set(value);

            var text = value.Trim();
            var type = parameter.Definition.GetDataType();
            switch (parameter.StorageType)
            {
                case StorageType.Integer:
                    int integer;
                    if (type.Equals(SpecTypeId.Boolean.YesNo))
                    {
                        if (Matches(text, "yes") || Matches(text, "true") || text == "1") integer = 1;
                        else if (Matches(text, "no") || Matches(text, "false") || text == "0") integer = 0;
                        else return false;
                    }
                    else if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out integer)
                        && !int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out integer)) return false;
                    return (parameter.HasValue && parameter.AsInteger() == integer) || parameter.Set(integer);
                case StorageType.Double:
                    double number;
                    if (UnitUtils.IsMeasurableSpec(type))
                    {
                        if (!UnitFormatUtils.TryParse(document.GetUnits(), type, text, out number)) return false;
                    }
                    else if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out number)
                        && !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) return false;
                    if (double.IsNaN(number) || double.IsInfinity(number)) return false;
                    return (parameter.HasValue && Math.Abs(parameter.AsDouble() - number) <= 1e-10) || parameter.Set(number);
                case StorageType.ElementId:
                    long idValue;
                    if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out idValue)) return false;
                    var id = ParseId(idValue);
                    if (id == null || (idValue > 0 && document.GetElement(id) == null)) return false;
                    return parameter.AsElementId() == id || parameter.Set(id);
                default:
                    return false;
            }
        }

        static ElementId ParseId(long value)
        {
#if REVIT2022 || REVIT2023
            if (value < int.MinValue || value > int.MaxValue) return null;
            return new ElementId((int)value);
#else
            return new ElementId(value);
#endif
        }

        static string FindDefinitionName(Document document, string key)
        {
            long value;
            if (!long.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return null;
            if (value > 0)
            {
                var id = ParseId(value);
                var definition = id == null ? null : document.GetElement(id) as ParameterElement;
                return definition == null ? null : definition.Name;
            }
            return value >= int.MinValue && value <= int.MaxValue && Enum.IsDefined(typeof(BuiltInParameter), (int)value)
                ? LabelUtils.GetLabelFor((BuiltInParameter)value) : null;
        }

        static string Key(Parameter parameter)
        {
            return RevitDispatcher.Id(parameter.Id).ToString(CultureInfo.InvariantCulture);
        }

        static bool Matches(string value, string option)
        {
            return string.Equals(value, option, StringComparison.OrdinalIgnoreCase);
        }

        static string Hint(Parameter parameter)
        {
            switch (parameter.StorageType)
            {
                case StorageType.Double: return "Number in project units";
                case StorageType.Integer:
                    return parameter.Definition.GetDataType().Equals(SpecTypeId.Boolean.YesNo) ? "Yes or No" : "Whole number";
                case StorageType.ElementId: return "Revit element ID";
                default: return "Text";
            }
        }
    }
}
