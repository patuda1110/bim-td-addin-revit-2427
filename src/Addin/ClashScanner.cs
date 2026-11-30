using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using RevitException = Autodesk.Revit.Exceptions.ApplicationException;

namespace BimTd.Revit
{
    internal sealed class ClashPair : INotifyPropertyChanged
    {
        const char KeySeparator = '|';
        static readonly PropertyChangedEventArgs SelectionChanged = new PropertyChangedEventArgs("MatchesRevitSelection");
        bool matchesRevitSelection;

        internal ClashPair(Element first, Element second)
        {
            if (RevitDispatcher.Id(first.Id) > RevitDispatcher.Id(second.Id))
            {
                var previousFirst = first;
                first = second;
                second = previousFirst;
            }
            FirstId = first.Id;
            SecondId = second.Id;
            var firstUniqueId = first.UniqueId;
            var secondUniqueId = second.UniqueId;
            Key = StringComparer.Ordinal.Compare(firstUniqueId, secondUniqueId) < 0
                ? firstUniqueId + KeySeparator + secondUniqueId
                : secondUniqueId + KeySeparator + firstUniqueId;
            First = Describe(first);
            Second = Describe(second);
            ElementIds = string.Format(CultureInfo.InvariantCulture, "{0} / {1}",
                RevitDispatcher.Id(FirstId), RevitDispatcher.Id(SecondId));
        }

        internal ElementId FirstId { get; private set; }
        internal ElementId SecondId { get; private set; }
        internal string Key { get; private set; }
        public string First { get; private set; }
        public string Second { get; private set; }
        public string ElementIds { get; private set; }
        public event PropertyChangedEventHandler PropertyChanged;

        public bool MatchesRevitSelection
        {
            get { return matchesRevitSelection; }
            internal set
            {
                if (matchesRevitSelection == value) return;
                matchesRevitSelection = value;
                var changed = PropertyChanged;
                if (changed != null) changed(this, SelectionChanged);
            }
        }

        internal static bool TryGetElementUniqueIds(string key, out string first, out string second)
        {
            first = second = null;
            int separator = key == null ? -1 : key.IndexOf(KeySeparator);
            if (separator <= 0 || separator == key.Length - 1) return false;
            first = key.Substring(0, separator);
            second = key.Substring(separator + 1);
            return true;
        }

        static string Describe(Element element)
        {
            var name = element.Name;
            var category = element.Category.Name;
            return string.IsNullOrWhiteSpace(name) || name == category ? category : category + " / " + name;
        }
    }

    internal sealed class ClashScan
    {
        internal IList<ClashPair> Pairs;
        internal int ScreenedElements;
        internal int MissingBounds;
        internal int NoSolid;
        internal int PartialGeometry;
        internal int FailedPairs;
    }

    internal static class ClashScanner
    {
        // Revit stores lengths in feet. Ignore only negligible numerical residue in the intersection.
        const double MinimumOverlap = 1e-9;

        internal static ClashScan Scan(Document document, double tolerance, ClashSectionBox section = null)
        {
            var result = new ClashScan();
            var candidates = new List<Candidate>();
            var pairs = new List<ClashPair>();
            var sectionBounds = section == null ? default(ClashBounds) : section.Bounds;
            using (var region = section == null ? null : section.MakeSolid())
            using (var collector = new FilteredElementCollector(document)
                .WhereElementIsNotElementType().WhereElementIsViewIndependent())
            using (var options = new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = false })
            {
                foreach (var element in collector)
                {
                    if (!IsPhysicalCandidate(element)) continue;
                    try
                    {
                        using (var box = element.get_BoundingBox(null))
                        {
                            if (box == null) result.MissingBounds++;
                            else
                            {
                                var bounds = ReadBounds(box);
                                if (section == null || sectionBounds.Intersects(bounds))
                                    candidates.Add(new Candidate(element, bounds));
                            }
                        }
                    }
                    catch (RevitException)
                    {
                        result.MissingBounds++;
                    }
                }
                result.ScreenedElements = candidates.Count;

                foreach (var broadphasePair in ClashBroadphase.Pairs(candidates, candidate => candidate.Bounds))
                {
                    var first = broadphasePair.Item1;
                    var second = broadphasePair.Item2;
                    if (first.PairedWith(second, document) || second.PairedWith(first, document)) continue;
                    var outcome = Intersect(first.Solids(options, result), second.Solids(options, result), tolerance, region);
                    if (outcome == Intersection.Clash)
                        pairs.Add(new ClashPair(first.Element, second.Element));
                    else if (outcome == Intersection.Failed)
                        result.FailedPairs++;
                }
            }
            result.Pairs = pairs.OrderBy(pair => RevitDispatcher.Id(pair.FirstId))
                .ThenBy(pair => RevitDispatcher.Id(pair.SecondId)).ToArray();
            return result;
        }

        static bool IsPhysicalCandidate(Element element)
        {
            var category = element.Category;
            return category != null && category.CategoryType == CategoryType.Model
                && RevitDispatcher.Id(category.Id) != (long)BuiltInCategory.OST_VolumeOfInterest
                && !(element is DatumPlane) && !(element is BasePoint) && !(element is CurveElement)
                && !(element is SpatialElement) && !(element is Opening)
                && !(element is RevitLinkInstance) && !(element is ImportInstance)
                && !(element is Group) && !(element is AssemblyInstance);
        }

