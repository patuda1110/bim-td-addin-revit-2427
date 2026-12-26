using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed partial class PatternDefinitionService
    {
        // The Pattern command is modal. Reuse the same override index until a change or undo.
        HashSet<ElementId> overrides;
        void MarkUsage(string key,IList<PatternDefinition> rows)
        {
            if (rows.Count==0) return;
            var used=new HashSet<ElementId>();
            if (key=="style")
            {
                using (var curves=new FilteredElementCollector(document).OfClass(typeof(CurveElement)))
                    foreach (CurveElement curve in curves)
                    {
                        var style=curve.LineStyle as GraphicsStyle;
                        if (style!=null && style.GraphicsStyleCategory!=null) used.Add(style.GraphicsStyleCategory.Id);
                    }
            }
            else if (key==PatternDefinitionPolicy.MaterialKey)
            {
#if REVIT2023 || REVIT2022
                // Revit 2023 has no GetAllUnusedElements. Apply a quick filter to
                // each collector before iterating, including unplaced family types.
                foreach (bool typesOnly in new[]{true,false})
                using (var elements=new FilteredElementCollector(document))
                {
                    if (typesOnly) elements.WhereElementIsElementType();
                    else elements.WhereElementIsNotElementType();
                    foreach (Element item in elements)
                    {
                        if (item.Category==null || item.Category.CategoryType!=CategoryType.Model) continue;
                        used.UnionWith(item.GetMaterialIds(false));
                        if (!typesOnly) used.UnionWith(item.GetMaterialIds(true));
                    }
                }
                foreach (Category cat in document.Settings.Categories)
                {
                    if (cat.Material!=null) used.Add(cat.Material.Id);
                    if (cat.SubCategories!=null)
                        foreach (Category child in cat.SubCategories)
                            if (child.Material!=null) used.Add(child.Material.Id);
                }
#else
                var unused=new HashSet<string>(document.GetAllUnusedElements(new HashSet<ElementId>()).Select(IdText));
                foreach (var row in rows) row.InUse=!unused.Contains(row.Id);
                return;
#endif
            }
            else
            {
                if (key=="fill")
                {
                    using (var materials=new FilteredElementCollector(document).OfClass(typeof(Material)))
                        foreach (Material material in materials)
                        {
                            used.Add(material.SurfaceForegroundPatternId); used.Add(material.SurfaceBackgroundPatternId);
                            used.Add(material.CutForegroundPatternId); used.Add(material.CutBackgroundPatternId);
                        }
                    using (var regions=new FilteredElementCollector(document).OfClass(typeof(FilledRegionType)))
                        foreach (FilledRegionType region in regions)
                        {
                            used.Add(region.ForegroundPatternId);
                            used.Add(region.BackgroundPatternId);
                        }
                    using (var schemes=new FilteredElementCollector(document).OfClass(typeof(ColorFillScheme)))
                        foreach (ColorFillScheme scheme in schemes)
                            foreach (var entry in scheme.GetEntries()) used.Add(entry.FillPatternId);
                }
                // Type parameters include patterns for detail components, regions and
                // other definitions that do not expose a dedicated graphics property.
                using (var types=new FilteredElementCollector(document).WhereElementIsElementType())
                    foreach (Element type in types)
                        foreach (Parameter parameter in type.Parameters)
                            if (parameter.StorageType==StorageType.ElementId && parameter.HasValue)
                                used.Add(parameter.AsElementId());
                if (overrides==null) overrides=ReadGraphicsPatterns();
                used.UnionWith(overrides);
            }
            var keys=new HashSet<string>(used.Where(x=>x!=null && x!=ElementId.InvalidElementId).Select(IdText));
            foreach (var row in rows) row.InUse=keys.Contains(row.Id);
        }

        HashSet<ElementId> ReadGraphicsPatterns()
        {
            var used=new HashSet<ElementId>();
            var categories=new List<Category>();
            foreach (Category parent in document.Settings.Categories)
            {
                categories.Add(parent);
                if (parent.SubCategories!=null) categories.AddRange(parent.SubCategories.Cast<Category>());
            }
            foreach (var category in categories)
                foreach (var kind in new[]{GraphicsStyleType.Projection,GraphicsStyleType.Cut})
                {
                    if (kind==GraphicsStyleType.Cut && !category.IsCuttable) continue;
                    try { used.Add(category.GetLinePatternId(kind)); }
                    catch (Autodesk.Revit.Exceptions.ApplicationException) { /* No line graphics for this category. */ }
                }
            using (var views=new FilteredElementCollector(document).OfClass(typeof(View)))
            foreach (View view in views)
            {
                if (!view.AreGraphicsOverridesAllowed()) continue;
                foreach (var id in view.GetFilters())
                    using (var settings=view.GetFilterOverrides(id)) Track(used,settings);
                foreach (var category in categories)
                {
                    if (!view.IsCategoryOverridable(category.Id)) continue;
                    using (var settings=view.GetCategoryOverrides(category.Id)) Track(used,settings);
                }
            }
            return used;
        }

        static void Track(HashSet<ElementId> used,OverrideGraphicSettings settings)
        {
            used.Add(settings.ProjectionLinePatternId); used.Add(settings.CutLinePatternId);
            used.Add(settings.SurfaceForegroundPatternId); used.Add(settings.SurfaceBackgroundPatternId);
            used.Add(settings.CutForegroundPatternId); used.Add(settings.CutBackgroundPatternId);
        }
    }
}
