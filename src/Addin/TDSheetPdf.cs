using System;
using System.Collections.Generic;
using System.Diagnostics;
using PrinterSettings=System.Drawing.Printing.PrinterSettings;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal static class TDSheetPdf
    {
        internal const string Native="Revit Native", Pdf24="PDF24";

        static string Creator()
        {
            // Never take an executable path from an imported profile.
            foreach (var kind in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86})
            {
                string root=Environment.GetFolderPath(kind);
                if (String.IsNullOrEmpty(root)) continue;
                string tool=Path.Combine(root,"PDF24","pdf24-DocTool.exe");
                if (File.Exists(tool)) return tool;
            }
            return null;
        }

        static bool HasPrinter()
        {
            try { return PrinterSettings.InstalledPrinters.Cast<string>().Any(n=>String.Equals(n,Pdf24,StringComparison.OrdinalIgnoreCase)); }
            catch (Exception) { return false; }
        }

        internal static void Discover(Document doc,TDData data)
        {
            data.Pdf24Installed=Creator()!=null;
            data.Pdf24Printer=HasPrinter();
            foreach (string name in ExportPDFSettings.ListNames(doc))
            {
                var saved=ExportPDFSettings.FindByName(doc,name);
                if (saved==null) continue;
                using (var o=saved.GetOptions())
                {
                    data.PdfSetups[name]=new TDProfile {
                        PdfSetup=name, Paper=o.PaperFormat.ToString(), Orientation=o.PaperOrientation.ToString(),
                        PdfOffset=o.PaperPlacement!=PaperPlacementType.Center, PdfX=o.OriginOffsetX*304.8, PdfY=o.OriginOffsetY*304.8,
                        Scale=o.ZoomType==ZoomType.FitToPage ? "Fit" : o.ZoomPercentage.ToString(),
                        Quality=o.ExportQuality.ToString().Replace("DPI",""), Raster=o.AlwaysUseRaster,
                        RasterQuality=o.RasterQuality.ToString(), Color=o.ColorDepth.ToString(),
                        HideCrop=o.HideCropBoundaries, HidePlanes=o.HideReferencePlane, HideScope=o.HideScopeBoxes,
                        HideTags=o.HideUnreferencedViewTags, Blue=o.ViewLinksInBlue, Thin=o.ReplaceHalftoneWithThinLines,
                        Mask=o.MaskCoincidentLines, PdfCombine=o.Combine ? "One file" : ""
                    };
                }
            }
        }

        internal static bool Interactive(TDProfile p) { return p.PdfPrinter==Pdf24 && p.PdfAssistant; }

        static void CheckPdf(string file)
        {
            using (var f=File.OpenRead(file))
            {
                var bytes=new byte[5];
                if (f.Read(bytes,0,5)!=5 || System.Text.Encoding.ASCII.GetString(bytes)!="%PDF-")
                    throw new IOException("The output is not a PDF.");
                var tail=new byte[Math.Min(2048L,f.Length)];
                f.Seek(-tail.Length,SeekOrigin.End);
                if (!System.Text.Encoding.ASCII.GetString(tail,0,f.Read(tail,0,tail.Length)).Contains("%%EOF"))
                    throw new IOException("The PDF is incomplete.");
            }
        }

        static void Convert24(string source,string target)
        {
            var tool=Creator();
            if (tool==null) throw new InvalidOperationException("Install PDF24 Creator or select Revit Native.");
            var args="-applyProfile -profile default/best -outputFile \""+target+"\" \""+source+"\"";
            using (var proc=Process.Start(new ProcessStartInfo(tool,args) {
                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden }))
            {
                if (proc==null || !proc.WaitForExit(180000)) throw new IOException("PDF24 did not finish in time.");
                if (proc.ExitCode!=0) throw new IOException("PDF24 reported error "+proc.ExitCode+".");
            }
            if (!File.Exists(target)) throw new IOException("PDF24 did not return a file. Check PDF24 Creator or select Revit Native.");
            CheckPdf(target);
        }

        internal static bool Write(Document doc,List<ElementId> ids,string folder,string name,TDProfile p)
        {
            if (p.PdfPrinter!=Native && p.PdfPrinter!=Pdf24) throw new ArgumentException("Select a PDF printer.");
            if (Interactive(p)) throw new InvalidOperationException("Choose automatic PDF output.");
            bool convert=p.PdfPrinter==Pdf24;
            string intermediate=convert ? Path.Combine(folder,"pages") : folder;
            Directory.CreateDirectory(intermediate);
            using (var o=new PDFExportOptions())
            {
                // One job is one file. The planner has already selected and ordered its pages.
                o.Combine=true;
                o.FileName=convert ? "pages" : "output";
                o.PaperFormat=(ExportPaperFormat)Enum.Parse(typeof(ExportPaperFormat),p.Paper);
                if (o.PaperFormat!=ExportPaperFormat.Default)
                    o.PaperOrientation=(PageOrientationType)Enum.Parse(typeof(PageOrientationType),p.Orientation);
                o.PaperPlacement=p.PdfOffset ? PaperPlacementType.LowerLeft : PaperPlacementType.Center;
                if (p.PdfOffset) { o.OriginOffsetX=p.PdfX/304.8; o.OriginOffsetY=p.PdfY/304.8; }
                o.ZoomType=p.Scale=="Fit" ? ZoomType.FitToPage : ZoomType.Zoom;
                if (p.Scale!="Fit") o.ZoomPercentage=Int32.Parse(p.Scale);
                o.ColorDepth=(ColorDepthType)Enum.Parse(typeof(ColorDepthType),p.Color);
                o.ExportQuality=(PDFExportQualityType)Enum.Parse(typeof(PDFExportQualityType),"DPI"+p.Quality);
                o.HideCropBoundaries=p.HideCrop;
                o.HideScopeBoxes=p.HideScope;
                o.HideReferencePlane=p.HidePlanes;
                o.HideUnreferencedViewTags=p.HideTags;
                o.ReplaceHalftoneWithThinLines=p.Thin;
                o.MaskCoincidentLines=p.Mask;
                o.ViewLinksInBlue=p.Blue;
                o.AlwaysUseRaster=p.Raster;
                o.RasterQuality=(RasterQualityType)Enum.Parse(typeof(RasterQualityType),p.RasterQuality);
                o.StopOnError=true;
                if (!doc.Export(intermediate,ids,o)) return false;
            }
            string source=Directory.GetFiles(intermediate,"*.pdf").Single();
            CheckPdf(source);
            if (convert)
            {
                Convert24(source,Path.Combine(folder,name+".pdf"));
                File.Delete(source);
            }
            return true;
        }

        static string DriverSize(View v,TDProfile p,out PageOrientationType orientation)
        {
            var box=v.Outline;
            double width=(box.Max.U-box.Min.U)*304.8, height=(box.Max.V-box.Min.V)*304.8;
            bool automatic=p.Paper=="Default";
            orientation=automatic || p.Orientation=="Auto" ?
                (width>=height ? PageOrientationType.Landscape : PageOrientationType.Portrait) :
                (PageOrientationType)Enum.Parse(typeof(PageOrientationType),p.Orientation);
            if (!automatic) return p.Paper.Replace("ISO_A","A").Replace("_"," ");
            if (!(v is ViewSheet)) return "A4";
            var printer=new PrinterSettings { PrinterName=Pdf24 };
            var size=printer.PaperSizes.Cast<System.Drawing.Printing.PaperSize>()
                .Select(s=>new { s.PaperName, Error=Math.Max(Math.Abs(Math.Max(width,height)-Math.Max(s.Width,s.Height)*.254),
                    Math.Abs(Math.Min(width,height)-Math.Min(s.Width,s.Height)*.254)) })
                .OrderBy(x=>x.Error).FirstOrDefault();
            if (size==null || size.Error>3) throw new InvalidOperationException("No matching PDF24 paper for "+v.Name+". Choose a paper size.");
            return size.PaperName;
        }

        internal static void Print(List<View> batch,TDProfile p,string output)
        {
            if (!Interactive(p) || !HasPrinter()) throw new InvalidOperationException("The PDF24 printer is unavailable.");
            var doc=batch[0].Document;
            if (doc.IsLinked || doc.IsReadOnly || doc.IsModifiable) throw new InvalidOperationException("PDF24 Assistant needs an editable host project.");
            PageOrientationType orientation;
            string size=DriverSize(batch[0],p,out orientation);
            foreach (var view in batch.Skip(1))
            {
                PageOrientationType other;
                if (DriverSize(view,p,out other)!=size || other!=orientation)
                    throw new InvalidOperationException("For mixed paper sizes or orientations, turn off PDF24 Assistant or use separate files.");
            }
            var previous=doc.PrintManager;
            string originalName=previous.PrinterName;
            // Revit only honors the selected paper and ordered view set after saving temporary settings.
            // Always undo these changes and restore the global printer, including after a failed submission.
            using (var group=new TransactionGroup(doc,TDExportLabels.Name + " temporary print settings"))
            {
                group.Start();
                try
                {
                    var m=doc.PrintManager;
                    m.SelectNewPrintDriver(Pdf24);
                    if (!String.Equals(m.PrinterName,Pdf24,StringComparison.OrdinalIgnoreCase) || m.IsVirtual==VirtualPrinterType.None)
                        throw new InvalidOperationException("Choose a virtual PDF24 printer.");
                    m.PrintRange=PrintRange.Select;
                    m.CombinedFile=true;
                    m.Apply();
                    string temp=TDExportLabels.Name + " " + Guid.NewGuid().ToString("N");
                    using (var t=new Transaction(doc,TDExportLabels.Name + " print job"))
                    {
                        t.Start();
                        var setup=m.PrintSetup;
                        setup.CurrentPrintSetting=setup.InSession;
                        var pp=setup.CurrentPrintSetting.PrintParameters;
                        var paper=m.PaperSizes.Cast<Autodesk.Revit.DB.PaperSize>().FirstOrDefault(z=>String.Equals(z.Name,size,StringComparison.OrdinalIgnoreCase));
                        if (paper==null) throw new ArgumentException("Paper size "+size+" is unavailable in PDF24.");
                        pp.PaperSize=paper;
                        pp.PageOrientation=orientation;
                        pp.PaperPlacement=p.PdfOffset ? PaperPlacementType.LowerLeft : PaperPlacementType.Center;
                        if (p.PdfOffset)
                        {
                            pp.MarginType=MarginType.UserDefined;
                            pp.OriginOffsetX=p.PdfX/304.8; pp.OriginOffsetY=p.PdfY/304.8;
                        }
                        pp.ZoomType=p.Scale=="Fit" ? ZoomType.FitToPage : ZoomType.Zoom;
                        if (p.Scale!="Fit") pp.Zoom=Int32.Parse(p.Scale);
                        pp.ColorDepth=(ColorDepthType)Enum.Parse(typeof(ColorDepthType),p.Color);
                        pp.HiddenLineViews=p.Raster ? HiddenLineViewsType.RasterProcessing : HiddenLineViewsType.VectorProcessing;
                        pp.RasterQuality=(RasterQualityType)Enum.Parse(typeof(RasterQualityType),p.RasterQuality);
                        pp.HideCropBoundaries=p.HideCrop; pp.HideScopeBoxes=p.HideScope; pp.HideReforWorkPlanes=p.HidePlanes;
                        pp.HideUnreferencedViewTags=p.HideTags; pp.ReplaceHalftoneWithThinLines=p.Thin;
                        pp.ViewLinksinBlue=p.Blue; pp.MaskCoincidentLines=p.Mask;
                        if (!setup.SaveAs(temp)) throw new InvalidOperationException("Unable to prepare printer settings.");
                        var ss=m.ViewSheetSetting;
                        ss.CurrentViewSheetSet=ss.InSession;
                        var set=new ViewSet();
                        foreach (var view in batch) set.Insert(view);
                        ss.CurrentViewSheetSet.Views=set;
                        ss.CurrentViewSheetSet.IsAutomatic=false;
                        ss.CurrentViewSheetSet.OrderedViewList=batch;
                        if (!ss.SaveAs(temp) || t.Commit()!=TransactionStatus.Committed) throw new InvalidOperationException("Unable to prepare print order.");
                    }
                    m=doc.PrintManager;
                    if (m.ViewSheetSetting.CurrentViewSheetSet.Views.Size!=batch.Count ||
                        !String.Equals(m.PrinterName,Pdf24,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Revit could not confirm the PDF24 print job.");
                    m.CombinedFile=true;
                    m.PrintToFileName=output;
                    if (!m.SubmitPrint()) throw new IOException("Revit declined the PDF24 print job.");
                }
                finally
                {
                    try { group.RollBack(); }
                    finally
                    {
                        doc.PrintManager.SelectNewPrintDriver(originalName);
                        previous.Apply();
                    }
                }
            }
        }
    }
}