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
        {
            var doc = ui.Document;
            var open = new HashSet<ElementId>(ui.GetOpenUIViews().Select(v=>v.ViewId));
            Read(doc, false, open, ui.ActiveView.Id);
            var links = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
                .Select(l=>l.GetLinkDocument()).Where(d=>d!=null).Distinct();
            foreach (var link in links) Read(link,true,open,ui.ActiveView.Id);
            Data.Dwg.AddRange(BaseExportOptions.GetPredefinedSetupNames(doc));
            Data.Dgn.AddRange(DGNExportOptions.GetPredefinedSetupNames(doc));
            Data.Papers.AddRange(Enum.GetNames(typeof(ExportPaperFormat)));
            Data.Quality.AddRange(Enum.GetNames(typeof(PDFExportQualityType)).Select(n=>n.Replace("DPI","")));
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
        void Read(Document doc, bool linked, HashSet<ElementId> open, ElementId current)
        {
            string source = doc.Title;
            int i = 1;
            while (Data.Projects.Contains(source)) source = doc.Title + " (" + (++i) + ")";
            Data.Projects.Add(source);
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
            Data.Keys.UnionWith(projectValues.Keys);
            var sampled = new HashSet<ViewType>();
            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)))
            {
                var sheet = v as ViewSheet;
                if (v.IsTemplate || (sheet != null && sheet.IsPlaceholder) || !v.CanBePrinted) continue;
                if (sampled.Add(v.ViewType))
                    foreach (Parameter p in v.Parameters)
                        if (p.Definition != null) Data.Keys.Add(p.Definition.Name);
                var row = new TDItem { Id = (linked ? doc.Title + "|" : "") + v.UniqueId, Sheet = sheet != null, Linked = linked, ThreeD = v is View3D,
                    Active = !linked && current == v.Id, Open = !linked && open.Contains(v.Id) };
                row.Fields["Project"] = source;
                row.Fields["Name"] = v.Name;
                row.Fields["Number"] = sheet == null ? "" : sheet.SheetNumber;
                row.Fields["Type"] = v.ViewType.ToString();
                row.Fields["Date"] = now.ToString("yyyy-MM-dd");
                row.Fields["Time"] = now.ToString("HH-mm-ss");
                row.Fields["Day"]=now.ToString("dd");
                row.Fields["Month"]=now.ToString("MM");
                row.Fields["Year"]=now.ToString("yyyy");
                row.Fields["Hour"]=now.ToString("HH");
                row.Fields["Minute"]=now.ToString("mm");
                if (sheet != null)
                {
                    row.Fields["Revision"] = Value(sheet.get_Parameter(BuiltInParameter.SHEET_CURRENT_REVISION));
                    var box = sheet.Outline;
                    row.Fields["Size"] = Math.Round((box.Max.U-box.Min.U)*304.8) + " x " + Math.Round((box.Max.V-box.Min.V)*304.8) + " mm";
                }
                if (sets.ContainsKey(v.Id)) row.Sets.AddRange(sets[v.Id]);
                row.Fields["Set"] = String.Join(", ",row.Sets);
                View view = v;
                row.Lookup = key => projectValues.ContainsKey(key) ? projectValues[key] : Value(view.LookupParameter(key));
                views.Add(row,v);
                Data.Rows.Add(row);
            }
        }

        internal void Run(TDJob job, TDProfile p)
        {
            var target = Path.GetFullPath(Path.Combine(p.Folder,job.Target));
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
                if (job.Format=="TIFF") extensions.Add(".tif");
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

        static bool Write(List<View> batch, TDJob job, string folder, string name, TDProfile p)
        {
            var first = batch.First();
            var doc = first.Document;
            var ids = batch.Select(v=>v.Id).ToList();
            var format = job.Format;
            if (format == "PDF")
            {
                using (var o = new PDFExportOptions())
                {
                    o.Combine = true;
                    o.FileName = name + ".pdf";
                    o.PaperFormat = (ExportPaperFormat)Enum.Parse(typeof(ExportPaperFormat),p.Paper);
                    if (o.PaperFormat != ExportPaperFormat.Default)
                    {
                        o.PaperOrientation = (PageOrientationType)Enum.Parse(typeof(PageOrientationType),p.Orientation);
                        o.PaperPlacement = PaperPlacementType.Center;
                        o.ZoomType = p.Scale=="Fit" ? ZoomType.FitToPage : ZoomType.Zoom;
                        if (p.Scale!="Fit") o.ZoomPercentage = Int32.Parse(p.Scale);
                    }
                    o.ColorDepth = (ColorDepthType)Enum.Parse(typeof(ColorDepthType),p.Color);
                    o.ExportQuality = (PDFExportQualityType)Enum.Parse(typeof(PDFExportQualityType),"DPI"+p.Quality);
                    o.HideCropBoundaries = p.HideCrop;
                    o.HideScopeBoxes = p.HideScope;
                    o.HideReferencePlane = p.HidePlanes;
                    o.HideUnreferencedViewTags = p.HideTags;
                    o.ReplaceHalftoneWithThinLines = p.Thin;
                    o.ViewLinksInBlue = p.Blue;
                    o.AlwaysUseRaster = p.Raster;
                    o.RasterQuality = (RasterQualityType)Enum.Parse(typeof(RasterQualityType),p.RasterQuality);
                    o.StopOnError = true;
                    return doc.Export(folder,ids,o);
                }
            }
            if (format == "DWG")
            {
                using (var o = p.Dwg=="Default" ? new DWGExportOptions() : DWGExportOptions.GetPredefinedOptions(doc,p.Dwg))
                {
                    o.MergedViews = !p.Xrefs;
                    return doc.Export(folder,name,ids,o);
                }
            }
            if (format == "DXF")
            {
                using (var o = p.Dwg=="Default" ? new DXFExportOptions() : DXFExportOptions.GetPredefinedOptions(doc,p.Dwg))
                    return doc.Export(folder,name,ids,o);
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
                        o.MergedViews=true;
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
                o.ExportObjectData = p.Properties;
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
                using (var o = new NavisworksExportOptions { ExportScope = NavisworksExportScope.View, ViewId = first.Id,
                    ExportLinks = p.Links, ConvertElementProperties = p.Properties, Coordinates = p.Shared ? NavisworksCoordinates.Shared : NavisworksCoordinates.Internal })
                    doc.Export(folder,name,o);
                return true;
            }
            if (format == "IFC")
            {
                using (var t = new Transaction(doc,"TDSheet IFC export"))
                using (var o = new IFCExportOptions { FilterViewId = first.Id, FileVersion = (IFCVersion)Enum.Parse(typeof(IFCVersion),p.Ifc) })
                {
                    o.SpaceBoundaryLevel=Int32.Parse(p.Boundary);
                    o.ExportBaseQuantities=p.Quantities;
                    o.WallAndColumnSplitting=p.SplitWalls;
                    t.Start();
                    try { return doc.Export(folder,name,o); }
                    finally { t.RollBack(); }
                }
            }
            if (format == "XML")
            {
                using (var writer = XmlWriter.Create(Path.Combine(folder,name+".xml"),new XmlWriterSettings { Indent = true }))
                {
                    writer.WriteStartElement("View");
                    writer.WriteAttributeString("name",first.Name);
                    writer.WriteAttributeString("project",doc.Title);
                    if (p.ProjectXml && doc.ProjectInformation!=null)
                    {
                        writer.WriteStartElement("ProjectInformation");
                        foreach (Parameter info in doc.ProjectInformation.Parameters)
                        {
                            writer.WriteStartElement("Parameter");
                            writer.WriteAttributeString("name",info.Definition.Name);
                            writer.WriteString(Value(info));
                            writer.WriteEndElement();
                        }
                        writer.WriteEndElement();
                    }
                    foreach (Parameter parameter in first.Parameters)
                    {
                        writer.WriteStartElement("Parameter");
                        writer.WriteAttributeString("name",parameter.Definition.Name);
                        writer.WriteString(Value(parameter));
                        writer.WriteEndElement();
                    }
                    writer.WriteEndElement();
                }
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
                string imageType=format=="JPG" ? "JPEG"+p.Jpeg : format=="TGA" ? "TARGA" : format;
                WriteImage(doc,first.Id,folder,(ImageFileType)Enum.Parse(typeof(ImageFileType),imageType),p);
            }
            return true;
        }

        static void WriteImage(Document doc,ElementId id,string folder,ImageFileType type,TDProfile p)
        {
            using (var o=new ImageExportOptions { ExportRange=ExportRange.SetOfViews, FilePath=Path.Combine(folder,"preview"),
                ImageResolution=(ImageResolution)Enum.Parse(typeof(ImageResolution),"DPI_"+p.ImageDpi),
                FitDirection=(FitDirectionType)Enum.Parse(typeof(FitDirectionType),p.ImageAxis),
                ZoomType=ZoomFitType.FitToPage, PixelSize=Int32.Parse(p.Pixels), HLRandWFViewsFileType=type, ShadowViewsFileType=type })
            {
                o.SetViewsAndSheets(new List<ElementId> { id });
                doc.ExportImage(o);
            }
        }
    }
}
