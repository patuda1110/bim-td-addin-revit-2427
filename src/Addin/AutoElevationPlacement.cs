using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal static partial class AutoElevationPlacement
    {
        private const double HeightTolerance = 0.5 / 304.8;
        private const int AttemptsPerAnchorPriority = 4;

        private static bool IsSpotCategoryHidden(Document document, View view)
        {
            var category = Category.GetCategory(document, BuiltInCategory.OST_SpotElevations);
            return category != null && view.GetCategoryHidden(category.Id);
        }

        internal static AutoElevationResult Apply(Document document, View view, AutoElevationSettings settings, ViewScan scan)
        {
            var result = new AutoElevationResult();
            var frame = scan.Frame;
            var bounds = new SurfaceBounds();
            List<ElevationTarget> targets;
            List<ExistingSpot> existing;
            bool spotCategoryHidden;
            try
            {
                targets = scan.ReadTargets(settings, result, bounds);
                if (targets.Count == 0) return result;
                existing = ReadExistingSpots(document, view);
                spotCategoryHidden = IsSpotCategoryHidden(document, view);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException exception)
            {
                result.Failed++;
                result.Errors.Add(exception.Message);
                return result;
            }

            var scale = view.Scale;
            double side = settings.AlignLeft ? -1 : 1;
            double offset = UnitUtils.ConvertToInternalUnits(settings.OffsetMillimeters, UnitTypeId.Millimeters) * scale;
            var column = (settings.AlignLeft ? bounds.Min : bounds.Max) + side * offset;
            double shoulder = UnitUtils.ConvertToInternalUnits(3, UnitTypeId.Millimeters) * scale;

            foreach (var target in targets)
            {
                result.Targets++;
                if (existing.Any(spot => Matches(spot, target)))
                {
                    result.Existing++;
                    continue;
                }
                if (spotCategoryHidden)
                {
                    result.Failed++;
                    continue;
                }

                var typeId = target.Floor ? settings.FloorTypeId : settings.CeilingTypeId;
                var anchors = target.Anchors.GroupBy(anchor => anchor.Priority).OrderBy(group => group.Key)
                    .SelectMany(group => group.OrderByDescending(anchor => anchor.SpanWidth)
                        .ThenBy(anchor => side * (column - anchor.Point.X))
                        .ThenByDescending(anchor => anchor.Point.Z).Take(AttemptsPerAnchorPriority));
                string failure = null;
                bool created = false;
                foreach (var anchor in anchors)
                {
                    double length = side * (column - anchor.Point.X);
                    if (length <= GeometryTolerance) length = shoulder;
                    var end = new XYZ(anchor.Point.X + side * length, anchor.Point.Y, anchor.Point.Z);
                    var bend = new XYZ(end.X - side * Math.Min(shoulder, length / 2), end.Y, end.Z);
                    if (!TryPlace(document, view, typeId, anchor.StableReference, frame.ToModel(anchor.Point),
                        frame.ToModel(bend), frame.ToModel(end), out failure)) continue;
                    result.Created++;
                    created = true;
                    break;
                }
                if (created) continue;

                result.Failed++;
                result.Errors.Add(string.Format(CultureInfo.InvariantCulture,
                    "{0} at {1:0.##} mm: {2}", target.Floor ? "Floor top" : "Ceiling underside",
                    UnitUtils.ConvertFromInternalUnits(target.Height, UnitTypeId.Millimeters),
                    failure ?? "No valid spot reference was found."));
            }
            if (spotCategoryHidden && result.Created + result.Existing < targets.Count)
                result.Errors.Add("The Spot Elevations category is hidden in this view.");
            return result;
        }

        private static bool HasType(ElementId id)
        {
            return id != null && id != ElementId.InvalidElementId;
        }

        private static bool Matches(ExistingSpot spot, ElevationTarget target)
        {
            return spot.Floor == target.Floor &&
                ((spot.OnTargetSurface && Math.Abs(spot.ModelHeight - target.Height) <= HeightTolerance) ||
                 (spot.StableReference != null && target.Anchors.Any(anchor => anchor.StableReference == spot.StableReference)));
        }

        private static List<ExistingSpot> ReadExistingSpots(Document document, View view)
        {
            var spots = new List<ExistingSpot>();
            var surfacesByHost = new Dictionary<HostKey, IList<Reference>>();
            using (var visible = new FilteredElementCollector(document, view.Id).OfCategory(BuiltInCategory.OST_SpotElevations)
                .WhereElementIsNotElementType())
            using (var owned = new FilteredElementCollector(document).OwnedByView(view.Id).OfCategory(BuiltInCategory.OST_SpotElevations)
                .WhereElementIsNotElementType())
            foreach (var spot in owned.Concat(visible).OfType<SpotDimension>().GroupBy(item => item.Id).Select(group => group.First()))
            {
                try
                {
                    var point = spot.Origin;
                    var references = spot.References;
                    if (references == null) continue;
                    foreach (Reference reference in references)
                    {
                        var element = document.GetElement(reference.ElementId);
                        var link = element as RevitLinkInstance;
                        var linked = link == null ? null : link.GetLinkDocument();
                        var host = link == null ? element as HostObject : linked == null ? null
                            : linked.GetElement(reference.LinkedElementId) as HostObject;
                        if (!(host is Floor) && !(host is Ceiling)) continue;
                        var floor = host is Floor;
                        var key = new HostKey(link == null ? ElementId.InvalidElementId : link.Id, host.Id);
                        IList<Reference> surfaces;
                        if (!surfacesByHost.TryGetValue(key, out surfaces))
                        {
                            surfaces = GetSurfaceReferences(host, floor);
                            surfacesByHost.Add(key, surfaces);
                        }
                        var localPoint = link == null ? point : link.GetTransform().Inverse.OfPoint(point);
                        var isOnSurface = surfaces.Any(surface => IsOnSurface(host, surface, localPoint));
                        spots.Add(new ExistingSpot(floor, point.Z, StableReference(document, reference), isOnSurface));
                    }
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException)
                {
                    // A stale annotation may have lost its geometry reference.
                }
            }
            return spots;
        }

        private static bool IsOnSurface(HostObject host, Reference reference, XYZ point)
        {
            var face = host.GetGeometryObjectFromReference(reference) as Face;
            if (face == null) return false;
            if (face is PlanarFace)
            {
                var plane = (PlanarFace)face;
                if (Math.Abs(Math.Abs(plane.FaceNormal.Z) - 1) < 1e-8)
                    return Math.Abs(point.Z - plane.Origin.Z) <= HeightTolerance;
            }
            var projection = face.Project(point);
            return projection != null && projection.Distance <= HeightTolerance;
        }

        private static string StableReference(Document document, Reference reference)
        {
            try { return reference.ConvertToStableRepresentation(document); }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; }
        }

        private static bool TryPlace(Document document, View view, ElementId typeId, string stableReference,
            XYZ point, XYZ bend, XYZ end, out string failure)
        {
            failure = null;
            using (var transaction = new Transaction(document, "BIM TD - Auto Tag Elevation"))
            {
                if (transaction.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not start the spot elevation transaction.");

                var failures = new SpotPlacementFailures();
                transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions()
                    .SetClearAfterRollback(true).SetForcedModalHandling(true).SetFailuresPreprocessor(failures));
                try
                {
                    using (var reference = Reference.ParseFromStableRepresentation(document, stableReference))
                    {
                        var spot = document.Create.NewSpotElevation(view, reference, point, bend, end, point, true);
                        if (spot == null) throw new InvalidOperationException("Revit rejected the spot reference.");
                        if (spot.GetTypeId() != typeId)
                        {
                            var replacement = spot.ChangeTypeId(typeId);
                            if (replacement != ElementId.InvalidElementId)
                                spot = document.GetElement(replacement) as SpotDimension;
                        }
                        document.Regenerate();
                        if (spot == null || spot.get_BoundingBox(view) == null)
                            throw new InvalidOperationException("The spot is outside the visible annotation area.");
                        if (reference.LinkedElementId != ElementId.InvalidElementId && !UsesLinkedSurface(spot, reference))
                            throw new InvalidOperationException("Revit did not retain the linked surface reference.");
                        if (Math.Abs(spot.Origin.Z - point.Z) > HeightTolerance)
                            throw new InvalidOperationException("Revit projected the spot to a different elevation.");
                        if (Math.Abs(spot.Origin.Subtract(point).DotProduct(view.RightDirection)) > HeightTolerance)
                            throw new InvalidOperationException("Revit moved the spot away from the visible surface midpoint.");
                        if (!spot.HasLeader || !IsHorizontal(view, spot.Origin, spot.LeaderEndPosition) ||
                            (spot.LeaderHasShoulder && !IsHorizontal(view, spot.Origin, spot.LeaderShoulderPosition)))
                            throw new InvalidOperationException("Revit could not keep the spot leader horizontal.");

                        var status = transaction.Commit();
                        if (status == TransactionStatus.Committed) return true;
                        if (status != TransactionStatus.RolledBack)
                            throw new InvalidOperationException("Revit could not confirm the spot elevation transaction result.");
                        failure = failures.Description ?? "Revit rolled back the spot placement.";
                    }
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                {
                    if (transaction.GetStatus() == TransactionStatus.Started) transaction.RollBack();
                    throw;
                }
                catch (Exception exception)
                {
                    var status = transaction.GetStatus();
                    if (status == TransactionStatus.Started) status = transaction.RollBack();
                    if (status != TransactionStatus.RolledBack) throw;
                    failure = exception.Message;
                }
            }
            return false;
        }

        private static bool UsesLinkedSurface(SpotDimension spot, Reference requested)
        {
            return spot.References != null && spot.References.Cast<Reference>().Any(reference =>
                reference.ElementId == requested.ElementId && reference.LinkedElementId == requested.LinkedElementId);
        }

        private static bool IsHorizontal(View view, XYZ origin, XYZ point)
        {
            return Math.Abs(point.Subtract(origin).DotProduct(view.UpDirection)) <= HeightTolerance;
        }

        private sealed class SpotPlacementFailures : IFailuresPreprocessor
        {
            internal string Description;

            public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
            {
                var message = accessor.GetFailureMessages().FirstOrDefault();
                if (message == null) return FailureProcessingResult.Continue;
                Description = message.GetDescriptionText();
                return FailureProcessingResult.ProceedWithRollBack;
            }
        }

        private sealed class ExistingSpot
        {
            internal readonly bool Floor;
            internal readonly double ModelHeight;
            internal readonly string StableReference;
            internal readonly bool OnTargetSurface;

            internal ExistingSpot(bool floor, double modelHeight, string stableReference, bool onTargetSurface)
            {
                Floor = floor;
                ModelHeight = modelHeight;
                StableReference = stableReference;
                OnTargetSurface = onTargetSurface;
            }
        }

        internal sealed class ElevationTarget
        {
            internal readonly bool Floor;
            internal readonly double Height;
            internal readonly List<SpotAnchor> Anchors;

            internal ElevationTarget(bool floor, double height, List<SpotAnchor> anchors)
            {
                Floor = floor;
                Height = height;
                Anchors = anchors;
            }
        }

        internal sealed class SpotAnchor
        {
            internal readonly string StableReference;
            internal readonly XYZ Point;
            internal readonly int Priority;
            internal readonly double SpanWidth;

            internal SpotAnchor(string stableReference, XYZ point, int priority, double spanWidth)
            {
                StableReference = stableReference;
                Point = point;
                Priority = priority;
                SpanWidth = spanWidth;
            }
        }
    }
}
