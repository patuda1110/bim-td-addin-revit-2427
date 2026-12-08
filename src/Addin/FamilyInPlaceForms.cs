using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal static class FamilyInPlaceForms
    {
        internal static IList<Element> Read(FamilyInstance instance)
        {
            var project = instance.Document;
            var familyId = instance.Symbol.Family.Id;
            ICollection<ElementId> records;
            // Revit omits the private sketches/forms from GetDependentElements. Restore the
            // definition before resolving any records or retaining geometry from the project.
            using (var probe = new Transaction(project, "Inspect In-Place Definition"))
            {
                if (probe.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not inspect the in-place definition.");
                records = project.Delete(familyId);
                if (probe.RollBack() != TransactionStatus.RolledBack)
                    throw new InvalidOperationException("Revit could not restore the in-place definition.");
            }
            var elements = records.Select(project.GetElement).Where(e => e != null).ToList();
            if (elements.OfType<Family>().Any(f => f.Id != familyId))
                throw new InvalidOperationException("The definition also contains another family. Its editable forms cannot be isolated.");
            var forms = elements.Where(e => e is GenericForm || e is GeomCombination).ToList();
            if (!forms.OfType<GenericForm>().Any())
                throw new InvalidOperationException("Revit did not expose editable forms for this in-place family.");
            return forms;
        }

        internal static string Template(string standard, IList<Element> records, ElementId category)
        {
            if (!records.OfType<Form>().Any()) return standard;
            string file = category == new ElementId(BuiltInCategory.OST_Mass)
                ? Path.Combine("Conceptual Mass", "Metric Mass.rft") : "Metric Generic Model Adaptive.rft";
            string template = Path.Combine(Path.GetDirectoryName(standard), file);
            if (!File.Exists(template))
                throw new FileNotFoundException("This conceptual form needs the " + file + " template.", template);
            return template;
        }

        internal static void Write(Document doc, IList<Element> records, FamilyInPlaceGeometry geometry, FamilyInPlaceGraphics graphics)
        {
            var copies = new Dictionary<ElementId, CombinableElement>();
            var instanceSolid = records.Count == 1 && geometry.Bodies.Count == 1 ? geometry.Bodies[0] : null;
            foreach (var original in records.OfType<GenericForm>())
            {
                try
                {
                    var copy = Create(doc, original, geometry.DefinitionToFamily, instanceSolid);
                    copies.Add(original.Id, copy);
                    copy.SetVisibility(original.GetVisibility());
                    graphics.Apply(copy, original);
                }
                catch (Exception e)
                {
                    throw new InvalidOperationException("Cannot preserve the editable " + original.GetType().Name +
                        " (ID " + original.Id + "). " + e.Message, e);
                }
            }
            foreach (var combination in records.OfType<GeomCombination>())
                Combine(doc, combination, copies);
        }

        private static CombinableElement Combine(Document doc, GeomCombination group, Dictionary<ElementId, CombinableElement> copies)
        {
            CombinableElement existing;
            if (copies.TryGetValue(group.Id, out existing)) return existing;
            var members = new CombinableElementArray();
            foreach (CombinableElement member in group.AllMembers)
            {
                var nested = member as GeomCombination;
                members.Append(nested != null ? Combine(doc, nested, copies) : copies[member.Id]);
            }
            var result = doc.CombineElements(members);
            copies.Add(group.Id, result);
            return result;
        }

        private static GenericForm Create(Document doc, GenericForm original, Transform transform, Solid instanceSolid)
        {
            var factory = doc.FamilyCreate;
            bool solid = original.IsSolid;
            var extrusion = original as Extrusion;
            if (extrusion != null)
            {
                var copy = factory.NewExtrusion(solid, Profiles(extrusion.Sketch, transform),
                    WorkPlane(doc, extrusion.Sketch, transform), extrusion.EndOffset - extrusion.StartOffset);
                if (extrusion.StartOffset > 0) copy.EndOffset = extrusion.EndOffset;
                copy.StartOffset = extrusion.StartOffset;
                if (extrusion.StartOffset <= 0) copy.EndOffset = extrusion.EndOffset;
                return copy;
            }
            var revolution = original as Revolution;
            if (revolution != null)
            {
                return factory.NewRevolution(solid, Profiles(revolution.Sketch, transform),
                    WorkPlane(doc, revolution.Sketch, transform), (Line)revolution.Axis.GeometryCurve.CreateTransformed(transform),
                    revolution.StartAngle, revolution.EndAngle);
            }
            var blend = original as Blend;
            if (blend != null)
            {
                // Both stored sketch profiles lie in the work plane. NewBlend expects
                // two distinct elevations even when the authored offsets are parameters.
                var normal = transform.OfVector(blend.BottomSketch.SketchPlane.GetPlane().Normal);
                var top = Transform.CreateTranslation(normal * (blend.TopOffset - blend.BottomOffset)).Multiply(transform);
                var copy = factory.NewBlend(solid, Profiles(blend.TopSketch, top).get_Item(0),
                    Profiles(blend.BottomSketch, transform).get_Item(0), WorkPlane(doc, blend.BottomSketch, transform));
                copy.TopOffset = blend.TopOffset;
                copy.BottomOffset = blend.BottomOffset;
                copy.SetVertexConnectionMap(blend.GetVertexConnectionMap());
                return copy;
            }
            var sweep = original as Sweep;
            if (sweep != null) return CreateSweep(doc, sweep, transform);
            var swept = original as SweptBlend;
            if (swept != null && swept.PathSketch != null && swept.TopSketch != null && swept.BottomSketch != null)
            {
                var path = Profiles(swept.PathSketch, transform).get_Item(0);
                if (path.Size != 1) throw new InvalidOperationException("The swept blend needs a single sketch path.");
                var copy = factory.NewSweptBlend(solid, path.get_Item(0), WorkPlane(doc, swept.PathSketch, transform),
                    SweepProfile(doc, swept.BottomSketch), SweepProfile(doc, swept.TopSketch));
                copy.SetVertexConnectionMap(swept.GetVertexConnectionMap());
                return copy;
            }
            var form = original as Form;
            if (form != null && form.ProfileCount >= 2 && form.PathCurveCount == 0)
                return CreateMassForm(doc, form, transform, instanceSolid);
            throw new InvalidOperationException("This construction does not expose a supported editable sketch or profile.");
        }

        private static Sweep CreateSweep(Document doc, Sweep sweep, Transform transform)
        {
            if (sweep.PathSketch == null || sweep.ProfileSketch == null)
                throw new InvalidOperationException("This sweep uses a picked edge or an external profile instead of editable path and profile sketches.");
            var path = sweep.PathSketch.Profile.get_Item(0);
            var plane = sweep.ProfileSketch.SketchPlane.GetPlane();
            int index = -1;
            ProfilePlaneLocation location = ProfilePlaneLocation.Start;
            for (int n = 0; n < path.Size; n++)
            {
                var curve = path.get_Item(n);
                var projection = curve.Project(plane.Origin);
                if (projection == null || !curve.IsInside(projection.Parameter)) continue;
                var tangent = curve.ComputeDerivatives(projection.Parameter, false).BasisX.Normalize();
                if (Math.Abs(tangent.DotProduct(plane.Normal)) < .999999) continue;
                index = n;
                if (projection.XYZPoint.IsAlmostEqualTo(curve.GetEndPoint(1))) location = ProfilePlaneLocation.End;
                else if (!(curve is Line) && !projection.XYZPoint.IsAlmostEqualTo(curve.GetEndPoint(0)))
                    throw new InvalidOperationException("The profile is attached inside a curved segment.");
                break;
            }
            if (index < 0) throw new InvalidOperationException("Revit could not locate the profile on its sweep path.");
            var copy = doc.FamilyCreate.NewSweep(sweep.IsSolid, Profiles(sweep.PathSketch, transform).get_Item(0),
                WorkPlane(doc, sweep.PathSketch, transform), SweepProfile(doc, sweep.ProfileSketch), index, location);
            copy.IsTrajectorySegmentationEnabled = sweep.IsTrajectorySegmentationEnabled;
            if (copy.IsTrajectorySegmentationEnabled) copy.MaxSegmentAngle = sweep.MaxSegmentAngle;
            return copy;
        }

        private static Form CreateMassForm(Document doc, Form form, Transform transform, Solid instanceSolid)
        {
            var sections = new ReferenceArrayArray();
            var sectionLoops = new List<CurveLoop>();
            for (int i = 0; i < form.ProfileCount; i++)
            {
                if (form.get_ProfileCurveLoopCount(i) != 1)
                    throw new InvalidOperationException("The mass profile contains multiple boundaries.");
                var curves = new List<Curve>();
                foreach (Reference reference in form.get_CurveLoopReferencesOnProfile(i, 0))
                {
                    var item = form.Document.GetElement(reference).GetGeometryObjectFromReference(reference);
                    var curve = item is Edge ? ((Edge)item).AsCurve() : item as Curve;
                    if (curve == null) throw new InvalidOperationException("A mass profile edge is unavailable.");
                    curves.Add(curve.CreateTransformed(transform));
                }
                // A Revit profile reference array can traverse adjoining edges in reverse order.
                var loop = new CurveLoop();
                loop.Append(curves[0]);
                var end = curves[0].GetEndPoint(1);
                curves.RemoveAt(0);
                while (curves.Count > 0)
                {
                    var next = curves.FindIndex(segment => segment.GetEndPoint(0).IsAlmostEqualTo(end) || segment.GetEndPoint(1).IsAlmostEqualTo(end));
                    if (next < 0) throw new InvalidOperationException("The mass profile has disconnected edges.");
                    var c = curves[next];
                    curves.RemoveAt(next);
                    if (!c.GetEndPoint(0).IsAlmostEqualTo(end)) c = c.CreateReversed();
                    loop.Append(c);
                    end = c.GetEndPoint(1);
                }
                sectionLoops.Add(loop);
            }
            // Project-level associations can change the actual height of a mass instance.
            // Use the evaluated cap elevations only for two parallel, translated profiles.
            if (instanceSolid != null && sectionLoops.Count == 2)
                MatchMassCaps(sectionLoops, instanceSolid);
            foreach (var loop in sectionLoops)
            {
                var work = SketchPlane.Create(doc, loop.GetPlane());
                var refs = new ReferenceArray();
                foreach (var c in loop) refs.Append(doc.FamilyCreate.NewModelCurve(c, work).GeometryCurve.Reference);
                sections.Append(refs);
            }
            return doc.FamilyCreate.NewLoftForm(form.IsSolid, sections);
        }

        private static void MatchMassCaps(List<CurveLoop> loops, Solid solid)
        {
            var first = loops[0].GetPlane();
            var last = loops[1].GetPlane();
            var normal = first.Normal;
            if (Math.Abs(normal.DotProduct(last.Normal)) < .999999) return;
            double start = first.Origin.DotProduct(normal), end = last.Origin.DotProduct(normal);
            if (Math.Abs(start - end) < 1e-7) return;
            var shift = Transform.CreateTranslation((end - start) * normal);
            var lower = loops[0].Select(c => c.CreateTransformed(shift)).ToList();
            if (lower.Count != loops[1].Count() || !loops[1].All(c => lower.Any(other =>
                c.Evaluate(.5, true).IsAlmostEqualTo(other.Evaluate(.5, true)) &&
                Math.Abs(c.Length - other.Length) < 1e-7))) return;
            var caps = solid.Faces.OfType<PlanarFace>().Where(face => Math.Abs(face.FaceNormal.DotProduct(normal)) > .999999)
                .Select(face => face.Origin.DotProduct(normal)).OrderBy(h => h).ToList();
            if (caps.Count != 2) return;
            if (start > end) caps.Reverse();
            loops[0] = CurveLoop.CreateViaTransform(loops[0], Transform.CreateTranslation((caps[0] - start) * normal));
            loops[1] = CurveLoop.CreateViaTransform(loops[1], Transform.CreateTranslation((caps[1] - end) * normal));
        }

        private static SketchPlane WorkPlane(Document doc, Sketch sketch, Transform transform)
        {
            var p = sketch.SketchPlane.GetPlane();
            return SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(transform.OfVector(p.Normal), transform.OfPoint(p.Origin)));
        }

        private static CurveArrArray Profiles(Sketch sketch, Transform transform)
        {
            var profiles = new CurveArrArray();
            foreach (CurveArray loop in sketch.Profile)
            {
                var copy = new CurveArray();
                foreach (Curve c in loop) copy.Append(c.CreateTransformed(transform));
                profiles.Append(copy);
            }
            return profiles;
        }

        private static SweepProfile SweepProfile(Document doc, Sketch sketch)
        {
            var p = sketch.SketchPlane.GetPlane();
            var local = Transform.Identity;
            local.Origin = p.Origin;
            local.BasisX = p.XVec;
            local.BasisY = p.YVec;
            local.BasisZ = p.Normal;
            return doc.Application.Create.NewCurveLoopsProfile(Profiles(sketch, local.Inverse));
        }
    }
}
