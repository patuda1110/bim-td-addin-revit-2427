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

        internal bool MaterialsSimplified { get; private set; }
        internal bool MixedMaterials { get; private set; }
        internal bool SubcategoriesOmitted { get; private set; }

        internal FamilyInPlaceGraphics(Document source, Document target)
        {
            this.source = source;
            this.target = target;
        }

        internal void Apply(FreeFormElement form, FamilyInPlaceGeometry.Body body)
        {
            MixedMaterials |= body.HasMixedMaterials;
            if (body.MaterialId != ElementId.InvalidElementId)
                ApplyMaterial(form, body.MaterialId);
            if (body.GraphicsStyleId != ElementId.InvalidElementId)
                ApplySubcategory(form, body.GraphicsStyleId);
        }

        private void ApplyMaterial(FreeFormElement form, ElementId materialId)
        {
            var parameter = form.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM);
            var original = source.GetElement(materialId) as Material;
            if (parameter == null || parameter.IsReadOnly || original == null)
            {
                MixedMaterials = true;
                return;
            }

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

            if (parameter.Set(materials[materialId]))
                MaterialsSimplified = true;
            else
                MixedMaterials = true;
        }

        private void ApplySubcategory(FreeFormElement form, ElementId styleId)
        {
            var style = source.GetElement(styleId) as GraphicsStyle;
            var sourceCategory = style == null ? null : style.GraphicsStyleCategory;
            if (sourceCategory == null || sourceCategory.Parent == null)
                return;

            var familyCategory = target.OwnerFamily.FamilyCategory;
            if (familyCategory.Id != sourceCategory.Parent.Id || !familyCategory.CanAddSubcategory)
            {
                SubcategoriesOmitted = true;
                return;
            }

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
                SubcategoriesOmitted = true;
            }
        }
    }
}