        static ClashBounds ReadBounds(BoundingBoxXYZ box)
        {
            var min = box.Min;
            var max = box.Max;
            var transform = box.Transform;
            if (transform.IsIdentity)
                return new ClashBounds(min.X, min.Y, min.Z, max.X, max.Y, max.Z);

            var points = new List<XYZ>(8);
            foreach (double x in new[] { min.X, max.X })
                foreach (double y in new[] { min.Y, max.Y })
                    foreach (double z in new[] { min.Z, max.Z })
                        points.Add(transform.OfPoint(new XYZ(x, y, z)));
            return new ClashBounds(points.Min(p => p.X), points.Min(p => p.Y), points.Min(p => p.Z),
                points.Max(p => p.X), points.Max(p => p.Y), points.Max(p => p.Z));
        }

        static Intersection Intersect(IList<SolidBody> first, IList<SolidBody> second, double tolerance, Solid region)
        {
            bool failed = false;
            foreach (var a in first)
            {
                foreach (var b in second)
                {
                    if (!a.Bounds.Intersects(b.Bounds)) continue;
                    try
                    {
                        using (var overlap = BooleanOperationsUtils.ExecuteBooleanOperation(a.Solid, b.Solid, BooleanOperationsType.Intersect))
                        {
                            if (!HasVolume(overlap)) continue;
                            if (region == null)
                            {
                                if (tolerance == 0 || ExceedsTolerance(overlap, tolerance)) return Intersection.Clash;
                                continue;
                            }
                            using (var clipped = BooleanOperationsUtils.ExecuteBooleanOperation(overlap, region, BooleanOperationsType.Intersect))
                                if (HasVolume(clipped) && (tolerance == 0 || ExceedsTolerance(clipped, tolerance)))
                                    return Intersection.Clash;
                        }
                    }
                    catch (RevitException)
                    {
                        failed = true;
                    }
                }
            }
            return failed ? Intersection.Failed : Intersection.None;
        }

        static bool HasVolume(Solid solid)
        {
            return solid != null && solid.Faces.Size != 0 && Math.Abs(solid.Volume) > MinimumOverlap;
        }

        static bool ExceedsTolerance(Solid overlap, double tolerance)
        {
            var components = SolidUtils.SplitVolumes(overlap);
            try
            {
                foreach (var part in components)
                {
                    using (var box = part.GetBoundingBox())
                    {
                        XYZ size = box.Max - box.Min;
                        if (Math.Min(size.X, Math.Min(size.Y, size.Z)) <= tolerance + 1e-9) continue;
                    }

                    // Check planar-face directions as well, including rotated thin intersections.
                    var normals = part.Faces.Cast<Face>().OfType<PlanarFace>().Select(face => face.FaceNormal).ToList();
                    if (normals.Count == 0) return true;
                    var points = part.Edges.Cast<Edge>().SelectMany(edge => edge.Tessellate()).ToArray();
                    if (points.Length == 0 || normals.All(normal =>
                        points.Max(point => normal.DotProduct(point)) - points.Min(point => normal.DotProduct(point)) > tolerance + 1e-9))
                        return true;
                }
                return false;
            }
            finally
            {
                foreach (var part in components)
                    if (!ReferenceEquals(part, overlap)) part.Dispose();
            }
        }

        enum Intersection { None, Clash, Failed }

        sealed class SolidBody
        {
            internal readonly Solid Solid;
            internal readonly ClashBounds Bounds;

            internal SolidBody(Solid solid)
            {
                Solid = solid;
                Bounds = ReadBounds(solid.GetBoundingBox());
            }
        }

        sealed class Candidate
        {
            internal readonly Element Element;
            internal readonly ClashBounds Bounds;
            HashSet<ElementId> related;
            List<SolidBody> solids;

            internal Candidate(Element element, ClashBounds bounds)
            {
                Element = element;
                Bounds = bounds;
            }

            internal bool PairedWith(Candidate other, Document document)
            {
                if (related == null)
                {
                    related = new HashSet<ElementId>(JoinGeometryUtils.GetJoinedElements(document, Element));
                    var instance = Element as FamilyInstance;
                    if (instance != null)
                    {
                        if (instance.Host != null) related.Add(instance.Host.Id);
                        if (instance.SuperComponent != null) related.Add(instance.SuperComponent.Id);
                    }
                }
                return related.Contains(other.Element.Id);
            }

            internal IList<SolidBody> Solids(Options options, ClashScan scan)
            {
                if (solids != null) return solids;
                solids = new List<SolidBody>();
                bool incomplete = false;
                try
                {
                    ReadSolids(Element.get_Geometry(options), solids, ref incomplete);
                }
                catch (RevitException)
                {
                    incomplete = true;
                }

                if (solids.Count == 0) scan.NoSolid++;
                else if (incomplete) scan.PartialGeometry++;
                return solids;
            }

            static void ReadSolids(GeometryElement geometry, ICollection<SolidBody> bodies, ref bool incomplete)
            {
                if (geometry == null) return;
                foreach (var item in geometry)
                {
                    try
                    {
                        var solid = item as Solid;
                        var instance = item as GeometryInstance;
                        if (solid != null && solid.Faces.Size > 0 && Math.Abs(solid.Volume) > MinimumOverlap)
                            bodies.Add(new SolidBody(solid));
                        else if (instance != null)
                            ReadSolids(instance.GetInstanceGeometry(), bodies, ref incomplete);
                        else if (item is Mesh)
                            incomplete = true;
                    }
                    catch (RevitException)
                    {
                        incomplete = true;
                    }
                }
            }
        }
    }
}
