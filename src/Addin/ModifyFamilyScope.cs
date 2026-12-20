using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using UIDocument = Autodesk.Revit.UI.UIDocument;

namespace BimTd.Revit
{
    internal enum FamilyTarget { LoadableType, SystemType, Group, Assembly, InPlace }
    internal enum FamilyScope { Project, ActiveView, Selection }

    internal sealed class ModifyFamilyScope
    {
        internal readonly FamilyTarget Target;
        internal readonly FamilyScope Scope;
        readonly HashSet<ElementId> members;
        internal bool Types { get { return Target != FamilyTarget.InPlace; } }

        internal ModifyFamilyScope(FamilyTarget target, FamilyScope scope, HashSet<ElementId> members = null)
        {
            Target = target;
            Scope = scope;
            this.members = members;
        }

        internal bool Includes(ElementId id) { return Scope == FamilyScope.Project || (members != null && members.Contains(id)); }

        internal static ModifyFamilyScope Read(UIDocument ui, FamilyTarget target, FamilyScope scope)
        {
            if (scope == FamilyScope.Project) return new ModifyFamilyScope(target, scope);
            var doc = ui.Document;
            var ids = new HashSet<ElementId>();
            if (scope == FamilyScope.ActiveView)
            {
                if (!FilteredElementCollector.IsViewValidForElementIteration(doc, ui.ActiveView.Id))
                    throw new InvalidOperationException("This view cannot list visible elements. Choose All or Selection.");
                using (var elements = new FilteredElementCollector(doc, ui.ActiveView.Id).WhereElementIsNotElementType())
                    foreach (var item in elements) ids.Add(item.GetTypeId());
            }
            else
            {
                foreach (var id in ui.Selection.GetElementIds())
                {
                    var element = doc.GetElement(id);
                    if (element == null) continue;
                    var family = element as Family;
                    if (family != null) ids.UnionWith(family.GetFamilySymbolIds());
                    else ids.Add(element is ElementType ? id : element.GetTypeId());
                }
            }
            ids.Remove(ElementId.InvalidElementId);
            if (target == FamilyTarget.InPlace)
                ids = new HashSet<ElementId>(ids.Select(doc.GetElement).OfType<FamilySymbol>()
                    .Where(s => s.Family != null).Select(s => s.Family.Id));
            return new ModifyFamilyScope(target, scope, ids);
        }
    }

}
