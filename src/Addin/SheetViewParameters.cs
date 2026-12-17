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
        readonly Dictionary<long, string> namesByValue = new Dictionary<long, string>();
        Dictionary<string, long> valuesByCaption;

        public string Key { get; set; }
        public string Name { get; set; }
        public string Hint { get; set; }
        internal Func<ElementId, SheetViewParameterOption> SourceChoices { get; set; }
        internal bool IsReference { get; set; }
        internal bool HasNamedChoices { get { return IsReference || namesByValue.Count > 0; } }

        internal void AddSource(ElementId id) { sourceIds.Add(id); }
        internal bool AppliesTo(ElementId id) { return sourceIds.Contains(id); }
        internal IEnumerable<string> SuggestedValues
        {
            get
            {
                IEnumerable<string> values = HasNamedChoices ? NamedChoices.Keys.Union(suggestedValues) : suggestedValues;
                return values.OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase);
            }
        }

        Dictionary<string, long> NamedChoices
        {
            get
            {
                if (valuesByCaption != null) return valuesByCaption;
                var comparer = StringComparer.CurrentCultureIgnoreCase;
                var choices = new Dictionary<string, long>(comparer);
                var names = namesByValue.GroupBy(pair => pair.Value, comparer).ToArray();
                foreach (var group in names.Where(group => group.Count() == 1))
                    choices.Add(group.Key, group.First().Key);
                foreach (var group in names.Where(group => group.Count() > 1))
                foreach (var pair in group.OrderBy(pair => pair.Key))
                {
                    var suffix = " [" + pair.Key.ToString(CultureInfo.InvariantCulture) + "]";
                    var caption = pair.Value + suffix;
                    while (choices.ContainsKey(caption)) caption += suffix;
                    choices.Add(caption, pair.Key);
                }
                return valuesByCaption = choices;
            }
        }

        internal bool HasNamedValue(long value) { return namesByValue.ContainsKey(value); }

        internal void AddNamedValue(long id, string name)
        {
            if (string.IsNullOrWhiteSpace(name) || namesByValue.ContainsKey(id)) return;
            namesByValue.Add(id, name);
            valuesByCaption = null;
        }

        internal bool TryNamedValue(string caption, out long id)
        {
            return NamedChoices.TryGetValue(caption, out id);
        }

        internal bool TryElementId(string text, out long id)
        {
            if (TryNamedValue(text, out id)) return true;
            if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out id)) return false;
            return !namesByValue.Values.Contains(text, StringComparer.CurrentCultureIgnoreCase);
        }

        internal void AddSuggestedValue(string value)
        {
            if (!IsReference && !string.IsNullOrWhiteSpace(value)) suggestedValues.Add(value);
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
        readonly Dictionary<string, SheetViewParameterOption> choiceOptions = new Dictionary<string, SheetViewParameterOption>();

        internal void UseOption(SheetViewParameterOption option)
        {
            if (option.HasNamedChoices) choiceOptions[option.Key] = option;
        }

        internal SheetViewParameterOption ChoiceOption(string key)
        {
            SheetViewParameterOption option;
            choiceOptions.TryGetValue(key, out option);
            return option;
        }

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
                        option = CreateOption(parameter);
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

        internal const string ViewTemplateKey = "ViewTemplate";

        internal static IList<SheetViewParameterOption> CollectForViews(Document document, IList<ElementId> sourceIds)
        {
            var views = sourceIds.Select(id => (View)document.GetElement(id)).ToList();
            var fields = Collect(views, BuiltInParameter.VIEW_NAME, BuiltInParameter.VIEW_TEMPLATE,
                BuiltInParameter.VIEW_TEMPLATE_FOR_SCHEDULE).ToList();
            var template = new SheetViewParameterOption { Key = ViewTemplateKey, Name = "View Template",
                IsReference = true, Hint = "Choose a view template by name" };
            foreach (var view in views)
            {
                var parameter = view.get_Parameter(view is ViewSchedule ? BuiltInParameter.VIEW_TEMPLATE_FOR_SCHEDULE
                    : BuiltInParameter.VIEW_TEMPLATE);
                if (parameter != null && !parameter.IsReadOnly) template.AddSource(view.Id);
            }
            if (sourceIds.Any(template.AppliesTo))
            {
                List<View> templates;
                using (var collector = new FilteredElementCollector(document).OfClass(typeof(View)))
                    templates = collector.Cast<View>().Where(view => view.IsTemplate).ToList();
                var choicesByView = new Dictionary<ElementId, SheetViewParameterOption>();
                template.SourceChoices = sourceId =>
                {
                    SheetViewParameterOption choices;
                    if (choicesByView.TryGetValue(sourceId, out choices)) return choices;
                    var source = (View)document.GetElement(sourceId);
                    choices = new SheetViewParameterOption { Key = ViewTemplateKey, Name = template.Name,
                        Hint = template.Hint, IsReference = true };
                    choices.AddNamedValue(RevitDispatcher.Id(ElementId.InvalidElementId), "None");
                    foreach (var candidate in templates.Where(view => source.IsValidViewTemplate(view.Id)))
                        choices.AddNamedValue(RevitDispatcher.Id(candidate.Id), candidate.Name);
                    choicesByView.Add(sourceId, choices);
                    return choices;
                };
                foreach (var field in fields.Where(f => string.Equals(f.Name, template.Name, StringComparison.CurrentCultureIgnoreCase)))
                    field.Name += " (project parameter)";
                fields.Add(template);
            }
            return fields.OrderBy(field => field.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static SheetViewParameterOption CreateOption(Parameter parameter)
        {
            var option = new SheetViewParameterOption { Key = Key(parameter), Name = parameter.Definition.Name,
                Hint = Hint(parameter), IsReference = parameter.StorageType == StorageType.ElementId };
            if (!option.IsReference) return option;
            if (RevitDispatcher.Id(parameter.Id) == (long)BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP)
            {
                foreach (var box in new FilteredElementCollector(parameter.Element.Document)
                    .OfCategory(BuiltInCategory.OST_VolumeOfInterest).WhereElementIsNotElementType())
                    option.AddNamedValue(RevitDispatcher.Id(box.Id), box.Name);
                option.AddNamedValue(RevitDispatcher.Id(ElementId.InvalidElementId), "None");
            }
            return option;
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
                    {
                        var integer = parameter.AsInteger();
                        if (option.HasNamedValue(integer)) break;
                        var formatted = parameter.AsValueString();
                        int numeric;
                        if (!string.IsNullOrWhiteSpace(formatted) && !int.TryParse(formatted,
                            NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out numeric))
                        {
                            option.AddNamedValue(integer, formatted);
                            option.Hint = "Select a value or enter a whole number";
                        }
                        else option.AddSuggestedValue(integer.ToString(CultureInfo.CurrentCulture));
                    }
                    break;
                case StorageType.Double:
                    if (!parameter.HasValue) break;
                    var type = parameter.Definition.GetDataType();
                    option.AddSuggestedValue(UnitUtils.IsMeasurableSpec(type)
                        ? parameter.AsValueString()
                        : parameter.AsDouble().ToString("R", CultureInfo.CurrentCulture));
                    break;
                case StorageType.ElementId:
                    if (!parameter.HasValue) break;
                    var id = parameter.AsElementId();
                    if (id == null) break;
                    var number = RevitDispatcher.Id(id);
                    if (option.HasNamedValue(number)) break;
                    var target = number > 0 ? parameter.Element.Document.GetElement(id) : null;
                    var name = target == null ? null : target.Name;
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        name = parameter.AsValueString();
                        if (name == number.ToString(CultureInfo.InvariantCulture)) break;
                    }
                    option.AddNamedValue(number, name);
                    break;
            }
        }

        internal static void Apply(Element element, SheetViewParameterValues values)
        {
            var entries = values.Entries.Where(entry => !string.IsNullOrWhiteSpace(entry.Value)).ToArray();
            if (entries.Length == 0) return;
            var template = entries.FirstOrDefault(pair => pair.Key == ViewTemplateKey);
            if (template.Key != null)
            {
                var view = element as View;
                var option = values.ChoiceOption(ViewTemplateKey);
                long value;
                if (view == null || option == null || !option.TryNamedValue(template.Value, out value))
                    throw new ArgumentException("Choose a View Template by name.");
                var id = ParseId(value);
                if (id == null || (id != ElementId.InvalidElementId && !view.IsValidViewTemplate(id)))
                    throw new ArgumentException("View Template '" + template.Value + "' cannot be applied to " + view.Name + ".");
                view.ViewTemplateId = id;
            }
            var available = new Dictionary<string, Parameter>(StringComparer.Ordinal);
            foreach (Parameter parameter in element.Parameters)
                if (!available.ContainsKey(Key(parameter))) available.Add(Key(parameter), parameter);

            foreach (var entry in entries.Where(pair => pair.Key != ViewTemplateKey))
            {
                Parameter parameter;
                if (!available.TryGetValue(entry.Key, out parameter) || parameter.IsReadOnly)
                {
                    var definition = FindDefinitionName(element.Document, entry.Key);
                    throw new InvalidOperationException("Parameter " + (definition ?? entry.Key) + " is unavailable or read-only on this item.");
                }
                if (!SetValue(element.Document, parameter, entry.Value, values.ChoiceOption(entry.Key)))
                    throw new ArgumentException("Enter a valid value for " + parameter.Definition.Name + ". " + Hint(parameter) + ".");
            }
        }

        internal static bool SetValue(Document document, Parameter parameter, string value, SheetViewParameterOption choiceOptions)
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
                    else
                    {
                        long namedValue;
                        if (choiceOptions != null && choiceOptions.TryNamedValue(text, out namedValue))
                            integer = (int)namedValue;
                        else if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out integer)
                            && !int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out integer)) return false;
                    }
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
                    if (choiceOptions == null)
                    {
                        choiceOptions = CreateOption(parameter);
                        AddSuggestion(choiceOptions, parameter);
                    }
                    if (!choiceOptions.TryElementId(text, out idValue)) return false;
                    var id = ParseId(idValue);
                    if (id == null) return false;
                    var target = idValue > 0 ? document.GetElement(id) : null;
                    if (idValue > 0 && target == null) return false;
                    if (RevitDispatcher.Id(parameter.Id) == (long)BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP &&
                        id != ElementId.InvalidElementId && (target == null || target.Category == null ||
                        RevitDispatcher.Id(target.Category.Id) != (long)BuiltInCategory.OST_VolumeOfInterest)) return false;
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

        internal static string Key(Parameter parameter)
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
                case StorageType.ElementId: return "Select an element by name";
                default: return "Text";
            }
        }
    }
}
