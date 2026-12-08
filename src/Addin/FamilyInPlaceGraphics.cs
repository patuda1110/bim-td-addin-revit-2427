using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class FamilyInPlaceGraphics
    {
        private readonly Document source;
        private readonly Document target;
        private readonly Dictionary<ElementId, ElementId> materials = new Dictionary<ElementId, ElementId>();
        private readonly Dictionary<string, Category> subcategories =
            new Dictionary<string, Category>(StringComparer.OrdinalIgnoreCase);
        private HashSet<string> materialNames;

        internal FamilyInPlaceGraphics(Document source, Document target)
        {
            this.source = source;
            this.target = target;
        }

        internal void Apply(GenericForm form, GenericForm original)
        {
            var material = original.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM);
            if (material != null && material.AsElementId() != ElementId.InvalidElementId)
                ApplyMaterial(form, material.AsElementId());
            var parameter = original.get_Parameter(BuiltInParameter.FAMILY_ELEM_SUBCATEGORY);
            if (parameter == null || parameter.AsElementId() == ElementId.InvalidElementId) return;
            var category = Category.GetCategory(source, parameter.AsElementId());
            if (category != null) ApplySubcategory(form, category);
        }

        private void ApplyMaterial(GenericForm form, ElementId materialId)
        {
            var parameter = form.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM);
            var original = source.GetElement(materialId) as Material;
            if (parameter == null || parameter.IsReadOnly || original == null)
                return;

            if (!materials.ContainsKey(materialId))
            {
                if (materialNames == null)
                    materialNames = new HashSet<string>(new FilteredElementCollector(target)
                        .OfClass(typeof(Material)).Cast<Material>().Select(material => material.Name),
                        StringComparer.OrdinalIgnoreCase);

                var name = original.Name;
                var index = 2;
                while (!materialNames.Add(name))
                    name = original.Name + " (" + index++ + ")";

                var newId = Material.Create(target, name);
                var created = (Material)target.GetElement(newId);
                created.Color = original.Color;
                created.Transparency = original.Transparency;
                created.Shininess = original.Shininess;
                created.Smoothness = original.Smoothness;
                materials.Add(materialId, newId);
            }

            parameter.Set(materials[materialId]);
        }

        private void ApplySubcategory(GenericForm form, Category sourceCategory)
        {
            if (sourceCategory == null || sourceCategory.Parent == null)
                return;

            var familyCategory = target.OwnerFamily.FamilyCategory;
            if (familyCategory.Id != sourceCategory.Parent.Id || !familyCategory.CanAddSubcategory)
                return;

            try
            {
                Category subcategory;
                if (!subcategories.TryGetValue(sourceCategory.Name, out subcategory))
                {
                    subcategory = familyCategory.SubCategories.Cast<Category>().FirstOrDefault(category =>
                        String.Equals(category.Name, sourceCategory.Name, StringComparison.OrdinalIgnoreCase));
                    if (subcategory == null)
                    {
                        subcategory = target.Settings.Categories.NewSubcategory(familyCategory, sourceCategory.Name);
                        subcategory.LineColor = sourceCategory.LineColor;
                    }
                    subcategories.Add(sourceCategory.Name, subcategory);
                }

                form.Subcategory = subcategory;
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException)
            {
                // Some family categories reject custom subcategories.
            }
        }
    }
}
