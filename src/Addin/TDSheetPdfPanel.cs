using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace BimTd.Revit
{
    internal sealed partial class TDSheetWindow
    {
        readonly TextBox offsetX=Input("0",64), offsetY=Input("0",64), zoomValue=Input("100",66);
        readonly TextBox pdfFileName=Input("{Project} - {Date}",188);
        readonly CheckBox assistant=Check("Open PDF24 Assistant"), descending=Check("Descending");
        readonly TextBlock pdfCount=Hint(""),printerNote=Hint("");
        readonly RadioButton centered=Radio("Center"), offset=Radio("Offset from corner");
        readonly RadioButton fit=Radio("Fit to page"), zoom=Radio("Zoom");
        readonly RadioButton vector=Radio("Vector processing"), raster=Radio("Raster processing");
        readonly RadioButton separate=Radio("Create separate files"), together=Radio("Combine into a single file"), grouped=Radio("Combine into multiple files");
        ComboBox printer, preset, margin, groupField, sortField, paper, orientation;
        FrameworkElement setupRow, dpiRow, pdfOutput, fileTools, orderOptions, fileOptions, groupRow;
        GroupBox placementBox, zoomBox, linesBox, appearanceBox, pdfOptions;
        bool updatingPdf;
        static RadioButton Radio(string title)
        {
            return new RadioButton { Content=title,VerticalContentAlignment=VerticalAlignment.Center, MinHeight=21 };
        }
        static GroupBox PdfBox(string title,params FrameworkElement[] rows)
        {
            var panel=new StackPanel { Margin=new Thickness(9,4,7,5) };
            foreach(var row in rows)
            {
                row.VerticalAlignment=VerticalAlignment.Center;
                if(row is CheckBox || row is RadioButton)
                {
                    row.Margin=new Thickness(0,2,0,3);
                    ((Control)row).VerticalContentAlignment=VerticalAlignment.Center;
                }
                panel.Children.Add(row);
            }
            return new GroupBox { Header=title, Content=panel, BorderBrush=Rule,Margin=new Thickness(0,0,0,7) };
        }
        static void Place(Grid grid,UIElement field,int column,int row)
        {
            Grid.SetColumn(field,column); Grid.SetRow(field,row);
            if(!grid.Children.Contains(field)) grid.Children.Add(field);
        }
        void FormatColumns(string names, out StackPanel first,out StackPanel second,out StackPanel third)
        {
            var panel=new Grid();
            for(int i=0;i<3;i++) panel.ColumnDefinitions.Add(new ColumnDefinition());
            for(int i=0;i<2;i++) panel.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
            var left=new StackPanel { Margin=new Thickness(0,0,10,0) };
            var middle=new StackPanel { Margin=new Thickness(0,0,10,0) };
            var right=new StackPanel();
            Place(panel,left,0,0);
            Place(panel,middle,1,0);
            Place(panel,right,2,0);
            panel.SizeChanged+=delegate
            {
                bool narrow=panel.ActualWidth<945;
                panel.ColumnDefinitions[2].Width=narrow ? new GridLength(0) : new GridLength(1,GridUnitType.Star);
                Place(panel,middle,narrow?0:1,narrow?1:0);
                Place(panel,right,narrow?1:2,0);
                Grid.SetRowSpan(right,narrow?2:1);
            };
            first=left; second=middle; third=right;
            formatSections.Add(panel,names.Split(' '));
            settingsBody.Children.Add(panel);

        }

        void PdfSettings()
        {
            StackPanel left,middle,right;
            FormatColumns("PDF",out left,out middle,out right);
            centered.GroupName=offset.GroupName="Placement";
            fit.GroupName=zoom.GroupName="Scale";
            vector.GroupName=raster.GroupName="Lines";
            separate.GroupName=together.GroupName=grouped.GroupName="PdfFile";
            centered.IsChecked=fit.IsChecked=vector.IsChecked=separate.IsChecked=true;
            margin=Combo(new[]{"No margin","Custom (mm)"},120);
            placementBox=PdfBox("Paper Placement",centered,Line(offset,margin),Line(Field("X",offsetX),Field("Y",offsetY),Hint("mm")));
            left.Children.Add(placementBox);
            zoomBox=PdfBox("Zoom",fit,Line(zoom,zoomValue,Label("%")));
            left.Children.Add(zoomBox);
            var printers=data.Pdf24Installed || data.Pdf24Printer ? new[]{TDSheetPdf.Pdf24,TDSheetPdf.Native} : new[]{TDSheetPdf.Native};
            printer=Combo(printers,174);
            if (!data.Pdf24Installed) printer.SelectedItem=TDSheetPdf.Native;
            preset=Combo(new[]{"In-session"}.Concat(data.PdfSetups.Keys.OrderBy(k=>k)),174);
            setupRow=SettingField("Export setup",preset);
            assistant.IsChecked=!data.Pdf24Installed && data.Pdf24Printer;
            assistant.IsEnabled=data.Pdf24Installed;
            assistant.ToolTip="Send the job to the Windows PDF24 printer. Complete saving in PDF24. Turn this off for automatic file output.";
            left.Children.Add(PdfBox("Printer",SettingField("Printer",printer),setupRow,assistant,printerNote));
            paper=Choice("Paper",data.Papers,"Default",155);
            orientation=Choice("Orientation",new[]{"Auto","Portrait","Landscape"},"Auto",140);
            left.Children.Add(PdfBox("Paper Size",SettingField("Paper size",paper),SettingField("Orientation",orientation)));
            linesBox=PdfBox("Hidden Line Views",Hint("Remove lines using"),vector,raster);
            middle.Children.Add(linesBox);
            dpiRow=SettingField("DPI",Choice("Quality",data.Quality,"300",130));
            appearanceBox=PdfBox("Appearance",SettingField("Raster quality",Choice("RasterQuality",new[]{"Low","Medium","High","Presentation"},"High",140)),
                SettingField("Colors",Choice("Color",new[]{"Color","BlackLine","GrayScale"},"Color",140)),dpiRow);
            middle.Children.Add(appearanceBox);
            pdfOptions=PdfBox("Options",
                Flag("Blue","View links in blue (color only)"),Flag("HidePlanes","Hide ref/work planes",true),
                Flag("HideTags","Hide unreferenced view tags"),Flag("HideScope","Hide scope boxes",true),
                Flag("HideCrop","Hide crop boundaries",true),Flag("Thin","Replace halftone with thin lines"),
                Flag("Mask","Region edges mask coincident lines"));
            right.Children.Add(pdfOptions);

            var keys=data.Keys.OrderBy(x=>x).ToArray();
            groupField=Combo(new[]{"View/Sheet Set"}.Concat(keys.Where(k=>k!="Set")),182);
            groupRow=SettingField("Group by",groupField);
            sortField=Combo(new[]{"Table order"}.Concat(keys),160);
            var token=Combo(keys,142);
            var insert=ActionButton("Insert",delegate
            {
                int caret=pdfFileName.SelectionStart;
                string value="{"+token.Text+"}";
                pdfFileName.SelectedText=value;
                pdfFileName.Focus();
                pdfFileName.Select(caret+value.Length,0);
            });
            fileOptions=OptionsStrip(new StackPanel { Children={ Line(Field("Name",pdfFileName)),Line(token,insert) } });
            orderOptions=OptionsStrip(Line(sortField,descending));
            var names=Disclosure("Custom file name",fileOptions,orderOptions);
            var order=Disclosure("Page order",orderOptions,fileOptions);
            fileTools=Line(names,order);
            right.Children.Add(PdfBox("File",separate,together,grouped,groupRow,pdfCount,fileTools,fileOptions,orderOptions));
            foreach (var button in new[]{centered,offset,fit,zoom,vector,raster,separate,together,grouped})
                button.Checked+=delegate { UpdatePdf(); };
            foreach(var c in new[]{margin,groupField,paper,sortField,(ComboBox)options["Color"]})
                c.SelectionChanged+=delegate { UpdatePdf(); };
            assistant.Click+=delegate { UpdatePdf(); };
            printer.SelectionChanged+=delegate
            {
                if (loading) return;
                preset.SelectedIndex=0;
                UpdatePdf();
            };
            preset.SelectionChanged+=delegate
            {
                if (loading || updatingPdf) return;
                TDProfile profile;
                if (preset.SelectedIndex>0 && data.PdfSetups.TryGetValue((string)preset.SelectedItem,out profile))
                {
                    updatingPdf=true;
                    try
                    {
                        foreach (var field in new[]{"Color","RasterQuality","Quality","Paper","Orientation","HidePlanes","HideScope","HideCrop","HideTags","Thin","Blue","Mask"})
                        {
                            var value=typeof(TDProfile).GetField(field).GetValue(profile);
                            var combo=options[field] as ComboBox;
                            if (combo!=null) combo.SelectedItem=value;
                            else ((CheckBox)options[field]).IsChecked=(bool)value;
                        }
                        FillPdfValues(profile);
                    }
                    finally { updatingPdf=false; }
                }
                UpdatePdf();
            };
            UpdatePdf();
        }

        FrameworkElement PdfOutputBar()
        {
            // Both tabs edit the same paper and orientation choices.
            var size=Combo(data.Papers,150);
            var direction=Combo(orientation.Items.Cast<string>(),130);
            foreach (var pair in new[]{new[]{size,paper},new[]{direction,orientation}})
            {
                pair[0].SetBinding(ComboBox.SelectedIndexProperty,new Binding("SelectedIndex"){Source=pair[1],Mode=BindingMode.TwoWay});
                pair[0].SetBinding(IsEnabledProperty,new Binding("IsEnabled"){Source=pair[1]});
                pair[1].SelectionChanged+=delegate { Preview(); };
            }
            return pdfOutput=Line(Field("PDF paper size",size),Field("Orientation",direction),
                ActionButton("PDF settings",()=>{ pages.SelectedIndex=1; FocusFormat("PDF"); }));
        }

        string PdfRule()
        {
            if (separate.IsChecked==true) return "";
            if (together.IsChecked==true) return "One file";
            return groupField.SelectedIndex==0 ? "Set" : (string)groupField.SelectedItem;
        }

        void UpdatePdf()
        {
            if (loading || updatingPdf || printer==null || groupField==null) return;
            bool native=Equals(printer.SelectedItem,TDSheetPdf.Native);
            bool locked=native && preset.SelectedIndex>0;
            bool manual=!native && assistant.IsChecked==true;
            setupRow.Visibility=native && data.PdfSetups.Count>0 ? Visibility.Visible : Visibility.Collapsed;
            assistant.Visibility=!native && data.Pdf24Printer ? Visibility.Visible : Visibility.Collapsed;
            printerNote.Text=native ? (locked?"Using the project's saved settings.":data.Pdf24Installed||data.Pdf24Printer ? "" : "Install PDF24 Creator to use PDF24.") :
                manual ? "Finish saving in PDF24. Use separate files for mixed paper sizes." : "Automatic output with PDF24 Creator.";
            printerNote.Visibility=printerNote.Text=="" ? Visibility.Collapsed : Visibility.Visible;
            placementBox.IsEnabled=zoomBox.IsEnabled=linesBox.IsEnabled=appearanceBox.IsEnabled=pdfOptions.IsEnabled=!locked;
            separate.IsEnabled=together.IsEnabled=grouped.IsEnabled=paper.IsEnabled=!locked;
            orientation.IsEnabled=!locked && !Equals(paper.SelectedItem,"Default");
            margin.IsEnabled=offset.IsChecked==true;
            offsetX.IsEnabled=offsetY.IsEnabled=margin.IsEnabled && margin.SelectedIndex==1;
            zoomValue.IsEnabled=zoom.IsChecked==true;
            dpiRow.Visibility=manual ? Visibility.Collapsed : Visibility.Visible;
            options["Blue"].IsEnabled=Equals(((ComboBox)options["Color"]).SelectedItem,"Color");
            groupRow.IsEnabled=!locked && grouped.IsChecked==true;
            descending.IsEnabled=sortField.SelectedIndex>0;
            fileTools.IsEnabled=separate.IsChecked!=true;
            if (!fileTools.IsEnabled) fileOptions.Visibility=orderOptions.Visibility=Visibility.Collapsed;
            var rows=data.Rows.Where(x=>x.Included).ToList();
            string rule=PdfRule();
            string by=sub!=null && sub.SelectedIndex>0 ? (string)sub.SelectedItem : "";
            int count=rule.Length==0 ? rows.Count : rows.SelectMany(r=>TDPlan.GroupValues(r,rule),(r,key)=>new { r.Project, Folder=by=="" ? "" : r.Get(by), Key=key }).Distinct().Count();
            pdfCount.Text=count+" PDF"+(count==1?"":"s")+"   /   "+rows.Count+" selected";
            pdfCount.Margin=new Thickness(0,0,0,7);
        }

        static double Millimeters(TextBox field)
        {
            double number;
            const NumberStyles style=NumberStyles.AllowDecimalPoint|NumberStyles.AllowLeadingSign;
            if (!Double.TryParse(field.Text.Trim().Replace(',','.'),style,CultureInfo.InvariantCulture,out number) ||
                Double.IsInfinity(number) || Double.IsNaN(number)) throw new ArgumentException("Enter numeric offsets in millimeters.");
            return number;
        }

        void ReadPdf(TDProfile p)
        {
            p.PdfPrinter=(string)printer.SelectedItem;
            p.Blue=p.Blue && p.Color=="Color";
            p.PdfAssistant=p.PdfPrinter==TDSheetPdf.Pdf24 && assistant.IsChecked==true;
            p.PdfSetup=preset.SelectedIndex>0 ? (string)preset.SelectedItem : "";
            p.PdfOffset=offset.IsChecked==true;
            p.PdfCombine=PdfRule();
            p.PdfBundle=pdfFileName.Text;
            p.PdfOrder=sortField.SelectedIndex>0 ? (string)sortField.SelectedItem : "";
            p.PdfDescending=descending.IsChecked==true;
            p.Raster=raster.IsChecked==true;
            bool selected=p.Formats.Contains("PDF");
            if (selected && p.PdfPrinter==TDSheetPdf.Pdf24 && !(p.PdfAssistant?data.Pdf24Printer:data.Pdf24Installed))
                throw new ArgumentException("PDF24 is unavailable. Choose Revit Native or install PDF24 Creator.");
            if (selected && p.PdfCombine!="" && String.IsNullOrWhiteSpace(p.PdfBundle))
                throw new ArgumentException("Enter a combined PDF name.");
            if (p.PdfOffset && margin.SelectedIndex==1)
            {
                try { p.PdfX=Millimeters(offsetX); p.PdfY=Millimeters(offsetY); }
                catch (ArgumentException) { if (selected) throw; }
            }
            int percent;
            if (!Int32.TryParse(zoomValue.Text,out percent) || percent<1 || percent>1000)
            {
                if (selected && zoom.IsChecked==true) throw new ArgumentException("Enter a zoom percentage from 1 to 1000.");
                percent=100;
            }
            p.Scale=zoom.IsChecked==true ? percent.ToString() : "Fit";
        }

        void FillPdfValues(TDProfile p)
        {
            (p.PdfOffset?offset:centered).IsChecked=true;
            margin.SelectedIndex=p.PdfX==0 && p.PdfY==0 ? 0 : 1;
            offsetX.Text=p.PdfX.ToString("0.###"); offsetY.Text=p.PdfY.ToString("0.###");
            (p.Scale=="Fit"?fit:zoom).IsChecked=true;
            zoomValue.Text=p.Scale=="Fit" ? "100" : p.Scale;
            (p.Raster?raster:vector).IsChecked=true;
            string rule=p.PdfCombine??p.Combine??"";
            (rule=="" ? separate : rule=="One file" ? together : grouped).IsChecked=true;
            groupField.SelectedIndex=Math.Max(0,groupField.Items.IndexOf(rule));
        }

        void LoadPdf(TDProfile p)
        {
            printer.SelectedIndex=Math.Max(0,printer.Items.IndexOf(p.PdfPrinter));
            if (!printer.Items.Contains(p.PdfPrinter)) printer.SelectedItem=TDSheetPdf.Native;
            if (p.PdfPrinter==TDSheetPdf.Pdf24 && !(p.PdfAssistant ? data.Pdf24Printer : data.Pdf24Installed))
                printer.SelectedItem=TDSheetPdf.Native;
            assistant.IsChecked=data.Pdf24Printer && (p.PdfAssistant || !data.Pdf24Installed);
            preset.SelectedIndex=Math.Max(0,preset.Items.IndexOf(p.PdfSetup));
            FillPdfValues(p);
            pdfFileName.Text=p.PdfBundle??p.Bundle;
            sortField.SelectedIndex=Math.Max(0,sortField.Items.IndexOf(p.PdfOrder));
            descending.IsChecked=p.PdfDescending;
        }
    }
}
