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
                ButtonDialog.Show("TDSheet",e.Message);
#endif
                return Result.Cancelled;
            }
        }
    }

    internal sealed class TDSheetExport
    {
        internal readonly TDData Data = new TDData();
        readonly Dictionary<TDItem, View> views = new Dictionary<TDItem, View>();
        readonly DateTime now = DateTime.Now;
        internal TDSheetExport(UIDocument ui)
            : this(ui.Document,new HashSet<ElementId>(ui.GetOpenUIViews().Select(v=>v.ViewId)),ui.ActiveView.Id) { }

        internal TDSheetExport(Document doc, HashSet<ElementId> open, ElementId current)
        {
            Register(doc, false, open, current);
            var links = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
                .GroupBy(l=>l.GetTypeId()).Select(g=>g.First().GetLinkDocument()).Where(d=>d!=null).Distinct();
            foreach (var link in links) Register(link,true,open,current);
            Data.Dwg.AddRange(BaseExportOptions.GetPredefinedSetupNames(doc));
            Data.Dgn.AddRange(DGNExportOptions.GetPredefinedSetupNames(doc));
            Data.Papers.AddRange(Enum.GetNames(typeof(ExportPaperFormat)));
            Data.Quality.AddRange(Enum.GetNames(typeof(PDFExportQualityType)).Select(n=>n.Replace("DPI","")));
            TDSheetPdf.Discover(doc,Data);
            TDSheetIfc.Discover(doc,Data);
            Data.Run = Run;
            Data.SaveSet = delegate(string name)
            {
                var selection = new ViewSet();
                foreach (var row in Data.Rows.Where(r=>r.Included && !r.Linked)) selection.Insert(views[row]);
                if (selection.Size==0 || Data.Rows.Any(r=>r.Included && r.Linked)) throw new InvalidOperationException("Select views from the host project only.");
                var manager = doc.PrintManager;
                manager.PrintRange = PrintRange.Select;
                using (var t = new Transaction(doc,"Save TDSheet view/sheet set"))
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
        void Register(Document doc, bool linked, HashSet<ElementId> open, ElementId current)
        {
            string source = doc.Title;
            int i = 1;
            while (Data.Projects.Contains(source)) source = doc.Title + " (" + (++i) + ")";
            // Revit API access stays on the command thread, inside the modal dialog.
            Data.Register(source,sheetMode=>Read(doc,source,linked,open,current,sheetMode));
        }

        void Read(Document doc, string source, bool linked, HashSet<ElementId> open, ElementId current, bool sheetMode)
        {
            if (!doc.IsValidObject) throw new InvalidOperationException("File unavailable: "+source);
            var pending=new List<KeyValuePair<TDItem,View>>();
            var sets = new Dictionary<ElementId,List<string>>();
            foreach (ViewSheetSet set in new FilteredElementCollector(doc).OfClass(typeof(ViewSheetSet)))
                foreach (View v in set.Views)
                {
                    if (!sets.ContainsKey(v.Id)) sets.Add(v.Id,new List<string>());
                    sets[v.Id].Add(set.Name);
                }
            var project = doc.ProjectInformation;
            var projectValues = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            if (project != null)
                foreach (Parameter p in project.Parameters)
                    if (p.Definition != null) projectValues["Project." + p.Definition.Name] = Value(p);
            var keys=new HashSet<string>(projectValues.Keys);
            var sampled = new HashSet<ViewType>();
            string date=now.ToString("yyyy-MM-dd"), time=now.ToString("HH-mm-ss");
            string day=now.ToString("dd"),month=now.ToString("MM"),year=now.ToString("yyyy");
            string hour=now.ToString("HH"),minute=now.ToString("mm");
            var candidates=new FilteredElementCollector(doc).OfClass(sheetMode ? typeof(ViewSheet) : typeof(View));
            if (!sheetMode) candidates.WherePasses(new ElementClassFilter(typeof(ViewSheet),true));
            foreach (View v in candidates)
            {
                var sheet = v as ViewSheet;
                if (v.IsTemplate || (sheet != null && sheet.IsPlaceholder) || !v.CanBePrinted) continue;
                if (sampled.Add(v.ViewType))
                    foreach (Parameter p in v.Parameters)
                        if (p.Definition != null) keys.Add(p.Definition.Name);
                var row = new TDItem { Id = (linked ? source + "|" : "") + v.UniqueId, Sheet = sheet != null, Linked = linked, ThreeD = v is View3D,
                    Active = !linked && current == v.Id, Open = !linked && open.Contains(v.Id) };
                if (sheet==null)
                {
                    try { var style=v.DisplayStyle; row.Shaded=style!=DisplayStyle.HLR && style!=DisplayStyle.Wireframe && style!=DisplayStyle.Undefined; }
                    catch(Autodesk.Revit.Exceptions.InvalidOperationException) { }
                }
                row.Fields["Project"] = source;
                row.Fields["Name"] = v.Name;
                row.Fields["Number"] = sheet == null ? "" : sheet.SheetNumber;
                row.Fields["Type"] = v.ViewType.ToString();
                row.Fields["Date"]=date;
                row.Fields["Time"]=time;
                row.Fields["Day"]=day;
                row.Fields["Month"]=month;
                row.Fields["Year"]=year;
                row.Fields["Hour"]=hour;
                row.Fields["Minute"]=minute;
                if (sheet != null)
                {
                    row.Fields["Revision"] = Value(sheet.get_Parameter(BuiltInParameter.SHEET_CURRENT_REVISION));
                    var box = sheet.Outline;
                    row.Fields["Size"] = TDPlan.SheetSize((box.Max.U-box.Min.U)*304.8,(box.Max.V-box.Min.V)*304.8);
                }
                if (sets.ContainsKey(v.Id)) row.Sets.AddRange(sets[v.Id]);
                row.Fields["Set"] = String.Join(", ",row.Sets);
                View view = v;
                row.Lookup = key => projectValues.ContainsKey(key) ? projectValues[key] : Value(view.LookupParameter(key));
                pending.Add(new KeyValuePair<TDItem,View>(row,v));
            }

            // Publish the whole batch together so a failed link can be retried without duplicates.
            Data.Keys.UnionWith(keys);
            foreach (var item in pending)
            {
                views.Add(item.Key,item.Value);
                Data.Rows.Add(item.Key);
            }
        }

        internal void Run(TDJob job, TDProfile p)
        {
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
                using (var transaction=new Transaction(doc,"TDSheet DWF export"))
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
