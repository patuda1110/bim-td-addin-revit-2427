using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal sealed class AnnotationReviewSelection
    {
        ElementId[] selectedIds;

        internal bool HasSelection { get { return selectedIds != null; } }

        internal void Select(UIDocument ui, params ElementId[] ids)
        {
            var current = ui.Selection.GetElementIds();
            if (Matches(current, ids))
            {
                if (selectedIds != null && !Matches(current, selectedIds)) selectedIds = null;
                return;
            }

            ui.Selection.SetElementIds(ids);
            selectedIds = ids;
        }

        internal void Clear(UIDocument ui)
        {
            var ids = selectedIds;
            if (ids != null && Matches(ui.Selection.GetElementIds(), ids))
                ui.Selection.SetElementIds(new ElementId[0]);
            selectedIds = null;
        }

        static bool Matches(ICollection<ElementId> current, ElementId[] ids)
        {
            return current.Count == ids.Length && ids.All(current.Contains);
        }
    }
}
