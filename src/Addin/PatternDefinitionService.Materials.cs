using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed partial class PatternDefinitionService
    {
        const string ClassFieldKey = "class";
        static readonly BuiltInParameter[] IdentityOrder = {
            BuiltInParameter.ALL_MODEL_DESCRIPTION, BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS,
            BuiltInParameter.ALL_MODEL_MANUFACTURER, BuiltInParameter.ALL_MODEL_MODEL,
            BuiltInParameter.DOOR_COST, BuiltInParameter.ALL_MODEL_URL, BuiltInParameter.KEYNOTE_PARAM,
            BuiltInParameter.ALL_MODEL_MARK, BuiltInParameter.ALL_MODEL_IMAGE
        };

        public IList<MaterialIdentityField> ReadMaterialIdentity(PatternDefinition snapshot)
        {
            EnsureContext(false);
            return ReadIdentityFields(RequireMaterial(snapshot), !document.IsReadOnly, includeChoices: true);
        }

        public PatternActionResult ApplyMaterialIdentity(PatternDefinition snapshot, IList<MaterialIdentityField> fields)
        {
            return Execute("Edit Material Identity Data", transaction => WriteIdentityFields(RequireMaterial(snapshot), fields));
        }

        Material RequireMaterial(PatternDefinition snapshot)
        {
            if (snapshot == null || snapshot.ClassKey != PatternDefinitionPolicy.MaterialKey)
                throw new InvalidOperationException("Select a project material.");
            EnsureKnown(snapshot.Id, snapshot.Name, snapshot.ClassKey, snapshot.Group);
            var material = document.GetElement(ScriptContext.ToElementId(snapshot.Id)) as Material;
            if (material == null || material.Name != snapshot.Name || (material.MaterialClass ?? "") != snapshot.Group)
                throw new InvalidOperationException("The material has changed. Reopen the Identity Data editor.");
            return material;
        }

        static IList<MaterialIdentityField> ReadIdentityFields(Material material, bool canWrite, bool includeChoices)
        {
            var fields = new List<MaterialIdentityField> {
                new MaterialIdentityField(ClassFieldKey, "Class", material.MaterialClass ?? "", canWrite)
            };
            var ordered = IdentityOrder.Select(id => material.get_Parameter(id)).Where(p => p != null);
            var additional = material.Parameters.Cast<Parameter>()
                .Where(p => p.Definition != null && p.Definition.GetGroupTypeId() == GroupTypeId.IdentityData
                    && !p.Id.Equals(new ElementId(BuiltInParameter.ALL_MODEL_TYPE_NAME)))
                .OrderBy(p => p.Definition.Name, StringComparer.CurrentCultureIgnoreCase);
            foreach (var parameter in ordered.Concat(additional).GroupBy(p => p.Id).Select(group => group.First()))
            {
                bool image = IsImage(parameter);
                bool editable = canWrite && !parameter.IsReadOnly &&
                    (image || parameter.StorageType == StorageType.String || parameter.StorageType == StorageType.Integer ||
                        parameter.StorageType == StorageType.Double);
                IList<MaterialIdentityChoice> choices = null;
                if (includeChoices && editable)
                {
                    if (image) choices = ImageChoices(material.Document);
                    else if (parameter.StorageType == StorageType.Integer && parameter.Definition.GetDataType() == SpecTypeId.Boolean.YesNo)
                        choices = new[] { new MaterialIdentityChoice("0", "No"), new MaterialIdentityChoice("1", "Yes") };
                }
                fields.Add(new MaterialIdentityField(IdText(parameter.Id), parameter.Definition.Name,
                    IdentityValue(parameter, image && editable), editable, choices));
            }
            return fields;
        }

        static IList<MaterialIdentityChoice> ImageChoices(Document project)
        {
            var images = new List<MaterialIdentityChoice> { new MaterialIdentityChoice(IdText(ElementId.InvalidElementId), "(None)") };
            using (var collector = new FilteredElementCollector(project).OfClass(typeof(ImageType)))
                images.AddRange(collector.Cast<ImageType>().OrderBy(image => image.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(image => new MaterialIdentityChoice(IdText(image.Id), image.Name)));
            return images;
        }

        static bool IsImage(Parameter parameter)
        {
            return parameter.StorageType == StorageType.ElementId && parameter.Definition.GetDataType() == SpecTypeId.Reference.Image;
        }

        static string IdentityValue(Parameter parameter, bool imageChoice)
        {
            switch (parameter.StorageType)
            {
                case StorageType.String: return parameter.AsString() ?? "";
                case StorageType.Integer: return parameter.AsInteger().ToString(CultureInfo.CurrentCulture);
                case StorageType.Double:
                    return parameter.AsValueString() ?? parameter.AsDouble().ToString("G17", CultureInfo.CurrentCulture);
                case StorageType.ElementId:
                    var id = parameter.AsElementId();
                    if (imageChoice) return IdText(id ?? ElementId.InvalidElementId);
                    if (id == null || id == ElementId.InvalidElementId) return "";
                    var element = parameter.Element.Document.GetElement(id);
                    return element == null ? parameter.AsValueString() ?? IdText(id) : element.Name;
                default: return "";
            }
        }

        static int WriteIdentityFields(Material material, IList<MaterialIdentityField> fields)
        {
            if (fields == null) throw new ArgumentNullException("fields");
            var edited = fields.Where(field => field.Value != field.OriginalValue).ToArray();
            if (edited.Length == 0) return 0;
            var current = ReadIdentityFields(material, canWrite: true, includeChoices: false).ToDictionary(field => field.Key);
            var parameters = material.Parameters.Cast<Parameter>().GroupBy(parameter => IdText(parameter.Id))
                .ToDictionary(group => group.Key, group => group.First());

            foreach (var field in edited)
            {
                MaterialIdentityField live;
                if (!current.TryGetValue(field.Key, out live) || !live.IsEditable || live.OriginalValue != field.OriginalValue)
                    throw new InvalidOperationException("The material field \"" + field.Label + "\" changed or is read-only. Reopen the editor.");
                if (field.Key == ClassFieldKey) material.MaterialClass = field.Value;
                else WriteParameter(parameters[field.Key], field.Value);
            }
            return 1;
        }

        static void WriteParameter(Parameter parameter, string value)
        {
            var spec = parameter.Definition.GetDataType();
            var document = parameter.Element.Document;
            bool accepted;
            switch (parameter.StorageType)
            {
                case StorageType.String:
                    accepted = parameter.Set(value);
                    break;
                case StorageType.Integer:
                    int integer;
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.CurrentCulture, out integer) ||
                        (spec == SpecTypeId.Boolean.YesNo && integer != 0 && integer != 1))
                        throw new InvalidOperationException("Enter a valid value for " + parameter.Definition.Name + ".");
                    accepted = parameter.Set(integer);
                    break;
                case StorageType.Double:
                    double number;
                    bool valid = UnitUtils.IsMeasurableSpec(spec)
                        ? UnitFormatUtils.TryParse(document.GetUnits(), spec, value, out number)
                        : double.TryParse(value, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out number);
                    if (!valid || double.IsNaN(number) || double.IsInfinity(number))
                        throw new InvalidOperationException("Enter a valid number for " + parameter.Definition.Name + ".");
                    accepted = parameter.Set(number);
                    break;
                case StorageType.ElementId:
                    var id = ScriptContext.ToElementId(value);
                    if (!IsImage(parameter) || (id != ElementId.InvalidElementId && !(document.GetElement(id) is ImageType)))
                        throw new InvalidOperationException("Choose an image already loaded in this project.");
                    accepted = parameter.Set(id);
                    break;
                default:
                    throw new InvalidOperationException("Revit cannot edit " + parameter.Definition.Name + ".");
            }
            if (!accepted) throw new InvalidOperationException("Revit could not set " + parameter.Definition.Name + ".");
        }
    }
}
