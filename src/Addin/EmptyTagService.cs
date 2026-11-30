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
            var findings = new List<EmptyTagFinding>();
            int unreadable = 0;
            using (var tagFilter = new ElementMulticlassFilter(new[] { typeof(IndependentTag), typeof(SpatialElementTag) }))
            {
                if (target.Scope == AnnotationScanScope.EntireProject)
                {
                    using (var tags = new FilteredElementCollector(document).WherePasses(tagFilter).WhereElementIsNotElementType())
                        foreach (var element in tags)
                            ReadTag(document, element, null, findings, ref unreadable);
                }
                else
                {
                    var seen = new HashSet<ElementId>();
                    foreach (var viewId in target.ViewIds())
                    {
                        var view = document.GetElement(viewId) as View;
                        if (view == null || view.IsTemplate || !FilteredElementCollector.IsViewValidForElementIteration(document, viewId))
                            continue;

                        using (var tags = new FilteredElementCollector(document, viewId).WherePasses(tagFilter).WhereElementIsNotElementType())
                            foreach (var element in tags)
                                if (seen.Add(element.Id))
                                    ReadTag(document, element, view, findings, ref unreadable);
                    }
                }

                if (target.Sheet != null)
                {
                    var sheet = new EmptyTagSheet(target.Sheet);
                    foreach (var finding in findings) finding.SetSheets(new[] { sheet });
                }
                else if (findings.Count > 0)
                    ResolveSheets(document, tagFilter, findings);
            }
            return new EmptyTagScan(findings.OrderBy(item => item.Category, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.SourceView, StringComparer.CurrentCultureIgnoreCase).ThenBy(item => item.ElementId)
                .ToList(), unreadable);
        }

        static void ReadTag(Document document, Element element, View visibleView, IList<EmptyTagFinding> findings, ref int unreadable)
        {
            var independent = element as IndependentTag;
            var spatial = element as SpatialElementTag;
            var category = element.Category;
            bool keynote = category != null && RevitDispatcher.Id(category.Id) == (long)BuiltInCategory.OST_KeynoteTags;
            // IndependentTag also represents annotation symbols that have no tag text.
            if (spatial == null && (independent == null || (!keynote && (category == null || !category.IsTagCategory)))) return;

            string reason;
            try
            {
                bool orphaned = independent != null ? independent.IsOrphaned : spatial.IsOrphaned;
                string text = orphaned ? null : independent != null ? independent.TagText : spatial.TagText;
                reason = Classify(orphaned, text);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException)
            {
                unreadable++;
                return;
            }

            if (reason == null) return;

            var ownerId = element.OwnerViewId;
            var view = visibleView ?? (ownerId == ElementId.InvalidElementId ? null : document.GetElement(ownerId) as View);
            string kind = keynote ? "Keynote" : "Tag";
            findings.Add(new EmptyTagFinding(element.Id, kind, category == null ? kind : category.Name, reason, view));
        }

        internal static string Classify(bool orphaned, string text)
        {
            if (orphaned) return "Missing host";
            if (string.IsNullOrWhiteSpace(text)) return "Blank text";
            if (text.All(character => character == '?' || char.IsWhiteSpace(character))) return "Question mark";
            return null;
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
        internal EmptyTagFinding(ElementId tagId, string kind, string category, string reason, View view)
        {
            TagId = tagId;
            ElementId = RevitDispatcher.Id(tagId);
            Kind = kind;
            Category = category;
            Reason = reason;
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
