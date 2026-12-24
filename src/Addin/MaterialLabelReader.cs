using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    // No files or model changes. Only the requested annotation text is retained.
    internal sealed class MaterialLabelReader : IExportContext2D
    {
        readonly Document document;
        readonly HashSet<ElementId> ids;
        readonly Dictionary<ElementId,List<string>> values=new Dictionary<ElementId,List<string>>();
        ElementId current;

        MaterialLabelReader(Document doc,IEnumerable<ElementId> targets)
        {
            document=doc; ids=new HashSet<ElementId>(targets);
        }

        internal static void Read(Document doc,View view,IEnumerable<ElementId> targets,Dictionary<ElementId,List<string>> labels)
        {
            if (view is View3D || view is ViewSheet || view is ViewSchedule) return;
            var reader=new MaterialLabelReader(doc,targets);
            try
            {
                using (var exporter=new CustomExporter(doc,reader) {
                    Export2DIncludingAnnotationObjects=true,Export2DGeometricObjectsIncludingPatternLines=false,
                    Export2DForceDisplayStyle=DisplayStyle.HLR,IncludeGeometricObjects=false,ShouldStopOnError=true })
                    exporter.Export(view);
                foreach (var pair in reader.values) labels[pair.Key]=pair.Value;
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException e)
            {
                System.Diagnostics.Debug.WriteLine("Tags Check could not read labels: "+e.Message);
            }
        }

        public RenderNodeAction OnElementBegin2D(ElementNode node)
        {
            current=ids.Contains(node.ElementId) && document.Equals(node.Document) ? node.ElementId : null;
            return current==null ? RenderNodeAction.Skip : RenderNodeAction.Proceed;
        }
        public void OnElementEnd2D(ElementNode node) { current=null; }
        public void OnText(TextNode node)
        {
            if (current==null) return;
            List<string> list;
            if (!values.TryGetValue(current,out list)) values[current]=list=new List<string>();
            list.Add((node.Text??"").TrimEnd('\r','\n'));
        }
        public void OnLineSegment(LineSegment segment) { }
        public void OnPolylineSegments(PolylineSegments segments) { }
        public bool Start() { return true; }
        public bool IsCanceled() { return false; }
        public void Finish() { }
        public RenderNodeAction OnViewBegin(ViewNode node) { return RenderNodeAction.Proceed; }
        public void OnViewEnd(ElementId id) { }
        public RenderNodeAction OnElementBegin(ElementId id) { return RenderNodeAction.Proceed; }
        public void OnElementEnd(ElementId id) { }
        public RenderNodeAction OnInstanceBegin(InstanceNode node) { return RenderNodeAction.Proceed; }
        public void OnInstanceEnd(InstanceNode node) { }
        public RenderNodeAction OnLinkBegin(LinkNode node) { return RenderNodeAction.Skip; }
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
    }
}
