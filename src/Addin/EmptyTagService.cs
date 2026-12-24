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
            if (target.Sheet!=null) return ScanSheets(document,new[]{target.Sheet.UniqueId});
            return ScanCore(document,target.Scope==AnnotationScanScope.EntireProject ? null : target.ViewIds(),null);
        }

        internal static EmptyTagScan ScanSheets(Document document,IEnumerable<string> ids)
        {
            var placements=new Dictionary<ElementId,List<EmptyTagSheet>>();
            foreach (string id in ids.Distinct())
            {
                var sheet=document.GetElement(id) as ViewSheet;
                if (sheet==null || sheet.IsPlaceholder)
                    throw new InvalidOperationException("A selected sheet is no longer available. Choose sheets again.");
                var item=new EmptyTagSheet(sheet);
                foreach (var viewId in sheet.GetAllPlacedViews().Concat(new[]{sheet.Id}))
                {
                    List<EmptyTagSheet> list;
                    if (!placements.TryGetValue(viewId,out list)) placements[viewId]=list=new List<EmptyTagSheet>();
                    list.Add(item);
                }
            }
            if (placements.Count==0) throw new InvalidOperationException("Choose at least one sheet.");
            return ScanCore(document,placements.Keys,placements);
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
                if (views==null)
                {
                    using (var collector=new FilteredElementCollector(document).WherePasses(filter).WhereElementIsNotElementType())
                        foreach (var tag in collector) Add(tags,tag,null,null,ref unreadable);
                }
                else
                {
                    var croppedViews=new Dictionary<ElementId,View>();
                    var collected=new HashSet<ElementId>();
                    foreach (var id in views)
                    {
                        var view=document.GetElement(id) as View;
                        if (view==null || view.IsTemplate || !FilteredElementCollector.IsViewValidForElementIteration(document,id)) continue;
                        bool cropped=crops.IsActive(view);
                        if (cropped) croppedViews[id]=view;
                        using (var collector=new FilteredElementCollector(document,id).WherePasses(filter).WhereElementIsNotElementType())
                            foreach (var tag in collector)
                            {
                                if (cropped) collected.Add(tag.Id);
                                Add(tags,tag,view,placements==null ? null : placements[id],ref unreadable);
                            }
                    }
                    // Revit can omit tags beyond Annotation Crop from view-scoped collectors.
                    // Look up their owners in one pass without opening views or changing crops.
                    if (croppedViews.Count>0)
                    using (var owned=new FilteredElementCollector(document).WherePasses(filter).WhereElementIsNotElementType())
                    {
                        if (croppedViews.Count==1) owned.OwnedByView(croppedViews.Keys.Single());
                        foreach (var tag in owned)
                        {
                            View view;
                            if (!croppedViews.TryGetValue(tag.OwnerViewId,out view) || collected.Contains(tag.Id)
                                || crops.Classify(view,tag)!="Outside") continue;
                            Add(tags,tag,view,placements==null ? null : placements[view.Id],ref unreadable);
                        }
                    }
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
                var expected=tags.Values.Where(c=>c.Material && !c.Orphaned && labels.ContainsKey(c.Tag.Id))
                    .GroupBy(c=>c.Tag.GetTypeId()).ToDictionary(g=>g.Key,g=>g.Max(c=>labels[c.Tag.Id].Count));
                foreach (var item in tags.Values)
                {
                    var tag=item.Tag;
                    string reason;
                    if (!item.Material || item.Orphaned) reason=Classify(item.Orphaned,item.Text);
                    else
                    {
                        List<string> visible;
                        labels.TryGetValue(tag.Id,out visible);
                        int count;
                        expected.TryGetValue(tag.GetTypeId(),out count);
                        reason=MaterialTagCheck.Inspect((IndependentTag)tag,item.Text,visible,count);
                    }
                    if (reason==null) continue;
                    var view=item.View ?? (document.GetElement(tag.OwnerViewId) as View);
                    var row=new EmptyTagFinding(tag.Id,item.Kind,item.Category,reason,view,crops.Classify(view,tag));
                    if (placements!=null) row.SetSheets(item.Sheets.OrderBy(s=>s.Number).ToList());
                    findings.Add(row);
                }
                if (placements==null && findings.Count!=0) ResolveSheets(document,filter,findings);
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

        internal static string Classify(bool orphaned,string text)
        {
            if (orphaned) return "Missing host";
            return TagLabelCheck.Classify(text);
        }

        static void ResolveSheets(Document document, ElementFilter tagFilter, IList<EmptyTagFinding> findings)
        {
            var placements = IndexSheetPlacements(document);
            var visibleTagsByView = new Dictionary<ElementId, HashSet<ElementId>>();
            foreach (var group in findings.GroupBy(item => item.ViewId))
            {
                if (group.Key == ElementId.InvalidElementId) continue;
                var view = document.GetElement(group.Key) as View;
                if (view == null) continue;
                var sourceSheet = view as ViewSheet;
                if (sourceSheet != null)
                {
                    var sheet = new EmptyTagSheet(sourceSheet);
                    foreach (var finding in group) finding.SetSheets(new[] { sheet });
                    continue;
                }

                List<EmptyTagSheet> directSheets;
                placements.TryGetValue(view.Id, out directSheets);
                var primaryId = view.GetPrimaryViewId();
                var primaryView = primaryId == ElementId.InvalidElementId ? view : (document.GetElement(primaryId) as View) ?? view;
                var relatedPlacedViews = primaryView.GetDependentViewIds().Concat(new[] { primaryView.Id })
                    .Where(id => id != view.Id && placements.ContainsKey(id)).ToList();

                foreach (var finding in group)
                {
                    var sheets = new List<EmptyTagSheet>();
                    if (directSheets != null) sheets.AddRange(directSheets);
                    foreach (var relatedViewId in relatedPlacedViews)
                    {
                        HashSet<ElementId> visibleTags;
                        if (!visibleTagsByView.TryGetValue(relatedViewId, out visibleTags))
                        {
                            visibleTags = new HashSet<ElementId>();
                            if (FilteredElementCollector.IsViewValidForElementIteration(document, relatedViewId))
                            {
                                using (var tags = new FilteredElementCollector(document, relatedViewId).WherePasses(tagFilter).WhereElementIsNotElementType())
                                    visibleTags.UnionWith(tags.ToElementIds());
                            }
                            visibleTagsByView.Add(relatedViewId, visibleTags);
                        }
                        if (visibleTags.Contains(finding.TagId)) sheets.AddRange(placements[relatedViewId]);
                    }
                    finding.SetSheets(sheets.Distinct().OrderBy(sheet => sheet.Number).ThenBy(sheet => sheet.Name).ToList());
                }
            }
        }

        static Dictionary<ElementId, List<EmptyTagSheet>> IndexSheetPlacements(Document document)
        {
            var placements = new Dictionary<ElementId, List<EmptyTagSheet>>();
            using (var sheets = new FilteredElementCollector(document).OfClass(typeof(ViewSheet)))
                foreach (ViewSheet sheet in sheets)
                {
                    if (sheet.IsPlaceholder) continue;
                    var location = new EmptyTagSheet(sheet);
                    foreach (var viewId in sheet.GetAllPlacedViews())
                    {
                        List<EmptyTagSheet> locations;
                        if (!placements.TryGetValue(viewId, out locations))
                        {
                            locations = new List<EmptyTagSheet>();
                            placements.Add(viewId, locations);
                        }
                        locations.Add(location);
                    }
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

    internal sealed class EmptyTagFinding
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

        public ElementId TagId { get; private set; }
        public int Number { get; internal set; }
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
