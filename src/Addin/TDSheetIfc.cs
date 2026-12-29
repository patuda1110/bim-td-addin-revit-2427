using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Reflection;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    public sealed class TDIfcConfig
    {
        public Dictionary<string,string> Values=new Dictionary<string,string>();
        public string Get(string key,string fallback="")
        {
            string v;
            return Values!=null && Values.TryGetValue(key,out v) && v!=null ? v : fallback;
        }
        internal bool Has(string key,bool fallback=false)
        {
            return Get(key,fallback.ToString())==Boolean.TrueString;
        }
        internal string Extension
        {
            get
            {
                switch(Get("IFCFileType"))
                {
                    case "IfcXML": return ".ifcxml";
                    case "IfcZIP": case "IfcXMLZIP": return ".ifczip";
                    default: return ".ifc";
                }
            }
        }
    }

    // Autodesk ships the IFC UI in a separate, version-specific optional assembly.
    // Read only its public configurations. Never replace the user's in-session options.
    internal static class TDSheetIfc
    {
        const string Prefix="BIM.IFC.Export.UI.";
        static Type ConfigType(string name)
        {
            return AppDomain.CurrentDomain.GetAssemblies().Where(a=>a.GetName().Name=="Autodesk.IFC.Export.UI")
                .Select(a=>a.GetType(Prefix+name)).FirstOrDefault(t=>t!=null);
        }
        static object Get(object item,string name)
        {
            var prop=item.GetType().GetProperty(name);
            return prop==null?null:prop.GetValue(item,null);
        }
        static MethodInfo LinkMethod()
        {
            var owner=ConfigType("IFCCommandOverrideApplication");
            return owner==null ? null : owner.GetMethod("ExportLinkedDocuments",new[]{typeof(Document),typeof(string),typeof(Dictionary<ElementId,string>),typeof(IFCExportOptions)});
        }
        internal static void Discover(Document doc,TDData data)
        {
            foreach (Phase phase in doc.Phases) data.Phases.Add(phase.Name);
            var config=ConfigType("IFCExportConfiguration");
            data.IfcMaterials=config!=null && config.GetProperty("ExportMaterialPsets")!=null;
            data.IfcGrids=config!=null && config.GetProperty("ExportCeilingGrids")!=null;
            data.CanExportIfcLinks=LinkMethod()!=null && new FilteredElementCollector(doc)
                .OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
                .Any(link=>RevitLinkType.IsLoaded(doc,link.GetTypeId()));
            data.IfcVersions.AddRange(Enum.GetNames(typeof(IFCVersion)));
            var mapType=ConfigType("IFCExportConfigurationsMap");
            if (mapType==null) return;
            try
            {
                var map=Activator.CreateInstance(mapType);
                mapType.GetMethod("AddBuiltInConfigurations",Type.EmptyTypes).Invoke(map,null);
                try
                {
                    var fromDocument=mapType.GetMethod("AddSavedConfigurations",new[]{typeof(Document)});
                    if (fromDocument!=null) fromDocument.Invoke(map,new object[]{doc});
                    else
                    {
                        var owner=ConfigType("IFCCommandOverrideApplication");
                        var current=owner==null?null:owner.GetProperty("TheDocument");
                        if(current!=null && Equals(current.GetValue(null,null),doc))
                            mapType.GetMethod("AddSavedConfigurations",Type.EmptyTypes).Invoke(map,null);
                    }
                }
                catch(Exception e) { System.Diagnostics.Trace.WriteLine(e.GetBaseException().Message); }
                foreach(object cfg in (IEnumerable)Get(map,"Values"))
                {
                    var name=Get(cfg,"Name") as string;
                    if (String.IsNullOrWhiteSpace(name)) continue;
                    var choice=new TDIfcConfig();
                    Read(choice,cfg,"");
                    choice.Values["Phase"]=doc.Phases.Cast<Phase>().Where(ph=>ph.Id.ToString()==choice.Get("ActivePhaseId"))
                        .Select(ph=>ph.Name).FirstOrDefault()??"Default phase";
                    data.IfcSetups[name]=choice;
                }
            }
            catch(Exception e) { System.Diagnostics.Trace.WriteLine(e.GetBaseException().Message); }
            // Revit 2023 only initializes the IFC UI document after the native dialog has opened.
            // Read its published JSON storage directly when no document overload is available.
            var schema=Schema.Lookup(new Guid("C2A3E6FE-CE51-4F35-8FF1-20C34567B687"));
            if(schema==null || !schema.ReadAccessGranted() || schema.GetField("MapField")==null)return;
            foreach(var storage in new FilteredElementCollector(doc).OfClass(typeof(DataStorage)).WherePasses(new ExtensibleStorageFilter(schema.GUID)))
            {
                try
                {
                    string json=storage.GetEntity(schema).Get<string>("MapField");
                    var choice=FromJson(json);
                    var name=choice.Get("Name");
                    if(name.Length==0 || data.IfcSetups.ContainsKey(name)) continue;
                    choice.Values["Phase"]=doc.Phases.Cast<Phase>().Where(ph=>ph.Id.ToString()==choice.Get("ActivePhaseId"))
                        .Select(ph=>ph.Name).FirstOrDefault()??"Default phase";
                    data.IfcSetups[name]=choice;
                }
                catch(Exception e) { System.Diagnostics.Trace.WriteLine(e.GetBaseException().Message); }
            }
        }

        internal static TDIfcConfig FromJson(string json)
        {
            var result=new TDIfcConfig();
            var xml=new System.Xml.XmlDocument { XmlResolver=null };
            using(var reader=System.Runtime.Serialization.Json.JsonReaderWriterFactory.CreateJsonReader(
                System.Text.Encoding.UTF8.GetBytes(json),new System.Xml.XmlDictionaryReaderQuotas()))
                xml.Load(reader);
            var type=ConfigType("IFCExportConfiguration");
            foreach(System.Xml.XmlElement field in xml.DocumentElement.ChildNodes.OfType<System.Xml.XmlElement>())
            {
                if(field.GetAttribute("type")=="object")
                {
                    foreach(var nested in field.ChildNodes.OfType<System.Xml.XmlElement>())
                        result.Values[field.Name+"."+nested.Name]=nested.InnerText;
                    continue;
                }
                string value=field.InnerText;
                if(field.GetAttribute("type")=="boolean")value=(value=="true").ToString();
                var prop=type==null?null:type.GetProperty(field.Name);
                int n;
                if(prop!=null && prop.PropertyType.IsEnum && Int32.TryParse(value,out n))
                    value=Enum.GetName(prop.PropertyType,n)??value;
                result.Values[field.Name]=value;
            }
            if(result.Get("IFCVersion")=="")throw new InvalidDataException("Choose an Autodesk IFC setup or " + TDExportLabels.Name + " IFC settings.");
            return result;
        }
        static Dictionary<ElementId,string> Links(View view)
        {
            var doc=view.Document;
            var result=new Dictionary<ElementId,string>();
            foreach(RevitLinkInstance link in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)))
            {
                if(!RevitLinkType.IsLoaded(doc,link.GetTypeId()))continue;
                var param=link.get_Parameter(BuiltInParameter.IFC_GUID);
                string name=param==null?null:param.AsString();
                if (String.IsNullOrEmpty(name) || name.Length!=22 || name.Any(ch=>!Char.IsLetterOrDigit(ch) && ch!='_' && ch!='$'))
                    name=ExportUtils.GetExportId(doc,link.Id).ToString("N");
                result.Add(link.Id,name);
            }
            return result;
        }
        static void ExportLinks(Document doc,string path,Dictionary<ElementId,string> links,IFCExportOptions o)
        {
            var call=LinkMethod();
            if(call==null)throw new InvalidOperationException("This IFC exporter does not support separate linked files.");
            if(links.Count==0)throw new InvalidOperationException("There are no loaded IFC links to export.");
            o.AddOption("ExportingLinks","True");
            o.AddOption("StoreIFCGUID","False");
            o.FilterViewId=ElementId.InvalidElementId;
            var dir=Path.GetDirectoryName(path);
            int before=Directory.GetFiles(dir,"*"+Path.GetExtension(path)).Length;
            call.Invoke(Activator.CreateInstance(call.DeclaringType),new object[]{doc,path,links,o});
            if(Directory.GetFiles(dir,"*"+Path.GetExtension(path)).Length<before+links.Count)
                throw new IOException("Revit did not export every loaded link. Check link placement and visibility.");
        }
        static void Read(TDIfcConfig target,object obj,string prefix)
        {
            foreach(var prop in obj.GetType().GetProperties().Where(a=>a.CanRead && a.CanWrite && a.GetIndexParameters().Length==0))
            {
                object value=prop.GetValue(obj,null);
                if (value==null) continue;
                if (prop.Name=="ProjectAddress" || prop.Name=="ClassificationSettings") Read(target,value,prop.Name+".");
                else if(value is string || value.GetType().IsValueType) target.Values[prefix+prop.Name]=Convert.ToString(value,CultureInfo.InvariantCulture);
            }
        }
        internal static readonly string[] Flags={
            "IncludeSteelElements","ExportMaterialPsets","Export2DElements","ExportRoomsInView","ExportInternalRevitPropertySets",
            "ExportIFCCommonPropertySets","ExportSchedulesAsPsets","ExportSpecificSchedules","ExportUserDefinedPsets",
            "ExportUserDefinedParameterMapping","ExportPartsAsBuildingElements","ExportSolidModelRep","UseActiveViewGeometry",
            "UseFamilyAndTypeNameForReference","Use2DRoomBoundaryForVolume","IncludeSiteElevation","StoreIFCGUID",
            "ExportBoundingBox","UseOnlyTriangulation","UseTypeNameOnlyForIfcType","UseVisibleRevitNameAsEntityName","ExportCeilingGrids"
        };
        static void Set(object config,string key,string text)
        {
            var prop=config.GetType().GetProperty(key);
            if (prop==null || prop.GetSetMethod()==null) return;
            var type=Nullable.GetUnderlyingType(prop.PropertyType)??prop.PropertyType;
            object value=type.IsEnum ? Enum.Parse(type,text) : Convert.ChangeType(text,type,CultureInfo.InvariantCulture);
            prop.SetValue(config,value,null);
        }
        static void FileOption(IFCExportOptions options,TDIfcConfig cfg,string field)
        {
            if (!cfg.Has(field)) return;
            string name=field+"FileName";
            string path=Environment.ExpandEnvironmentVariables(cfg.Get(name));
            if (!File.Exists(path) || !String.Equals(Path.GetExtension(path),".txt",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a valid .txt file for "+field+".");
            options.AddOption(name,path);
        }

        static void Configure(IFCExportOptions o,View view,TDProfile p)
        {
            var c=p.IfcOptions;
            var cfgType=ConfigType("IFCExportConfiguration");
            if(!OptionalFunctionalityUtils.IsIFCAvailable())throw new InvalidOperationException("Install the Autodesk IFC exporter for this version of Revit.");
            var visible=c.Has("VisibleElementsOfCurrentView",true);
            var id=visible?view.Id:ElementId.InvalidElementId;
            var phase=c.Get("Phase","Default phase");
            if(phase!="Default phase" && !visible)
            {
                var phaseItem=view.Document.Phases.Cast<Phase>().FirstOrDefault(x=>x.Name==phase);
                if (phaseItem==null) throw new ArgumentException("Select an IFC phase available in this project.");
                o.AddOption("ActivePhaseId",phaseItem.Id.ToString());
            }
            if (cfgType!=null)
            {
                object cfg=cfgType.GetMethod("CreateDefaultConfiguration",Type.EmptyTypes).Invoke(null,null);
                Set(cfg,"IFCVersion",p.Ifc);
                Set(cfg,"IFCFileType",c.Get("IFCFileType","Ifc"));
                Set(cfg,"SitePlacement",c.Get("SitePlacement","Shared"));
                Set(cfg,"VisibleElementsOfCurrentView",visible.ToString());
                Set(cfg,"ActiveViewId",view.Id.ToString());
                foreach(string flag in Flags) if(c.Get(flag)!="") Set(cfg,flag,c.Get(flag));
                foreach(var key in new[]{"ProjectAddress","ClassificationSettings"})
                {
                    var nested=Get(cfg,key);
                    if(nested==null)continue;
                    foreach(var attr in nested.GetType().GetProperties().Where(a=>a.PropertyType==typeof(string)))
                    {
                        var value=c.Get(key+"."+attr.Name);
                        if(value.Length>0) Set(nested,attr.Name,value);
                    }
                    if (key=="ProjectAddress" && c.Get(key+".AddressLine1")!="")
                    {
                        Set(nested,"AssignAddressToSite","True");
                        Set(nested,"AssignAddressToBuilding","True");
                    }
                }
                cfgType.GetMethod("UpdateOptions",new[]{typeof(IFCExportOptions),typeof(ElementId)}).Invoke(cfg,new object[]{o,id});
            }
            o.FilterViewId=id;
            o.FileVersion=(IFCVersion)Enum.Parse(typeof(IFCVersion),p.Ifc);
            o.SpaceBoundaryLevel=Int32.Parse(p.Boundary);
            o.ExportBaseQuantities=p.Quantities;
            o.WallAndColumnSplitting=p.SplitWalls;
            o.AddOption("IFCFileType",c.Get("IFCFileType","Ifc"));
            o.AddOption("SitePlacement",c.Get("SitePlacement","Shared"));
            o.AddOption("ActiveViewId",view.Id.ToString());
            o.AddOption("TessellationLevelOfDetail",Double.Parse(c.Get("TessellationLevelOfDetail","0.5"),CultureInfo.InvariantCulture).ToString(CultureInfo.CurrentCulture));
            foreach(var flag in Flags) if(c.Get(flag)!="") o.AddOption(flag,c.Has(flag).ToString());
            FileOption(o,c,"ExportUserDefinedPsets");
            FileOption(o,c,"ExportUserDefinedParameterMapping");
        }

        static void Metadata(Document doc,TDIfcConfig cfg,string key,string service,string model,string method)
        {
            var fields=cfg.Values.Where(p=>p.Key.StartsWith(key+".",StringComparison.Ordinal) && !String.IsNullOrWhiteSpace(p.Value)).ToArray();
            if(fields.Length==0)return;
            const string ns="Revit.IFC.Common.Extensions.";
            var assembly=AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a=>a.GetName().Name=="Revit.IFC.Common");
            if(assembly==null)throw new InvalidOperationException("Install the Autodesk IFC exporter for "+key+".");
            var type=assembly.GetType(ns+model,true);
            var item=Activator.CreateInstance(type);
            foreach(var prop in type.GetProperties().Where(a=>a.PropertyType==typeof(string)))
            {
                string value=cfg.Get(key+"."+prop.Name);
                if(value.Length!=0) Set(item,prop.Name,value);
            }
            if(key=="ProjectAddress")
            {
                Set(item,"AssignAddressToSite","True");
                Set(item,"AssignAddressToBuilding","True");
                Set(item,"UpdateProjectInformation","False");
            }
            var manager=assembly.GetType(ns+service,true);
            var update=manager.GetMethod(method,new[]{typeof(Document),type});
            if(update==null)throw new InvalidOperationException("This IFC exporter does not support "+key+".");
            update.Invoke(update.IsStatic ? null : Activator.CreateInstance(manager),new object[]{doc,item});
        }

        internal static bool Write(View view,string folder,string name,TDProfile p)
        {
            var doc=view.Document;
            // Revit's IFC metadata helpers own transactions. Keep their changes local to the export.
            var cfg=p.IfcOptions;
            bool keep=cfg.Has("StoreIFCGUID");
            using(var group=new TransactionGroup(doc,TDExportLabels.Name + " IFC export"))
            using(var o=new IFCExportOptions())
            {
                group.Start();
                try
                {
                    Metadata(doc,cfg,"Header","IFCFileHeader","IFCFileHeaderItem","UpdateFileHeader");
                    Metadata(doc,cfg,"ProjectAddress","IFCAddress","IFCAddressItem","UpdateAddress");
                    Metadata(doc,cfg,"ClassificationSettings","IFCClassificationMgr","IFCClassification","UpdateClassification");
                    Configure(o,view,p);
                    bool linked=cfg.Get("LinkedFiles")=="Separate files";
                    Dictionary<ElementId,string> links=null;
                    string path=Path.Combine(folder,name+cfg.Extension);
                    using(var t=new Transaction(doc,"Export IFC"))
                    {
                        t.Start();
                        if(linked) o.AddOption("ExportLinkedFiles","True");
                        bool ok=doc.Export(folder,name+cfg.Extension,o);
                        if(!ok)return false;
                        if(linked)links=Links(view);
                        if(ok && keep)
                        {
                            if(t.Commit()!=TransactionStatus.Committed)
                                throw new InvalidOperationException("Revit could not store IFC GUIDs.");
                        }
                    }
                    if(linked) ExportLinks(doc,path,links,o);
                    if(keep && group.Assimilate()!=TransactionStatus.Committed)throw new InvalidOperationException("Revit did not store IFC GUIDs.");
                    return true;
                }
                catch(TargetInvocationException ex)
                {
                    throw new InvalidOperationException("IFC export settings: "+ex.GetBaseException().Message,ex);
                }
                finally { if(group.GetStatus()==TransactionStatus.Started) group.RollBack(); }
            }
        }
    }
}
