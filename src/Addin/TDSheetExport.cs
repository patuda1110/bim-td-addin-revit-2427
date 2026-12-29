using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    [Autodesk.Revit.Attributes.Transaction(Autodesk.Revit.Attributes.TransactionMode.Manual)]
    public sealed class TDSheetCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData command, ref string message, ElementSet elements)
        {
            var app = command.Application;
            if (app.ActiveUIDocument == null || app.ActiveUIDocument.Document.IsFamilyDocument) return Result.Cancelled;
            try
            {
                var export = new TDSheetExport(app.ActiveUIDocument);
                TDSheetSchedule.Connect(app,export.Data);
                var dialog = new TDSheetWindow(export.Data);
                new System.Windows.Interop.WindowInteropHelper(dialog).Owner = app.MainWindowHandle;
                dialog.ShowDialog();
                return Result.Succeeded;
            }
            catch (Exception e)
            {
#if TDSHEET_STANDALONE
                new TaskDialog(TDSheetWindow.Caption) { TitleAutoPrefix=false, MainInstruction=e.Message }.Show();
#else
                ButtonDialog.Show(TDExportLabels.Name,e.Message);
#endif
                return Result.Cancelled;
            }
        }
    }

    internal sealed class TDSheetExport
    {
        internal readonly TDData Data = new TDData();
        readonly Dictionary<TDItem, View> views = new Dictionary<TDItem, View>();
        readonly Lazy<Dictionary<ElementId,List<string>>> sets;
        readonly List<View> samples=new List<View>();
        readonly Dictionary<string,string> common = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal TDSheetExport(UIDocument ui)
            : this(ui.Document,new HashSet<ElementId>(ui.GetOpenUIViews().Select(v=>v.ViewId)),ui.ActiveView.Id) { }

        internal TDSheetExport(Document doc, HashSet<ElementId> open, ElementId current)
        {
            // Bind the session to the active document. All callbacks run on the Revit command thread.
            sets = new Lazy<Dictionary<ElementId,List<string>>>(()=>ReadSets(doc));
            var now=DateTime.Now;
            common["Project"]=doc.Title;
            common["Date"]=now.ToString("yyyy-MM-dd");
            common["Time"]=now.ToString("HH-mm-ss");
            common["Day"]=now.ToString("dd");
            common["Month"]=now.ToString("MM");
            common["Year"]=now.ToString("yyyy");
            common["Hour"]=now.ToString("HH");
            common["Minute"]=now.ToString("mm");
            Data.ReadFields=delegate
            {
                var project=doc.ProjectInformation;
                if (project!=null)
                    foreach (Parameter p in project.Parameters)
                        if (p.Definition!=null) common["Project."+p.Definition.Name]=Value(p);
                Data.Keys.UnionWith(common.Keys);
                foreach (var sample in samples) ReadParameters(sample);
                samples.Clear();
            };
            Read(doc,open,current,true);
            Data.ReadViews=()=>Read(doc,open,current,false);
            Data.ReadFormats=delegate
            {
                var dwg=BaseExportOptions.GetPredefinedSetupNames(doc);
                var dgn=DGNExportOptions.GetPredefinedSetupNames(doc);
                TDSheetPdf.Discover(doc,Data);
                TDSheetIfc.Discover(doc,Data);
                Data.Dwg.AddRange(dwg);
                Data.Dgn.AddRange(dgn);
                Data.Papers.AddRange(Enum.GetNames(typeof(ExportPaperFormat)));
                Data.Quality.AddRange(Enum.GetNames(typeof(PDFExportQualityType)).Select(n=>n.Replace("DPI","")));
            };
            Data.Run = Run;
            Data.SaveSet = delegate(string name)
            {
                var selection = new ViewSet();
                foreach (var row in Data.Rows.Where(r=>r.Included)) selection.Insert(views[row]);
                if (selection.Size==0) throw new InvalidOperationException("Select sheets or views first.");
                var manager = doc.PrintManager;
                manager.PrintRange = PrintRange.Select;
                using (var t = new Transaction(doc,"Save " + TDExportLabels.Name + " view/sheet set"))
                {
                    t.Start();
                    var settings = manager.ViewSheetSetting;
                    settings.CurrentViewSheetSet.Views = selection;
                    if (!settings.SaveAs(name) || t.Commit()!=TransactionStatus.Committed) throw new InvalidOperationException("Could not save the view/sheet set.");
                }
                foreach (var row in Data.Rows.Where(r=>r.Included))
                {
                    row.Sets.Add(name);
                    row.Fields["Set"]=String.Join(", ",row.Sets);
                }
            };
        }

        static string Value(Parameter param)
        {
            if (param == null || !param.HasValue) return "";
            return param.AsValueString() ?? param.AsString() ?? "";
        }
        static Dictionary<ElementId,List<string>> ReadSets(Document doc)
        {
            var sets = new Dictionary<ElementId,List<string>>();
            foreach (ViewSheetSet set in new FilteredElementCollector(doc).OfClass(typeof(ViewSheetSet)))
                foreach (View v in set.Views)
                {
                    if (!sets.ContainsKey(v.Id)) sets.Add(v.Id,new List<string>());
                    sets[v.Id].Add(set.Name);
                }
            return sets;
        }

        void ReadParameters(View view)
        {
            foreach (Parameter p in view.Parameters)
                if (p.Definition!=null) Data.Keys.Add(p.Definition.Name);
        }

        string Lookup(View view, ViewSheet sheet, string key)
        {
            string value;
            if (common.TryGetValue(key,out value)) return value;
            if (key.StartsWith("Project.",StringComparison.OrdinalIgnoreCase))
            {
                Data.EnsureFields();
                return common.TryGetValue(key,out value) ? value : "";
            }
            if (sheet!=null)
            {
                if (String.Equals(key,"Revision",StringComparison.OrdinalIgnoreCase))
                    return Value(sheet.get_Parameter(BuiltInParameter.SHEET_CURRENT_REVISION));
                if (String.Equals(key,"Size",StringComparison.OrdinalIgnoreCase))
                {
                    var box=sheet.Outline;
                    return TDPlan.SheetSize((box.Max.U-box.Min.U)*304.8,(box.Max.V-box.Min.V)*304.8);
                }
            }
            return Value(view.LookupParameter(key));
        }

        void Read(Document doc, HashSet<ElementId> open, ElementId current, bool sheetMode)
        {
            if (!doc.IsValidObject) throw new InvalidOperationException("The project is no longer available.");
            var pending=new List<KeyValuePair<TDItem,View>>();
            var newSamples=new List<View>();
            var sampled=new HashSet<ViewType>();
            var candidates=new FilteredElementCollector(doc).OfClass(sheetMode ? typeof(ViewSheet) : typeof(View));
            if (!sheetMode) candidates.WherePasses(new ElementClassFilter(typeof(ViewSheet),true));
            foreach (View v in candidates)
            {
                var sheet = v as ViewSheet;
                // Never ask Revit to prepare printable graphics while listing drawing sheets.
                if (sheet!=null ? sheet.IsPlaceholder || sheet.IsTemplate : v.IsTemplate || !v.CanBePrinted) continue;
                if (sampled.Add(v.ViewType)) newSamples.Add(v);
                var id=v.Id;
                var row = new TDItem { Id=v.UniqueId, Sheet=sheet!=null, ThreeD=v is View3D,
                    Active=current==id, Open=open.Contains(id) };
                if (sheet==null)
                {
                    try { var style=v.DisplayStyle; row.Shaded=style!=DisplayStyle.HLR && style!=DisplayStyle.Wireframe && style!=DisplayStyle.Undefined; }
                    catch(Autodesk.Revit.Exceptions.InvalidOperationException) { }
                }
                row.Fields["Name"] = v.Name;
                row.Fields["Number"] = sheet == null ? "" : sheet.SheetNumber;
                row.Fields["Type"] = v.ViewType.ToString();
                // Only visible cells or explicit search/sort/export requests need sheet metadata.
                View view = v;
                row.Lookup = key=>Lookup(view,sheet,key);
                row.ReadSets = delegate
                {
                    List<string> names;
                    return sets.Value.TryGetValue(id,out names) ? names : null;
                };
                pending.Add(new KeyValuePair<TDItem,View>(row,v));
            }

            // Publish the whole batch together so a failed view read can be retried without duplicates.
            if (Data.ReadFields!=null) samples.AddRange(newSamples);
            else foreach (var sample in newSamples) ReadParameters(sample);
            foreach (var item in pending)
            {
                views.Add(item.Key,item.Value);
                Data.Rows.Add(item.Key);
            }
        }

        internal void Run(TDJob job, TDProfile p)
        {
            foreach (var item in job.Items)
                if (item.Sheet && !views[item].CanBePrinted)
                    throw new InvalidOperationException("Revit cannot print sheet "+item.Number+".");
            p=p.ForJob(job);
            var target = Path.GetFullPath(Path.Combine(p.Folder,job.Target));
            if (job.Format=="PDF" && TDSheetPdf.Interactive(p))
            {
                TDSheetPdf.Print(job.Items.Select(i=>views[i]).ToList(),p,target);
                job.Report("Sent to PDF24 - finish in the printer app");
                return;
            }
            var dest = Path.GetDirectoryName(target);
            string temp = Path.Combine(dest,"td-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                var batch = job.Items.Select(i=>views[i]).ToList();
                var stem = Path.GetFileNameWithoutExtension(target);
                if (!Write(batch,job,temp,stem,p)) throw new IOException("Revit declined this export.");
                var outputs = Directory.GetFiles(temp,"*",SearchOption.AllDirectories);
                var extensions=new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetExtension(target) };
                if (extensions.Contains(".tiff")) extensions.Add(".tif");
                var main=outputs.Where(f=>Path.GetDirectoryName(f)==temp && extensions.Contains(Path.GetExtension(f))).ToList();
                var file = main.Count == 1 ? main[0] : main.FirstOrDefault(f=>String.Equals(Path.GetFileName(f),Path.GetFileName(target),StringComparison.OrdinalIgnoreCase));
                if (file == null || new FileInfo(file).Length == 0) throw new IOException("Missing or empty output. "+String.Join(", ",outputs.Select(Path.GetFileName)));
                var moves = outputs.ToDictionary(f=>f,f=>f==file ? target : Path.Combine(dest,f.Substring(temp.Length+1)));
                // DWG and DXF may generate the same plotting sidecar.
                foreach (var pair in moves.ToList())
                    if (Path.GetExtension(pair.Value).Equals(".pcp",StringComparison.OrdinalIgnoreCase) && File.Exists(pair.Value))
                        moves[pair.Key]=Path.ChangeExtension(pair.Value,job.Format+".pcp");
                foreach (string path in moves.Values)
                    if (File.Exists(path)) throw new IOException("File exists: " + Path.GetFileName(path));
                foreach (var pair in moves.OrderBy(kv=>kv.Key==file))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(pair.Value));
                    File.Move(pair.Key,pair.Value);
                }
            }
            finally
            {
                try { Directory.Delete(temp,true); } catch (IOException) { }
            }
        }

        static void Cad(ACADExportOptions o,TDProfile p)
        {
            if(!p.CadOverride) return;
            o.FileVersion=(ACADVersion)Enum.Parse(typeof(ACADVersion),p.CadVersion);
            o.TargetUnit=(ExportUnit)Enum.Parse(typeof(ExportUnit),p.CadUnit);
            o.ExportOfSolids=(SolidGeometry)Enum.Parse(typeof(SolidGeometry),p.CadSolid);
            o.LineScaling=(LineScaling)Enum.Parse(typeof(LineScaling),p.CadLine);
            o.Colors=(ExportColorMode)Enum.Parse(typeof(ExportColorMode),p.CadColors);
            o.SharedCoords=p.CadShared;
            o.ExportingAreas=p.CadAreas;
            o.PreserveCoincidentLines=p.CadCoincident;
            o.HideReferencePlane=p.CadPlanes;
            o.HideScopeBox=p.CadScope;
            o.HideUnreferenceViewTags=p.CadTags;
        }

        static bool Write(List<View> batch, TDJob job, string folder, string name, TDProfile p)
        {
            var first = batch.First();
            var doc = first.Document;
            var ids = batch.Select(v=>v.Id).ToList();
            var format = job.Format;
            if (format=="PDF") return TDSheetPdf.Write(doc,ids,folder,name,p);
            if (format == "DWG")
            {
                using (var o = p.Dwg=="Default" ? new DWGExportOptions() : DWGExportOptions.GetPredefinedOptions(doc,p.Dwg))
                {
                    Cad(o,p);
                    o.MergedViews = !p.Xrefs;
                    return doc.Export(folder,name,ids,o);
                }
            }
            if (format == "DXF")
            {
                using (var o = p.Dwg=="Default" ? new DXFExportOptions() : DXFExportOptions.GetPredefinedOptions(doc,p.Dwg))
                {
                    Cad(o,p);
                    return doc.Export(folder,name,ids,o);
                }
            }
            if (format == "DGN")
            {
                using (var o = p.Dgn=="Default" ? new DGNExportOptions() : DGNExportOptions.GetPredefinedOptions(doc,p.Dgn))
                {
                    if (p.Dgn=="Default")
                    {
                        string version = first is View3D ? "3D" : "2D";
                        var seed=Path.Combine(Path.GetDirectoryName(typeof(Document).Assembly.Location),"ACADInterop","V8-Metric-Seed"+version+".dgn");
                        if (File.Exists(seed)) { o.FileVersion=DGNFileFormat.DGNVersion8; o.SeedName=seed; }
                        o.MergedViews=!p.DgnRefs;
                    }
                    if (!String.IsNullOrWhiteSpace(p.Seed))
                    {
                        var seed=Environment.ExpandEnvironmentVariables(p.Seed);
                        if (!File.Exists(seed) || !String.Equals(Path.GetExtension(seed),".dgn",StringComparison.OrdinalIgnoreCase))
                            throw new ArgumentException("Choose an existing DGN seed file.");
                        o.FileVersion=DGNFileFormat.DGNVersion8; o.SeedName=seed;
                    }
                    return doc.Export(folder,name,ids,o);
                }
            }
            if (format == "DWF" || format == "DWFx")
            {
                var set = new ViewSet();
                foreach (var view in batch) set.Insert(view);
                DWFExportOptions o = format=="DWF" ? new DWFExportOptions() : new DWFXExportOptions();
                o.MergedViews = true;
                o.ExportObjectData=p.DwfProperties;
                o.ImageQuality=(DWFImageQuality)Enum.Parse(typeof(DWFImageQuality),p.DwfQuality);
                o.ImageFormat=(DWFImageFormat)Enum.Parse(typeof(DWFImageFormat),p.DwfImage);
                if(p.DwfPaper!="Default") o.PaperFormat=(ExportPaperFormat)Enum.Parse(typeof(ExportPaperFormat),p.DwfPaper);
                if(p.DwfOrientation!="Auto") o.PortraitLayout=p.DwfOrientation=="Portrait";
                o.CropBoxVisible = !p.HideCrop;
                o.ExportTexture=p.Textures;
                o.ExportingAreas=p.Areas;
                using (var transaction=new Transaction(doc,TDExportLabels.Name + " DWF export"))
                {
                    transaction.Start();
                    try { return format=="DWF" ? doc.Export(folder,name,set,o) : doc.Export(folder,name,set,(DWFXExportOptions)o); }
                    finally { transaction.RollBack(); }
                }
            }
            if (format == "NWC")
            {
                if (!OptionalFunctionalityUtils.IsNavisworksExporterAvailable()) throw new InvalidOperationException("Install the Revit Navisworks exporter.");
                using (var o = new NavisworksExportOptions { ExportScope=p.NwcModel ? NavisworksExportScope.Model : NavisworksExportScope.View, ViewId=first.Id,
                    Parameters=(NavisworksParameters)Enum.Parse(typeof(NavisworksParameters),p.NwcParameters),
                    ConvertLinkedCADFormats=p.NwcCad, ConvertLights=p.NwcLights, DivideFileIntoLevels=p.NwcLevels,
                    FindMissingMaterials=p.NwcMaterials, ExportRoomGeometry=p.NwcRooms, ExportRoomAsAttribute=p.NwcRoomData,
                    ExportUrls=p.NwcUrls, ExportElementIds=p.NwcIds, ExportParts=p.NwcParts,
                    FacetingFactor=Double.Parse(p.NwcFactor,System.Globalization.CultureInfo.InvariantCulture),
                    ExportLinks = p.Links, ConvertElementProperties = p.Properties, Coordinates = p.Shared ? NavisworksCoordinates.Shared : NavisworksCoordinates.Internal })
                    doc.Export(folder,name,o);
                return true;
            }
            if (format=="IFC") return TDSheetIfc.Write(first,folder,name,p);
            if (format=="XML")
            {
                var item=job.Items.First();
                WriteXml(first,item,Path.Combine(folder,name+".xml"),p);
                return true;
            }
            if (format=="HTML")
            {
                using (var html=new StreamWriter(Path.Combine(folder,name+".html")))
                {
                    html.WriteLine("<!doctype html><meta charset=utf-8><title>"+System.Net.WebUtility.HtmlEncode(name)+"</title>");
                    html.WriteLine("<style>body{font:16px Segoe UI,sans-serif;background:#eef2f6;margin:0}section{margin:2em auto;padding:1em;background:white;max-width:1400px;break-after:page}img{display:block;width:100%}h2{font-size:1em;color:#244669}</style>");
                    foreach (var view in batch)
                    {
                        WriteImage(doc,view.Id,folder,ImageFileType.PNG,p);
                        var image=Directory.GetFiles(folder,"*.png").Single();
                        var sheet=view as ViewSheet;
                        string title=(sheet==null ? "" : sheet.SheetNumber+" - ")+view.Name;
                        html.WriteLine("<section><h2>"+System.Net.WebUtility.HtmlEncode(title)+"</h2><img src='data:image/png;base64,"+
                            Convert.ToBase64String(File.ReadAllBytes(image))+"'></section>");
                        File.Delete(image);
                    }
                }
            }
            else
            {
                format=Path.GetExtension(job.Target).TrimStart('.').ToUpperInvariant();
                string imageType=format=="JPG" ? "JPEG"+p.Jpeg : format=="TGA" ? "TARGA" : format;
                WriteImage(doc,first.Id,folder,(ImageFileType)Enum.Parse(typeof(ImageFileType),imageType),p);
            }
            return true;
        }

        static void WriteXml(View view,TDItem item,string path,TDProfile p)
        {
            bool fragment=p.XmlMode=="Fragment";
            using(var w=XmlWriter.Create(path,new XmlWriterSettings { Indent=true, OmitXmlDeclaration=fragment,
                ConformanceLevel=fragment ? ConformanceLevel.Fragment : ConformanceLevel.Document }))
            {
                if(!fragment)
                {
                    w.WriteStartElement(XmlConvert.VerifyNCName(p.XmlRoot));
                    w.WriteAttributeString("name",view.Name);
                    w.WriteAttributeString("project",item.Project);
                }
                if(p.ProjectXml && view.Document.ProjectInformation!=null)
                {
                    w.WriteStartElement("ProjectInformation");
                    WriteParameters(w,view.Document.ProjectInformation);
                    w.WriteEndElement();
                }
                if(!p.XmlCustom) WriteParameters(w,view);
                else
                {
                    if(p.XmlFields.Length==0) throw new ArgumentException("Add an XML element first.");
                    for(int i=0;i<p.XmlFields.Length;i+=3)
                    {
                        string key=p.XmlFields[i];
                        w.WriteElementString(XmlConvert.VerifyNCName(p.XmlFields[i+1]),key=="" ? TDPlan.Expand(p.XmlFields[i+2],item) : item.Get(key));
                    }
                }
                if(!fragment) w.WriteEndElement();
            }
        }
        static void WriteParameters(XmlWriter writer,Element element)
        {
            foreach(Parameter field in element.Parameters)
            {
                writer.WriteStartElement("Parameter");
                writer.WriteAttributeString("name",field.Definition.Name);
                writer.WriteString(Value(field));
                writer.WriteEndElement();
            }
        }

        static void WriteImage(Document doc,ElementId id,string folder,ImageFileType type,TDProfile p)
        {
            using (var o=new ImageExportOptions { ExportRange=ExportRange.SetOfViews, FilePath=Path.Combine(folder,"preview"),
                ImageResolution=(ImageResolution)Enum.Parse(typeof(ImageResolution),"DPI_"+p.ImageDpi),
                FitDirection=(FitDirectionType)Enum.Parse(typeof(FitDirectionType),p.ImageAxis),
                ZoomType=ZoomFitType.FitToPage, PixelSize=p.ImageScale=="Zoom"?1024:Int32.Parse(p.Pixels), HLRandWFViewsFileType=type, ShadowViewsFileType=type })
            {
                o.SetViewsAndSheets(new List<ElementId> { id });
                if(p.ImageScale=="Zoom")
                {
                    o.ZoomType=ZoomFitType.Zoom;
                    o.Zoom=Int32.Parse(p.ImageZoom);
                }
                doc.ExportImage(o);
            }
        }
    }
}
