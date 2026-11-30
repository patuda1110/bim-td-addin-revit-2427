using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal static partial class AutoElevationPlacement
    {
        // A scan lives only for one modal command invocation. The command changes spot annotations,
        // while the cached inputs describe model geometry and the host view's model visibility.
        internal sealed class ViewScan
        {
            private readonly Document document;
            private readonly View view;
            private readonly ViewFrame frame;
            private readonly bool wireframe;
            private readonly bool allowSectionCut;
            private readonly bool temporaryHide;
            private readonly List<HostCandidate> localHosts = new List<HostCandidate>();
            private readonly Dictionary<ElementId, VisibleLink> links = new Dictionary<ElementId, VisibleLink>();
            private readonly Dictionary<HostKey, HostCandidate> linkedHosts = new Dictionary<HostKey, HostCandidate>();
            private readonly List<string> visibilityErrors = new List<string>();
            private HashSet<HostKey> drawnHosts;
            private bool readLocal;
            private bool readDrawing;

            internal ViewScan(Document document, View view)
            {
                this.document = document;
                this.view = view;
                frame = new ViewFrame(view);
                wireframe = view.DisplayStyle == DisplayStyle.Wireframe;
                allowSectionCut = view.ViewType == ViewType.Section || view.ViewType == ViewType.Detail;
                temporaryHide = view.IsInTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate);
            }

            internal ViewFrame Frame { get { return frame; } }

            internal IEnumerable<bool> CheckAvailability(AutoElevationResult result)
            {
                if (IsSpotCategoryHidden(document, view))
                {
                    result.Errors.Add("The Spot Elevations category is hidden in this view.");
                    yield break;
                }

                ReadLocalCandidates();
                yield return true;
                // Joined host cut edges can be drawn under the ID of an adjacent joined element.
                // A clipped section cut is sufficient for these hosts without exporting the view.
                if (wireframe || allowSectionCut)
                {
                    foreach (var candidate in localHosts)
                    {
                        AddAvailability(result, candidate, wireframe);
                        if (result.FloorsAvailable && result.CeilingsAvailable) yield break;
                        yield return true;
                    }
                }

                foreach (var link in links.Values)
                {
                    ReadNativeLinkCandidates(link);
                    yield return true;
                }

#if REVIT2022 || REVIT2023
                var needsDrawing = links.Count > 0;
#else
                if (wireframe || allowSectionCut)
                {
                    foreach (var candidate in linkedHosts.Values)
                    {
                        AddAvailability(result, candidate, wireframe);
                        if (result.FloorsAvailable && result.CeilingsAvailable) yield break;
                        yield return true;
                    }
                }
                var needsDrawing = !wireframe && linkedHosts.Values.Any(candidate => MightAddProjection(result, candidate));
#endif
                needsDrawing |= !wireframe && localHosts.Any(candidate => MightAddProjection(result, candidate));
                if (needsDrawing)
                {
                    ReadDrawnHosts();
                    yield return true;
                }

                foreach (var candidate in localHosts.Concat(linkedHosts.Values))
                {
                    if (!MissingCategory(result, candidate) || !AllowsProjection(candidate)) continue;
                    AddAvailability(result, candidate, true);
                    if (result.FloorsAvailable && result.CeilingsAvailable) yield break;
                    yield return true;
                }
                foreach (var error in visibilityErrors) result.Errors.Add(error);
                result.VisibilityChecked = visibilityErrors.Count == 0;
            }

            internal List<ElevationTarget> ReadTargets(AutoElevationSettings settings, AutoElevationResult result, SurfaceBounds bounds)
            {
                ReadLocalCandidates();
                foreach (var link in links.Values) ReadNativeLinkCandidates(link);

                bool wantsFloor = HasType(settings.FloorTypeId);
                bool wantsCeiling = HasType(settings.CeilingTypeId);
                Func<HostCandidate, bool> applies = candidate => candidate.Floor ? wantsFloor : wantsCeiling;
                bool needsDrawing = !wireframe && (localHosts.Any(applies) || linkedHosts.Values.Any(applies));
#if REVIT2022 || REVIT2023
                needsDrawing |= (wantsFloor || wantsCeiling) && links.Count > 0;
#endif
                if (needsDrawing) ReadDrawnHosts();

                var surfaces = new List<ElevationTarget>();
                foreach (var candidate in localHosts.Concat(linkedHosts.Values).Where(applies))
                {
                    bool projected = AllowsProjection(candidate);
                    if (!projected && !AllowsSectionCut(candidate)) continue;
                    var geometry = ReadGeometry(candidate);
                    if (geometry.Error != null)
                    {
                        result.Targets++;
                        result.Failed++;
                        result.Errors.Add(geometry.Error);
                    }
                    var extent = projected ? geometry.ProjectedBounds : geometry.CutBounds;
                    bounds.Include(extent.Min, extent.Max);
                    surfaces.AddRange(projected ? geometry.Projected : geometry.Cut);
                }
                result.FloorsAvailable = surfaces.Any(surface => surface.Floor);
                result.CeilingsAvailable = surfaces.Any(surface => !surface.Floor);
                result.VisibilityChecked = visibilityErrors.Count == 0;
                foreach (var error in visibilityErrors) result.Errors.Add(error);
                return CombineEqualElevations(surfaces);
            }

            private static bool MissingCategory(AutoElevationResult result, HostCandidate candidate)
            {
                return candidate.Floor ? !result.FloorsAvailable : !result.CeilingsAvailable;
            }

            private static bool MightAddProjection(AutoElevationResult result, HostCandidate candidate)
            {
                return MissingCategory(result, candidate) && (candidate.Geometry == null || candidate.Geometry.Projected.Count > 0);
            }

            private void AddAvailability(AutoElevationResult result, HostCandidate candidate, bool projections)
            {
                if (!MissingCategory(result, candidate)) return;
                var geometry = ReadGeometry(candidate);
                if ((projections ? geometry.Projected : geometry.Cut).Count == 0)
                {
                    if (geometry.Error != null && !result.Errors.Contains(geometry.Error)) result.Errors.Add(geometry.Error);
                    return;
                }
                if (candidate.Floor) result.FloorsAvailable = true;
                else result.CeilingsAvailable = true;
            }

            private bool AllowsProjection(HostCandidate candidate)
            {
#if REVIT2022 || REVIT2023
                if (wireframe && candidate.Link == null) return true;
#else
                if (wireframe) return true;
#endif
                return drawnHosts != null && drawnHosts.Contains(candidate.Key);
            }

            private bool AllowsSectionCut(HostCandidate candidate)
            {
#if REVIT2022 || REVIT2023
                return allowSectionCut && candidate.Link == null;
#else
                return allowSectionCut;
#endif
            }

            private void ReadLocalCandidates()
            {
                if (readLocal) return;
                var categories = new[] { BuiltInCategory.OST_Floors, BuiltInCategory.OST_Ceilings, BuiltInCategory.OST_RvtLinks };
                using (var collector = new FilteredElementCollector(document, view.Id)
                    .WhereElementIsNotElementType().WherePasses(new ElementMulticategoryFilter(categories)))
                {
                    foreach (var element in collector)
                    {
                        if (element.IsHidden(view) || (element.Category != null && view.GetCategoryHidden(element.Category.Id)) ||
                            (temporaryHide && !view.IsElementVisibleInTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate, element.Id)))
                            continue;

                        var instance = element as RevitLinkInstance;
                        if (instance != null)
                        {
                            var linkedDocument = instance.GetLinkDocument();
                            if (linkedDocument != null && frame.MightIntersect(instance.get_BoundingBox(null), null))
                                links.Add(instance.Id, new VisibleLink(instance, linkedDocument));
                        }
                        else if ((element is Floor || element is Ceiling) &&
                            frame.MightIntersect(element.get_BoundingBox(null), null))
                            localHosts.Add(new HostCandidate((HostObject)element, null));
                    }
                }
                localHosts.Sort((first, second) => StringComparer.Ordinal.Compare(first.Host.Id.ToString(), second.Host.Id.ToString()));
                readLocal = true;
            }

            private void ReadNativeLinkCandidates(VisibleLink link)
            {
#if !REVIT2022 && !REVIT2023
                if (link.NativeCandidatesRead) return;
                var candidates = new List<HostCandidate>();
                try
                {
                    var categories = new[] { BuiltInCategory.OST_Floors, BuiltInCategory.OST_Ceilings };
                    using (var collector = new FilteredElementCollector(document, view.Id, link.Instance.Id)
                        .WhereElementIsNotElementType().WherePasses(new ElementMulticategoryFilter(categories)))
                    {
                        foreach (var element in collector)
                        {
                            if ((element is Floor || element is Ceiling) && link.Document.Equals(element.Document) &&
                                frame.MightIntersect(element.get_BoundingBox(null), link.ToHost))
                                candidates.Add(new HostCandidate((HostObject)element, link));
                        }
                    }
                    foreach (var candidate in candidates) linkedHosts.Add(candidate.Key, candidate);
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException exception)
                {
                    visibilityErrors.Add("Could not check linked model " + link.Instance.Name + ". " + exception.Message);
                }
                link.NativeCandidatesRead = true;
#endif
            }

            private void ReadDrawnHosts()
            {
                if (readDrawing) return;
                readDrawing = true;
                try
                {
                    var drawing = new VisibleHostDrawing(document, localHosts.Select(candidate => candidate.Host.Id), links, linkedHosts);
                    using (var exporter = new CustomExporter(document, drawing)
                    {
                        Export2DForceDisplayStyle = DisplayStyle.HLR,
                        Export2DIncludingAnnotationObjects = false,
                        Export2DGeometricObjectsIncludingPatternLines = false,
                        // With geometric objects disabled, Revit 2023 can omit the linked line callbacks.
                        IncludeGeometricObjects = true,
                        ShouldStopOnError = true
                    })
                        exporter.Export(view);
                    drawnHosts = drawing.VisibleIds;
#if REVIT2022 || REVIT2023
                    foreach (var pair in drawing.LinkedElements)
                    {
                        if (!drawnHosts.Contains(pair.Key)) continue;
                        var link = links[pair.Key.LinkId];
                        if (!frame.MightIntersect(pair.Value.get_BoundingBox(null), link.ToHost)) continue;
                        var candidate = new HostCandidate(pair.Value, link);
                        linkedHosts.Add(candidate.Key, candidate);
                    }
#endif
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException exception)
                {
                    drawnHosts = null;
                    visibilityErrors.Add("Could not verify projected surfaces in this view. " + exception.Message);
                }
            }

            private HostGeometry ReadGeometry(HostCandidate candidate)
            {
                if (candidate.Geometry != null) return candidate.Geometry;

                var geometry = new HostGeometry();
                try
                {
                    var references = GetSurfaceReferences(candidate.Host, candidate.Floor);
                    if (references.Count == 0)
                        geometry.Error = Describe(candidate, "No model surface reference is available.");
                    foreach (var reference in references)
                    {
                        using (var face = candidate.Host.GetGeometryObjectFromReference(reference) as Face)
                        {
                            if (face == null) continue;
                            var stableReference = GetPlacementReference(candidate, reference);
                            if (stableReference == null) continue;

                            List<SpotAnchor> cut;
                            var projected = ReadAnchors(frame, face, stableReference,
                                candidate.Link == null ? null : candidate.Link.ToHost,
                                candidate.Link == null ? null : candidate.Link.FromHost,
                                geometry.ProjectedBounds, geometry.CutBounds, out cut);
                            var target = MakeTarget(candidate.Floor, projected);
                            if (target == null) continue;
                            geometry.Projected.Add(target);
                            if (ReferenceEquals(projected, cut)) geometry.Cut.Add(target);
                        }
                    }
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException exception)
                {
                    geometry.Error = Describe(candidate, exception.Message);
                }
                candidate.Geometry = geometry;
                return geometry;
            }

            private string GetPlacementReference(HostCandidate candidate, Reference reference)
            {
                if (candidate.Link == null) return StableReference(document, reference);
                using (var placement = reference.CreateLinkReference(candidate.Link.Instance))
                {
                    if (placement == null || placement.ElementId != candidate.Link.Instance.Id ||
                        placement.LinkedElementId != candidate.Host.Id) return null;
                    return StableReference(document, placement);
                }
            }

            private ElevationTarget MakeTarget(bool floor, List<SpotAnchor> anchors)
            {
                var ordered = anchors.OrderByDescending(anchor => anchor.SpanWidth)
                    .ThenByDescending(anchor => anchor.Point.Z).ToList();
                if (ordered.Count == 0) return null;
                // A sloped face has one representative height in this view.
                double height = frame.ToModel(ordered[0].Point).Z;
                ordered.RemoveAll(anchor => Math.Abs(frame.ToModel(anchor.Point).Z - height) > HeightTolerance);
                return new ElevationTarget(floor, height, ordered);
            }

            private static string Describe(HostCandidate candidate, string reason)
            {
                return (candidate.Floor ? "Floor " : "Ceiling ") + candidate.Host.Id +
                    (candidate.Link == null ? "" : " in " + candidate.Link.Instance.Name) + ": " + reason;
            }
        }

        private struct HostKey : IEquatable<HostKey>
        {
            internal readonly ElementId LinkId;
            internal readonly ElementId HostId;

            internal HostKey(ElementId linkId, ElementId hostId)
            {
                LinkId = linkId;
                HostId = hostId;
            }

            public bool Equals(HostKey other) { return LinkId == other.LinkId && HostId == other.HostId; }
            public override bool Equals(object obj) { return obj is HostKey && Equals((HostKey)obj); }
            public override int GetHashCode() { return (LinkId.GetHashCode() * 397) ^ HostId.GetHashCode(); }
        }

        private sealed class HostCandidate
        {
            internal readonly HostObject Host;
            internal readonly VisibleLink Link;
            internal readonly HostKey Key;
            internal readonly bool Floor;
            internal HostGeometry Geometry;

            internal HostCandidate(HostObject host, VisibleLink link)
            {
                Host = host;
                Link = link;
                Key = new HostKey(link == null ? ElementId.InvalidElementId : link.Instance.Id, host.Id);
                Floor = host is Floor;
            }
        }

        private sealed class HostGeometry
        {
            internal readonly List<ElevationTarget> Cut = new List<ElevationTarget>();
            internal readonly List<ElevationTarget> Projected = new List<ElevationTarget>();
            internal readonly SurfaceBounds CutBounds = new SurfaceBounds();
            internal readonly SurfaceBounds ProjectedBounds = new SurfaceBounds();
            internal string Error;
        }

        private sealed class VisibleLink
        {
            internal readonly RevitLinkInstance Instance;
            internal readonly Document Document;
            internal readonly Transform ToHost;
            internal readonly Transform FromHost;
#if !REVIT2022 && !REVIT2023
            internal bool NativeCandidatesRead;
#endif

            internal VisibleLink(RevitLinkInstance instance, Document document)
            {
                Instance = instance;
                Document = document;
                ToHost = instance.GetTransform();
                FromHost = ToHost.Inverse;
            }
        }

        private sealed class VisibleHostDrawing : IExportContext2D
        {
            private readonly Document document;
            private readonly HashSet<ElementId> localIds;
            private readonly Dictionary<ElementId, VisibleLink> links;
#if REVIT2022 || REVIT2023
            internal readonly Dictionary<HostKey, HostObject> LinkedElements = new Dictionary<HostKey, HostObject>();
#else
            private readonly Dictionary<HostKey, HostCandidate> linkedHosts;
#endif
            internal readonly HashSet<HostKey> VisibleIds = new HashSet<HostKey>();
            private HostKey? currentHost;

            internal VisibleHostDrawing(Document document, IEnumerable<ElementId> localIds,
                Dictionary<ElementId, VisibleLink> links, Dictionary<HostKey, HostCandidate> linkedHosts)
            {
                this.document = document;
                this.localIds = new HashSet<ElementId>(localIds);
                this.links = links;
#if !REVIT2022 && !REVIT2023
                this.linkedHosts = linkedHosts;
#endif
            }

            public RenderNodeAction OnElementBegin2D(ElementNode node)
            {
                currentHost = null;
                VisibleLink link;
                if (document.Equals(node.Document))
                {
                    if (localIds.Contains(node.ElementId))
                        currentHost = new HostKey(ElementId.InvalidElementId, node.ElementId);
                }
                else if (node.LinkInstanceId != null && links.TryGetValue(node.LinkInstanceId, out link) &&
                    link.Document.Equals(node.Document))
                {
                    var key = new HostKey(link.Instance.Id, node.ElementId);
#if REVIT2022 || REVIT2023
                    // The native visibility collector only exists from Revit 2024 onwards.
                    // On older versions, accept only outputs attributed to the actual link instance.
                    if (!VisibleIds.Contains(key))
                    {
                        var host = link.Document.GetElement(node.ElementId);
                        if (host is Floor || host is Ceiling)
                        {
                            LinkedElements[key] = (HostObject)host;
                            currentHost = key;
                        }
                    }
#else
                    if (linkedHosts.ContainsKey(key)) currentHost = key;
#endif
                }
                return RenderNodeAction.Proceed;
            }

            public void OnElementEnd2D(ElementNode node) { currentHost = null; }

            // These callbacks see the lines remaining after hidden-line removal.
            public void OnLineSegment(LineSegment segment) { RecordVisibleHost(); }
            public void OnPolylineSegments(PolylineSegments segments) { RecordVisibleHost(); }
            private void RecordVisibleHost()
            {
                if (currentHost.HasValue) VisibleIds.Add(currentHost.Value);
            }

            public bool Start() { return true; }
            public bool IsCanceled() { return false; }
            public void Finish() { }
            public RenderNodeAction OnViewBegin(ViewNode node) { return RenderNodeAction.Proceed; }
            public void OnViewEnd(ElementId id) { }
            public RenderNodeAction OnElementBegin(ElementId id) { return RenderNodeAction.Proceed; }
            public void OnElementEnd(ElementId id) { }
            public RenderNodeAction OnInstanceBegin(InstanceNode node) { return RenderNodeAction.Proceed; }
            public void OnInstanceEnd(InstanceNode node) { }
            public RenderNodeAction OnLinkBegin(LinkNode node) { return RenderNodeAction.Proceed; }
            public void OnLinkEnd(LinkNode node) { }
            public RenderNodeAction OnFaceBegin(FaceNode node) { return RenderNodeAction.Proceed; }
            public void OnFaceEnd(FaceNode node) { }
            public RenderNodeAction OnFaceEdge2D(FaceEdgeNode node) { return RenderNodeAction.Proceed; }
            public RenderNodeAction OnFaceSilhouette2D(FaceSilhouetteNode node) { return RenderNodeAction.Proceed; }
            public RenderNodeAction OnCurve(CurveNode node) { return RenderNodeAction.Proceed; }
            public RenderNodeAction OnPolyline(PolylineNode node) { return RenderNodeAction.Proceed; }
            public void OnPolymesh(PolymeshTopology mesh) { }
            public void OnMaterial(MaterialNode node) { }
            public void OnLight(LightNode node) { }
            public void OnRPC(RPCNode node) { }
            public void OnText(TextNode node) { }
        }
    }
}
