using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal static class EmptyTagService
    {
        internal static EmptyTagScan Scan(Document document, AnnotationScanTarget target)
        {
            var sheet=target.Sheet ?? target.ActiveView as ViewSheet;
            if (target.Scope!=AnnotationScanScope.EntireProject && sheet!=null)
                return ScanSheets(document,new[]{sheet.UniqueId});
            var placements=IndexSheetPlacements(document);
            if (target.Scope==AnnotationScanScope.CurrentView)
            {
                var id=target.ActiveView.Id;
                if (!placements.ContainsKey(id))
                    throw new InvalidOperationException("This view is not placed on a sheet. Choose a placed view.");
                return ScanCore(document,new[]{id},placements);
            }
            return ScanCore(document,placements.Keys,placements);
        }

        internal static EmptyTagScan ScanSheets(Document document,IEnumerable<string> ids)
        {
            var placements=new Dictionary<ElementId,List<EmptyTagSheet>>();
            var chosen=ids.Distinct().ToArray();
            if (chosen.Length==0) throw new InvalidOperationException("Choose at least one sheet.");
            foreach (string id in chosen)
            {
                var sheet=document.GetElement(id) as ViewSheet;
                if (sheet==null || sheet.IsPlaceholder)
                    throw new InvalidOperationException("A selected sheet is no longer available. Choose sheets again.");
                IndexSheet(sheet,placements);
            }
            return ScanCore(document,placements.Keys,placements);
        }

        static void IndexSheet(ViewSheet sheet,Dictionary<ElementId,List<EmptyTagSheet>> placements)
        {
            var location=new EmptyTagSheet(sheet);
            foreach (var id in sheet.GetAllPlacedViews())
            {
                List<EmptyTagSheet> list;
                if (!placements.TryGetValue(id,out list)) placements[id]=list=new List<EmptyTagSheet>();
                list.Add(location);
            }
        }

        sealed class Candidate
        {
            internal Element Tag;
            internal View View;
            internal string Kind,Category;
            internal bool Orphaned,Material;
            internal string Text;
            internal readonly HashSet<EmptyTagSheet> Sheets=new HashSet<EmptyTagSheet>();
        }

        static EmptyTagScan ScanCore(Document document,IEnumerable<ElementId> views,Dictionary<ElementId,List<EmptyTagSheet>> placements)
        {
            var findings=new List<EmptyTagFinding>();
            var tags=new Dictionary<ElementId,Candidate>();
            var crops=new TagAnnotationCrop();
            int unreadable=0;
            using (var filter=new ElementMulticlassFilter(new[]{typeof(IndependentTag),typeof(SpatialElementTag)}))
            {
                // Filter by owner before reading any text. A dependent view can also
                // display tags owned by its primary or siblings, so resolve visibility there.
                var owners=new HashSet<ElementId>();
                var dependent=new List<ElementId>();
                foreach (var id in views)
                {
                    var view=document.GetElement(id) as View;
                    if (view==null || view.IsTemplate || !FilteredElementCollector.IsViewValidForElementIteration(document,id)) continue;
                    if (view.GetPrimaryViewId()!=ElementId.InvalidElementId || view.GetDependentViewIds().Count!=0)
                        dependent.Add(id);
                    else owners.Add(id);
                }
                // A long chain of OR filters is expensive for hundreds of sheets. Use one
                // tag collector and a constant-time ownership check for large sets.
                if (owners.Count>0)
                using (var owned=new FilteredElementCollector(document).WherePasses(filter).WhereElementIsNotElementType())
                {
                    if (owners.Count==1) owned.OwnedByView(owners.First());
                    var sources=new Dictionary<ElementId,View>();
                    foreach (var tag in owned)
                    {
                        if (!owners.Contains(tag.OwnerViewId)) continue;
                        View source;
                        if (!sources.TryGetValue(tag.OwnerViewId,out source))
                            sources[tag.OwnerViewId]=source=(View)document.GetElement(tag.OwnerViewId);
                        Add(tags,tag,source,placements[source.Id],ref unreadable);
                    }
                }
                foreach (var id in dependent)
                {
                    var view=(View)document.GetElement(id);
                    var seen=new HashSet<ElementId>();
                    using (var visible=new FilteredElementCollector(document,id).WherePasses(filter).WhereElementIsNotElementType())
                        foreach (var tag in visible)
                        {
                            seen.Add(tag.Id);
                            Add(tags,tag,view,placements[id],ref unreadable);
                        }
                    if (!crops.IsActive(view)) continue;
                    using (var owned=new FilteredElementCollector(document).OwnedByView(id).WherePasses(filter).WhereElementIsNotElementType())
                        foreach (var tag in owned)
                            if (!seen.Contains(tag.Id) && crops.Classify(view,tag)=="Outside")
                                Add(tags,tag,view,placements[id],ref unreadable);
                }

                // TagText can be empty for material tags even when a label is drawn.
                // Read the visible annotation strings once per relevant view, only during Scan.
                var labels=new Dictionary<ElementId,List<string>>();
                foreach (var group in tags.Values.Where(c=>c.Material && !c.Orphaned)
                    .GroupBy(c=>c.View==null ? c.Tag.OwnerViewId : c.View.Id))
                {
                    var view=document.GetElement(group.Key) as View;
                    if (view!=null && !view.IsTemplate) MaterialLabelReader.Read(document,view,group.Select(c=>c.Tag.Id),labels);
                }
                foreach (var item in tags.Values)
                {
                    var tag=item.Tag;
                    string reason;
                    if (!item.Material || item.Orphaned) reason=Classify(item.Orphaned,item.Text);
                    else
                    {
                        List<string> visible;
                        labels.TryGetValue(tag.Id,out visible);
                        reason=MaterialTagCheck.Inspect((IndependentTag)tag,item.Text,visible);
                        // Revit can return empty TagText for an intact material tag which was not drawn.
                        if (reason==null && visible==null && String.IsNullOrWhiteSpace(item.Text)) unreadable++;
                    }
                    if (reason==null) continue;
                    var view=item.View ?? (document.GetElement(tag.OwnerViewId) as View);
                    var row=new EmptyTagFinding(tag.Id,item.Kind,item.Category,reason,view,crops.Classify(view,tag));
                    row.TagUniqueId=tag.UniqueId;
                    row.SetSheets(item.Sheets.OrderBy(s=>s.Number).ToList());
                    findings.Add(row);
                }
            }
            return new EmptyTagScan(findings.OrderBy(item=>item.Category,StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item=>item.SourceView,StringComparer.CurrentCultureIgnoreCase).ThenBy(item=>item.ElementId).ToList(),unreadable);
        }

        static void Add(Dictionary<ElementId,Candidate> tags,Element element,View view,List<EmptyTagSheet> sheets,ref int unreadable)
        {
            Candidate row;
            if (!tags.TryGetValue(element.Id,out row))
            {
                var independent=element as IndependentTag;
                var spatial=element as SpatialElementTag;
                var category=element.Category;
                long categoryId=category==null ? 0 : RevitDispatcher.Id(category.Id);
                bool keynote=categoryId==(long)BuiltInCategory.OST_KeynoteTags;
                bool material=independent!=null && (categoryId==(long)BuiltInCategory.OST_MaterialTags || independent.IsMaterialTag);
                if (spatial==null && (independent==null || (!keynote && !material && (category==null || !category.IsTagCategory)))) return;
                string kind=material ? "Material Tag" : keynote ? "Keynote" : "Tag";
                row=new Candidate {Tag=element,View=view,Material=material,Kind=kind,Category=category==null?kind:category.Name};
                try
                {
                    row.Orphaned=independent!=null ? independent.IsOrphaned : spatial.IsOrphaned;
                    if (!row.Orphaned) row.Text=independent!=null ? independent.TagText : spatial.TagText;
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException)
                {
                    if (!material) { unreadable++; return; }
                }
                // Keep only potential issues in memory for ordinary tags.
                if (!material && Classify(row.Orphaned,row.Text)==null) return;
                tags.Add(element.Id,row);
            }
            if (sheets!=null) row.Sheets.UnionWith(sheets);
        }

        // No tag collection, view export or document regeneration on Reload.
        internal static bool RefreshListed(Document document, EmptyTagFinding row, TagAnnotationCrop crops)
        {
            var tag=document.GetElement(row.TagId);
            if (tag==null || tag.UniqueId!=row.TagUniqueId) return false;
            var view=document.GetElement(row.ViewId) as View;
            var independent=tag as IndependentTag;
            var spatial=tag as SpatialElementTag;
            if (view==null || (independent==null && spatial==null)) return false;
            try
            {
                bool orphaned=independent!=null ? independent.IsOrphaned : spatial.IsOrphaned;
                string text=orphaned ? null : independent!=null ? independent.TagText : spatial.TagText;
                string reason;
                if (row.Kind=="Material Tag" && !orphaned)
                {
                    reason=MaterialTagCheck.Inspect(independent,text,null);
                    // Only Scan can read rendered labels. Keep ambiguous issues until then.
                    if (String.IsNullOrWhiteSpace(text) && reason==null) reason=row.Reason;
                }
                else reason=Classify(orphaned,text);
                if (reason==null) return false;
                row.Refresh(reason,view.Name,crops.Classify(view,tag));
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { return true; }
            return true;
        }

        internal static string Classify(bool orphaned,string text)
        {
            if (orphaned) return "Missing host";
            return TagLabelCheck.Classify(text);
        }

        static Dictionary<ElementId, List<EmptyTagSheet>> IndexSheetPlacements(Document document)
        {
            var placements = new Dictionary<ElementId, List<EmptyTagSheet>>();
            using (var sheets = new FilteredElementCollector(document).OfClass(typeof(ViewSheet)))
                foreach (ViewSheet sheet in sheets)
                {
                    if (sheet.IsPlaceholder) continue;
                    IndexSheet(sheet,placements);
                }
            return placements;
        }
    }

    internal sealed class EmptyTagScan
    {
        internal EmptyTagScan(IList<EmptyTagFinding> findings, int unreadableTagCount)
        {
            Findings = findings;
            UnreadableTagCount = unreadableTagCount;
        }

        public IList<EmptyTagFinding> Findings { get; private set; }
        public int UnreadableTagCount { get; private set; }
    }

    internal sealed class EmptyTagFinding : System.ComponentModel.INotifyPropertyChanged
    {
        internal EmptyTagFinding(ElementId tagId, string kind, string category, string reason, View view, string annotationCrop)
        {
            TagId = tagId;
            ElementId = RevitDispatcher.Id(tagId);
            Kind = kind;
            Category = category;
            Reason = reason;
            AnnotationCrop = annotationCrop;
            ViewId = view == null ? Autodesk.Revit.DB.ElementId.InvalidElementId : view.Id;
            SourceView = view == null ? "Unavailable" : view.Name;
            CanOpenSource = view != null && !view.IsTemplate;
            SetSheets(new EmptyTagSheet[0]);
        }

        internal string TagUniqueId { get; set; }
        public ElementId TagId { get; private set; }
        internal int ScanPosition { get; set; }
        int number;
        public int Number
        {
            get { return number; }
            internal set { if (number!=value) { number=value; Changed("Number"); } }
        }
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        void Changed(string name)
        {
            var handler=PropertyChanged;
            if (handler!=null) handler(this,new System.ComponentModel.PropertyChangedEventArgs(name));
        }
        internal void Refresh(string reason,string view,string crop)
        {
            if (reason!=Reason) { Reason=reason; Changed("Reason"); }
            if (view!=SourceView) { SourceView=view; Changed("SourceView"); }
            if (crop!=AnnotationCrop) { AnnotationCrop=crop; Changed("AnnotationCrop"); }
        }
        public long ElementId { get; private set; }
        public string Kind { get; private set; }
        public string Category { get; private set; }
        public string AnnotationCrop { get; private set; }
        public string Reason { get; private set; }
        public ElementId ViewId { get; private set; }
        public string SourceView { get; private set; }
        public bool CanOpenSource { get; private set; }
        public IList<EmptyTagSheet> Sheets { get; private set; }
        public bool HasSheets { get { return Sheets.Count > 0; } }
        public string SheetLocations { get; private set; }

        internal void SetSheets(IList<EmptyTagSheet> sheets)
        {
            Sheets = sheets;
            SheetLocations = HasSheets ? string.Join(", ", sheets.Select(sheet => sheet.Number)) : "Not placed";
        }
    }

    internal sealed class EmptyTagSheet
    {
        internal EmptyTagSheet(ViewSheet sheet)
        {
            Id = sheet.Id;
            Number = sheet.SheetNumber;
            Name = sheet.Name;
        }

        public ElementId Id { get; private set; }
        public string Number { get; private set; }
        public string Name { get; private set; }
        public string Label { get { return Number + " - " + Name; } }
    }
}
