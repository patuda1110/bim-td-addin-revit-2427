using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class AnnotationOverlapType
    {
        internal readonly ElementId CategoryId;
        internal string SetKey { get; private set; }
        public string Name { get; private set; }

        AnnotationOverlapType(ElementId categoryId, string name)
        {
            CategoryId = categoryId;
            SetKey = RevitDispatcher.Id(categoryId).ToString(System.Globalization.CultureInfo.InvariantCulture);
            Name = name;
        }

        internal static IList<AnnotationOverlapType> Collect(Document document)
        {
            var detailItems = new ElementId(BuiltInCategory.OST_DetailComponents);
            var lines = new ElementId(BuiltInCategory.OST_Lines);
            var categories = document.Settings.Categories.Cast<Category>()
                .Where(category => category.CategoryType == CategoryType.Annotation || category.IsTagCategory)
                .ToDictionary(category => category.Id, category => new AnnotationOverlapType(category.Id, category.Name));
            categories[detailItems] = new AnnotationOverlapType(detailItems, "Detail Items");
            categories[lines] = new AnnotationOverlapType(lines, "Detail Lines");
            return categories.Values.OrderBy(type => type.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    internal sealed class AnnotationOverlapPairs
    {
        readonly Dictionary<ElementId, HashSet<ElementId>> matches = new Dictionary<ElementId, HashSet<ElementId>>();
        internal ICollection<ElementId> Categories { get { return matches.Keys; } }

        internal void Add(AnnotationOverlapType first, AnnotationOverlapType second)
        {
            Add(first.CategoryId, second.CategoryId);
            Add(second.CategoryId, first.CategoryId);
        }

        void Add(ElementId first, ElementId second)
        {
            HashSet<ElementId> peers;
            if (!matches.TryGetValue(first, out peers)) matches.Add(first, peers = new HashSet<ElementId>());
            peers.Add(second);
        }

        internal bool Contains(ElementId first, ElementId second)
        {
            HashSet<ElementId> peers;
            return matches.TryGetValue(first, out peers) && peers.Contains(second);
        }
    }
}
