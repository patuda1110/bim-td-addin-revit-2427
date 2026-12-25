using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal static class TagLabelCheck
    {
        static readonly Regex Varies=new Regex(@"[<\[\(]\s*varies\s*[>\]\)]|(?:^|[\n:/|])\s*varies\s*(?=$|[\n:/|])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        static readonly Regex Placeholder=new Regex(@"(?:^|[\s:;,/|=()\[\]<>-])[?\uFF1F]+(?=$|[\s:;,/|=()\[\]<>-])");
        static readonly Regex Gap=new Regex(@"(?:\n[ \t]*\n|(?:^|\s)[|/][ \t]*[|/](?:\s|$))");
        static readonly Regex TrailingSeparator=new Regex(@"(?:\s[-/|]|:)\s*$");
        internal static string Classify(string value,bool lastFragment=true)
        {
            if (String.IsNullOrWhiteSpace(value)) return "Blank";
            string text=value.Replace("\u200b","").Replace("\ufeff","").Replace("\r\n","\n").Replace('\r','\n').Trim();
            if (text.Length==0) return "Blank";
            if (Varies.IsMatch(text)) return "Varies";
            if (Placeholder.IsMatch(text)) return "Blank";
            if (Gap.IsMatch(text) || (lastFragment && TrailingSeparator.IsMatch(text))) return "Incomplete label";
            return null;
        }

        internal static string MaterialIssue(string raw,List<string> labels,bool missingHost,bool outside,
            bool missingMaterial,bool different)
        {
            if (missingHost) return "Missing material host";
            // The exporter may split one label across several text nodes. A longer tag of
            // the same type does not tell us how many values this tag should contain.
            bool rendered=labels!=null && labels.Count>0;
            string issue=null;
            if (rendered)
            {
                for (int i=0;i<labels.Count;i++)
                {
                    string part=Classify(labels[i],i==labels.Count-1);
                    if (part=="Varies") { issue=part; break; }
                    if (part=="Blank" || issue==null) issue=part;
                }
            }
            else if (!String.IsNullOrWhiteSpace(raw)) issue=Classify(raw);

            if (issue=="Varies" && different) return "Varies - different";
            if (issue!=null) return issue;
            if (outside) return "Check leader - outside host";
            if (missingMaterial && !rendered && String.IsNullOrWhiteSpace(raw)) return "Blank";
            return null;
        }
    }

    internal static class MaterialTagCheck
    {
        internal static string Inspect(IndependentTag tag,string raw,List<string> labels)
        {
            var materials=new HashSet<Tuple<Document,ElementId>>();
            bool missingHost=false, outside=false, missingMaterial=false, unresolved=false, multiple=false;
            try
            {
                var references=tag.GetTaggedReferences();
                missingHost=references.Count==0;
                multiple=references.Count>1;
                foreach (var reference in references)
                {
                    try
                    {
                        var host=tag.Document.GetElement(reference.ElementId);
                        var local=reference;
                        var transform=Transform.Identity;
                        var link=host as RevitLinkInstance;
                        if (link!=null)
                        {
                            var linked=link.GetLinkDocument();
                            host=linked==null ? null : linked.GetElement(reference.LinkedElementId);
                            if (host!=null) { local=reference.CreateReferenceInLink(); transform=link.GetTotalTransform(); }
                        }
                        if (host==null) {missingHost=true;continue;}
                        if (tag.HasLeader && tag.LeaderEndCondition==LeaderEndCondition.Free)
                        {
                            try
                            {
                                if (tag.IsLeaderVisible(reference))
                                    outside|=OutsideHost(tag,host,transform,tag.GetLeaderEnd(reference));
                            }
                            catch (Autodesk.Revit.Exceptions.ApplicationException) { /* Some references have no visible leader. */ }
                        }
                        var id=MaterialAt(host,local);
                        if (id==ElementId.InvalidElementId) missingMaterial=true;
                        else if (id!=null) materials.Add(Tuple.Create(host.Document,id));
                        else unresolved=true;
                    }
                    catch (Autodesk.Revit.Exceptions.ApplicationException) { unresolved=true; }
                }
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { /* Use the displayed label if Revit withholds references. */ }
            // On multilayer or linked hosts the exact material can be unavailable. Require
            // multiple references and a displayed varies marker before reporting a difference.
            bool different=multiple && (materials.Count>1 || unresolved);
            return TagLabelCheck.MaterialIssue(raw,labels,missingHost,outside,missingMaterial,different);
        }

        // A leader is projected into the view. Its depth need not lie inside the host.
        static bool OutsideHost(IndependentTag tag,Element host,Transform transform,XYZ end)
        {
            var view=tag.Document.GetElement(tag.OwnerViewId) as View;
            var box=host.get_BoundingBox(null);
            if (box==null || view==null || end==null || view is View3D) return false;
            var t=transform.Multiply(box.Transform);
            var min=box.Min;
            var max=box.Max;
            var right=view.RightDirection;
            var up=view.UpDirection;
            double left=Double.MaxValue,bottom=Double.MaxValue,rightEdge=Double.MinValue,top=Double.MinValue;
            for(int i=0;i<8;i++)
            {
                var p=t.OfPoint(new XYZ((i&1)==0?min.X:max.X,(i&2)==0?min.Y:max.Y,(i&4)==0?min.Z:max.Z))-end;
                double x=p.DotProduct(right),y=p.DotProduct(up);
                left=Math.Min(left,x);rightEdge=Math.Max(rightEdge,x);
                bottom=Math.Min(bottom,y);top=Math.Max(top,y);
            }
            double tolerance=1.0/304.8;
            return left>tolerance || rightEdge< -tolerance || bottom>tolerance || top< -tolerance;
        }

        // Null means ambiguous, e.g. an element reference to a multilayer wall.
        // Never compare every material on one host as if it were a separate leader.
        static ElementId MaterialAt(Element host,Reference reference)
        {
            if (host is Material) return host.Id;
            if (reference.ElementReferenceType==ElementReferenceType.REFERENCE_TYPE_SURFACE)
            {
                var face=host.GetGeometryObjectFromReference(reference) as Face;
                if (face!=null)
                {
                    var paint=host.Document.GetPaintedMaterial(host.Id,face);
                    if (paint!=ElementId.InvalidElementId) return paint;
                    if (face.MaterialElementId!=ElementId.InvalidElementId) return face.MaterialElementId;
                }
            }
            var ids=host.GetMaterialIds(false);
            if (ids.Count>1 || host.GetMaterialIds(true).Count>0) return null;
            return ids.Count==0 ? ElementId.InvalidElementId : ids.First();
        }
    }
}
