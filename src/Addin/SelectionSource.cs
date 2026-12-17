using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    // Model reads run inside the command or a Revit Idling callback.
    internal sealed class SelectionSource
    {
        private sealed class ParameterField
        {
            internal SelectionField Field;
            internal ForgeTypeId Spec;
            internal StorageType Storage;
        }

        private sealed class ElementData
        {
            internal Element Element;
            internal Dictionary<string, Parameter> InstanceParameters;
        }

        private readonly Document document;
        private readonly ElementId originalViewId;
        private readonly Units units;
        private readonly Dictionary<string, ElementData> elements = new Dictionary<string, ElementData>(StringComparer.Ordinal);
        private readonly Dictionary<string, ParameterField> parameterFields = new Dictionary<string, ParameterField>(StringComparer.Ordinal);
        private readonly Dictionary<string, ElementId> categories = new Dictionary<string, ElementId>(StringComparer.Ordinal);
        private readonly Dictionary<string, IList<SelectionRecord>> categoryResults = new Dictionary<string, IList<SelectionRecord>>(StringComparer.Ordinal);
        private readonly Dictionary<string, ElementType> elementTypes = new Dictionary<string, ElementType>(StringComparer.Ordinal);
        private Dictionary<ElementId, string> sectionBoxViews;
        private IList<SelectionRecord> categoryCatalog;
        private static readonly HashSet<string> StructuralParameters = new HashSet<string>(StringComparer.Ordinal)
        {
            "ELEM_CATEGORY_PARAM", "ELEM_CATEGORY_PARAM_MT", "ELEM_FAMILY_PARAM", "ELEM_TYPE_PARAM",
            "ELEM_FAMILY_AND_TYPE_PARAM", "SYMBOL_FAMILY_NAME_PARAM", "SYMBOL_NAME_PARAM",
            "ALL_MODEL_FAMILY_NAME", "ALL_MODEL_TYPE_NAME", "ALL_MODEL_FAMILY_AND_TYPE_PARAM"
        };
        private static readonly HashSet<int> StructuralParameterIds = new HashSet<int>(StructuralParameters
            .Where(name => Enum.IsDefined(typeof(BuiltInParameter), name))
            .Select(name => Convert.ToInt32(Enum.Parse(typeof(BuiltInParameter), name), CultureInfo.InvariantCulture)));
        private int accessErrors;
        private string firstError;

        internal SelectionSource(UIDocument ui)
        {
            if (ui == null) throw new ArgumentNullException("ui");
            document = ui.Document;
            var originalView = ui.ActiveView;
            originalViewId = originalView == null ? ElementId.InvalidElementId : originalView.Id;
            units = document.GetUnits();
        }

        internal string Warning
        {
            get
            {
                return accessErrors == 0 ? String.Empty : String.Format(CultureInfo.InvariantCulture,
                    "{0} parameter or property reads failed. Some fields or values are unavailable. First error: {1}", accessErrors, firstError);
            }
        }

        internal void Invalidate()
        {
            categoryResults.Clear();
            elements.Clear();
            elementTypes.Clear();
            categories.Clear();
            parameterFields.Clear();
            sectionBoxViews = null;
            categoryCatalog = null;
            accessErrors = 0;
            firstError = null;
        }

        internal string PresetContext
        {
            get
            {
                var identity = document.IsFamilyDocument ? (Element)document.OwnerFamily : document.ProjectInformation;
                if (identity == null) throw new InvalidOperationException("This document does not expose a stable identity for saved filters.");
                return (document.IsFamilyDocument ? "family:" : "project:") + identity.UniqueId;
            }
        }

        internal string FormatSavedNumber(SelectionField field, double number)
        {
            ParameterField metadata;
            if (field == null || !parameterFields.TryGetValue(field.Key, out metadata))
                throw new InvalidOperationException("The saved numeric property is unavailable.");
            if (metadata.Storage == StorageType.Integer) return number.ToString("0", CultureInfo.CurrentCulture);
            return metadata.Spec != null && UnitUtils.IsMeasurableSpec(metadata.Spec)
                ? UnitFormatUtils.Format(units, metadata.Spec, number, true)
                : number.ToString("R", CultureInfo.CurrentCulture);
        }

        private ElementId CollectionView(bool currentViewOnly)
        {
            if (currentViewOnly && (originalViewId == ElementId.InvalidElementId ||
                !FilteredElementCollector.IsViewValidForElementIteration(document, originalViewId)))
                throw new InvalidOperationException("The current view does not support element collection. Choose Project or a graphical view.");
            return originalViewId;
        }

        internal IList<SelectionRecord> Collect(bool currentViewOnly)
        {
            CollectionView(currentViewOnly);
            if (categoryCatalog != null) return categoryCatalog;
            var result = new List<SelectionRecord>();
            foreach (Category category in document.Settings.Categories)
            {
                try
                {
                    if (category == null || category.Id == null || category.Id == ElementId.InvalidElementId || category.Parent != null ||
                        (category.CategoryType != CategoryType.Model && category.CategoryType != CategoryType.Annotation && category.CategoryType != CategoryType.AnalyticalModel) ||
                        String.IsNullOrWhiteSpace(category.Name)) continue;
                    string key = Id(category.Id);
                    string name = category.Name;
                    if (categories.ContainsKey(key)) continue;
                    categories.Add(key, category.Id);
                    result.Add(new SelectionRecord("category:" + key, name,
                        delegate(string fieldKey) { return fieldKey == "category" ? Present(key, name, null) : null; }));
                }
                catch (Exception ex) { ReadFailed(ex); }
            }
            categoryCatalog = result.OrderBy(record => record.Label, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(record => record.Id, StringComparer.Ordinal).ToList().AsReadOnly();
            return categoryCatalog;
        }

        internal IList<SelectionRecord> CollectCategory(bool currentViewOnly, string categoryKey)
        {
            ElementId viewId = CollectionView(currentViewOnly);
            if (categoryCatalog == null) Collect(currentViewOnly);
            ElementId categoryId;
            if (categoryKey == null || !categories.TryGetValue(categoryKey, out categoryId))
                throw new InvalidOperationException("Choose a category from the available category list.");
            string cacheKey = (currentViewOnly ? "view:" + Id(viewId) : "project") + ":category:" + categoryKey;
            IList<SelectionRecord> cached;
            if (categoryResults.TryGetValue(cacheKey, out cached)) return cached;
            var result = new List<SelectionRecord>();
            using (var collector = currentViewOnly ? new FilteredElementCollector(document, viewId) : new FilteredElementCollector(document))
            {
                // Both native filters run before managed element enumeration.
                foreach (Element element in collector.OfCategoryId(categoryId).WhereElementIsNotElementType())
                {
                    string id = Id(element.Id);
                    ElementData data;
                    if (!elements.TryGetValue(id, out data))
                    {
                        data = new ElementData { Element = element };
                        elements.Add(id, data);
                    }
                    ElementData captured = data;
                    string label = element.GetType().Name;
                    try { label = ResultName(element, categoryId, id); }
                    catch (Exception ex) { ReadFailed(ex); }
                    result.Add(new SelectionRecord(id, label, delegate(string key) { return Resolve(captured, key); }));
                }
            }
            cached = result.AsReadOnly();
            categoryResults.Add(cacheKey, cached);
            return cached;
        }

        private string ResultName(Element element, ElementId categoryId, string id)
        {
            if (categoryId.Equals(new ElementId(BuiltInCategory.OST_SectionBox)))
            {
                var owner = document.GetElement(element.OwnerViewId) as View;
                if (owner != null && !String.IsNullOrWhiteSpace(owner.Name)) return owner.Name;
                if (sectionBoxViews == null)
                {
                    sectionBoxViews = new Dictionary<ElementId, string>();
                    using (var filter = new ElementCategoryFilter(BuiltInCategory.OST_SectionBox))
                    using (var views = new FilteredElementCollector(document))
                        foreach (View3D view in views.OfClass(typeof(View3D)))
                            if (!view.IsTemplate)
                                foreach (ElementId box in view.GetDependentElements(filter))
                                    sectionBoxViews[box] = view.Name;
                }
                string viewName;
                if (sectionBoxViews.TryGetValue(element.Id, out viewName)) return viewName;
            }
            var name = element.Name;
            if (!String.IsNullOrWhiteSpace(name) && name != id) return name;
            var type = GetElementType(element.GetTypeId());
            if (type != null && !String.IsNullOrWhiteSpace(type.Name)) return type.Name;
            var mark = element.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
            if (mark != null && !String.IsNullOrWhiteSpace(mark.AsString())) return mark.AsString();
            return "Unnamed " + (element.Category == null ? element.GetType().Name : element.Category.Name);
        }

        internal IList<SelectionField> GetFields(IList<SelectionRecord> candidates)
        {
            var fields = new List<SelectionField>();
            if (candidates == null || candidates.Count == 0) return fields;
            if (candidates.All(candidate => candidate != null && candidate.Id != null &&
                candidate.Id.StartsWith("category:", StringComparison.Ordinal) && categories.ContainsKey(candidate.Id.Substring(9))))
            {
                fields.Add(Field("category", "Category", SelectionFieldKind.Choice));
                return fields;
            }
            var baseFields = new[]
            {
                Field("category", "Category", SelectionFieldKind.Choice),
                Field("family", "Family", SelectionFieldKind.Choice),
                Field("class", "Class", SelectionFieldKind.Choice),
                Field("level", "Level", SelectionFieldKind.Choice),
                Field("name", "Name", SelectionFieldKind.Text),
                Field("element-id", "Element ID", SelectionFieldKind.Text)
            };
            var availableKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (SelectionRecord candidate in candidates)
            {
                ElementData data;
                if (candidate == null || candidate.Id == null || !elements.TryGetValue(candidate.Id, out data)) return fields;
                EnsureInstanceParameters(data);
                if (data.InstanceParameters != null) availableKeys.UnionWith(data.InstanceParameters.Keys);
            }
            foreach (SelectionField field in baseFields)
            {
                if (candidates.Any(candidate =>
                {
                    SelectionValue value = candidate.Get(field.Key);
                    return value != null && value.HasValue && !String.IsNullOrWhiteSpace(value.Text);
                })) fields.Add(field);
            }
            fields.AddRange(availableKeys.Select(key => parameterFields[key].Field).OrderBy(field => field.Label, StringComparer.CurrentCultureIgnoreCase).ThenBy(field => field.Key, StringComparer.Ordinal));
            return fields;
        }

        internal IList<SelectionRule> SampleRules(Element sample)
        {
            var result = new List<SelectionRule>();
            if (sample == null || !sample.Document.Equals(document) || sample is ElementType) return result;
            var data = new ElementData { Element = sample };
            foreach (string key in new[] { "category" })
            {
                SelectionValue value = Resolve(data, key);
                if (value != null && value.HasValue)
                    result.Add(new SelectionRule { FieldKey = key, ChoiceKey = value.Key, Comparison = SelectionComparison.Equal });
            }
            return result;
        }

        internal bool TryParseNumber(SelectionField field, string text, out double value, out string error)
        {
            value = 0;
            error = null;
            ParameterField metadata;
            if (field == null || !parameterFields.TryGetValue(field.Key, out metadata) || field.Kind != SelectionFieldKind.Number)
            {
                error = "Choose a numeric parameter.";
                return false;
            }
            bool parsed;
            try
            {
                if (metadata.Storage == StorageType.Integer)
                {
                    int integer;
                    parsed = Int32.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out integer)
                        || Int32.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out integer);
                    value = integer;
                }
                else if (metadata.Spec != null && UnitUtils.IsMeasurableSpec(metadata.Spec))
                    parsed = UnitFormatUtils.TryParse(units, metadata.Spec, text ?? String.Empty, out value);
                else
                    parsed = Double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
                        || Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            }
            catch (Exception ex)
            {
                error = "The value could not be parsed: " + ex.Message;
                return false;
            }
            if (!parsed || Double.IsNaN(value) || Double.IsInfinity(value))
            {
                error = metadata.Storage == StorageType.Integer ? "Enter a whole number." :
                    String.IsNullOrEmpty(field.UnitHint) ? "Enter a finite number." :
                    "Enter a number in " + field.UnitHint + " or a compatible unit.";
                return false;
            }
            return true;
        }

        private static SelectionField Field(string key, string label, SelectionFieldKind kind)
        {
            return new SelectionField { Key = key, Label = label, Kind = kind, UnitHint = String.Empty };
        }

        private static string Id(ElementId id)
        {
            #if REVIT2022 || REVIT2023
            return id.IntegerValue.ToString(CultureInfo.InvariantCulture);
#else
            return id.Value.ToString(CultureInfo.InvariantCulture);
#endif
        }

        internal ElementId GetElementId(string id)
        {
            ElementData data;
            if (id == null || !elements.TryGetValue(id, out data) || !data.Element.IsValidObject)
                throw new InvalidOperationException("A selected element is no longer available. Reopen Select Elements.");
            ElementId elementId = data.Element.Id;
            if (document.GetElement(elementId) == null)
                throw new InvalidOperationException("A selected element is no longer available. Reopen Select Elements.");
            return elementId;
        }

        private static bool IsPositive(ElementId id)
        {
#if REVIT2022 || REVIT2023
            return id.IntegerValue > 0;
#else
            return id.Value > 0;
#endif
        }
        private void ReadFailed(Exception ex)
        {
            accessErrors++;
            if (firstError == null) firstError = ex.Message;
        }

        private ElementType GetElementType(ElementId typeId)
        {
            if (typeId == null || typeId == ElementId.InvalidElementId) return null;
            string key = Id(typeId);
            ElementType type;
            if (!elementTypes.TryGetValue(key, out type))
            {
                type = document.GetElement(typeId) as ElementType;
                elementTypes.Add(key, type);
            }
            return type;
        }

        private static bool IsStructuralParameter(Parameter parameter)
        {
            if (parameter.IsShared) return false;
            int numericId;
            if (!Int32.TryParse(Id(parameter.Id), NumberStyles.Integer, CultureInfo.InvariantCulture, out numericId) || numericId >= 0) return false;
            return StructuralParameterIds.Contains(numericId);
        }

        private void EnsureInstanceParameters(ElementData data)
        {
            if (data.InstanceParameters != null || data.Element is ElementType) return;
            data.InstanceParameters = ReadParameters(data.Element, "instance:");
        }

        private Dictionary<string, Parameter> ReadParameters(Element element, string scope)
        {
            var parameters = new Dictionary<string, Parameter>(StringComparer.Ordinal);
            try
            {
                IEnumerable<Parameter> visible = element.GetOrderedParameters();
                foreach (Parameter parameter in visible)
                {
                    try
                    {
                        if (IsStructuralParameter(parameter)) continue;
                        string identity = parameter.IsShared ? "shared:" + parameter.GUID.ToString("D") : "id:" + Id(parameter.Id);
                        string key = scope + identity;
                        if (!parameterFields.ContainsKey(key))
                        {
                            ForgeTypeId spec = parameter.Definition.GetDataType();
                            StorageType storage = parameter.StorageType;
                            bool yesNo = storage == StorageType.Integer && spec.Equals(SpecTypeId.Boolean.YesNo);
                            int integer;
                            string formatted = storage == StorageType.Integer && parameter.HasValue ? parameter.AsValueString() : null;
                            bool namedInteger = !String.IsNullOrWhiteSpace(formatted) && !Int32.TryParse(formatted, NumberStyles.Integer, CultureInfo.CurrentCulture, out integer);
                            SelectionFieldKind kind = storage == StorageType.None || storage == StorageType.ElementId || yesNo || namedInteger ? SelectionFieldKind.Choice :
                                storage == StorageType.Integer || storage == StorageType.Double ? SelectionFieldKind.Number : SelectionFieldKind.Text;
                            var field = Field(key, parameter.Definition.Name, kind);
                            field.IsInteger = storage == StorageType.Integer;
                            if (storage == StorageType.ElementId && !IsPositive(parameter.Id) &&
                                String.Equals(field.Label, LabelUtils.GetLabelFor(BuiltInParameter.LEVEL_PARAM), StringComparison.CurrentCultureIgnoreCase))
                                field.AliasOf = "level";
                            if (storage == StorageType.Double && UnitUtils.IsMeasurableSpec(spec))
                            {
                                try { field.UnitHint = LabelUtils.GetLabelForUnit(units.GetFormatOptions(spec).GetUnitTypeId()); }
                                catch (Exception ex) { ReadFailed(ex); }
                            }
                            parameterFields.Add(key, new ParameterField { Field = field, Spec = spec, Storage = storage });
                        }
                        parameters[key] = parameter;
                    }
                    catch (Exception ex) { ReadFailed(ex); }
                }
            }
            catch (Exception ex) { ReadFailed(ex); }
            return parameters;
        }

        private SelectionValue Resolve(ElementData data, string key)
        {
            try
            {
                Element element = data.Element;
                if (key == "name") return Present(element.Name, element.Name, null);
                if (key == "element-id") return Present(Id(element.Id), Id(element.Id), null);
                if (key == "category") return element.Category == null ? null : Present(Id(element.Category.Id), element.Category.Name, null);
                if (key == "class") return Present(element.GetType().FullName, element.GetType().Name, null);
                if (key == "level")
                {
                    ElementId levelId = element.LevelId;
                    Element level = levelId == ElementId.InvalidElementId ? null : document.GetElement(levelId);
                    return level == null ? null : Present(Id(levelId), level.Name, null);
                }
                if (key == "family")
                {
                    ElementType type = element as ElementType ?? GetElementType(element.GetTypeId());
                    if (type == null) return null;
                    string name = type.FamilyName;
                    if (String.IsNullOrWhiteSpace(name)) return null;
                    string category = element.Category == null ? String.Empty : Id(element.Category.Id);
                    return Present(category + ":" + name, name + (element.Category == null ? String.Empty : " [" + element.Category.Name + "]"), null);
                }
                if (key == null) return null;
                Dictionary<string, Parameter> parameters;
                if (key.StartsWith("instance:", StringComparison.Ordinal))
                {
                    EnsureInstanceParameters(data);
                    parameters = data.InstanceParameters;
                }
                else return null;
                Parameter parameter;
                if (parameters == null || !parameters.TryGetValue(key, out parameter)) return null;
                if (!parameter.HasValue) return null;
                string display = parameter.AsValueString();
                switch (parameter.StorageType)
                {
                    case StorageType.String:
                        string text = parameter.AsString() ?? String.Empty;
                        return Present(text, text, null);
                    case StorageType.Integer:
                        int integer = parameter.AsInteger();
                        string integerKey = integer.ToString(CultureInfo.InvariantCulture);
                        return Present(integerKey, display ?? integerKey, integer);
                    case StorageType.Double:
                        double number = parameter.AsDouble();
                        if (display == null)
                        {
                            ForgeTypeId spec = parameterFields[key].Spec;
                            display = spec != null && UnitUtils.IsMeasurableSpec(spec)
                                ? UnitFormatUtils.Format(units, spec, number, false)
                                : number.ToString(CultureInfo.CurrentCulture);
                        }
                        return Present(number.ToString("R", CultureInfo.InvariantCulture), display, number);
                    case StorageType.ElementId:
                        ElementId reference = parameter.AsElementId();
                        string referenceKey = Id(reference);
                        if (String.IsNullOrEmpty(display) && IsPositive(reference))
                        {
                            Element target = document.GetElement(reference);
                            if (target != null) display = target.Name;
                        }
                        return Present(referenceKey, String.IsNullOrEmpty(display) ? referenceKey : display + " [" + referenceKey + "]", null);
                    default:
                        return display == null ? null : Present(display, display, null);
                }
            }
            catch (Exception ex)
            {
                ReadFailed(ex);
                return null;
            }
        }

        private static SelectionValue Present(string key, string text, double? number)
        {
            return new SelectionValue { Key = key, Text = text ?? String.Empty, Number = number, HasValue = true };
        }
    }
}





