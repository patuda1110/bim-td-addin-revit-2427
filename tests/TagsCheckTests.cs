using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using BimTd.Revit;

partial class TDSheetTests
{
    static void CheckTagNavigation()
    {
        AnnotationScanScope? requested=null;
        var window=new EmptyTagsWindow(scope=>requested=scope,(row,sheet)=>{},row=>{},action=>{})
            {WindowStartupLocation=WindowStartupLocation.Manual,Left=-10000,Top=-10000,ShowActivated=false};
        try
        {
            window.Show(); Layout(window);
            var picker=Named<ComboBox>(window,"Scan scope");
            var scan=Named<Button>(window,"Scan");
            Func<bool> warning=()=>Descendants<TextBlock>(window).Any(t=>t.IsVisible && t.Text=="Loading the entire project may take a while.");
            Check(!requested.HasValue && warning() && scan.IsEnabled,"Warn about Entire Project without starting a scan");
            scan.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(requested==AnnotationScanScope.EntireProject,"Default scan is Entire Project");
            picker.SelectedIndex=(int)AnnotationScanScope.CurrentView; Layout(window);
            Check(!warning(),"No project warning for Current View");
            picker.SelectedIndex=(int)AnnotationScanScope.EntireProject; Layout(window);
            Check(warning() && scan.IsEnabled,"Return to Entire Project restores the warning");
            window.SetError("Test error");
            Check(warning(),"Scope tip remains alongside scan errors");
            picker.SelectedIndex=(int)AnnotationScanScope.CurrentSheet; Layout(window);
            Check(!warning(),"No warning for a single sheet");
            window.SetSheetCount(1); Layout(window);
            Check(!warning() && scan.IsEnabled,"No warning for a sheet set");

            // Supply a result without constructing Revit model elements in a standalone WPF test.
            var rowData=(EmptyTagFinding)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(EmptyTagFinding));
            rowData.SetSheets(new EmptyTagSheet[0]);
            window.ShowResults(new EmptyTagScan(new[]{rowData},0)); Layout(window);
            var grid=Descendants<DataGrid>(window).Single();
            grid.SelectedItem=rowData;
            grid.CurrentCell=new DataGridCellInfo(rowData,grid.Columns[0]); Layout(window);
            Action<UIElement> release=target=>target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
                {RoutedEvent=Mouse.MouseUpEvent,Handled=true});
            foreach (var caption in new[]{"Go to View","Go to Sheet"})
            {
                var button=Descendants<Button>(window).Single(b=>Equals(b.Content,caption));
                window.SetBusy(true);
                release(Descendants<TextBlock>(button).First());
                window.SetBusy(false); Layout(window);
                var cell=RevitTableLayout.FindCell(grid.Columns[0].GetCellContent(rowData));
                Check(window.SelectedFinding==rowData && grid.CurrentCell.IsValid && cell.IsSelected,caption+" retains selection");
                var brush=cell.Background as System.Windows.Media.SolidColorBrush;
                Check(brush!=null && brush.Color==System.Windows.Media.Color.FromRgb(222,239,252),caption+" keeps the blue highlight");
            }
            release(grid);
            Check(window.SelectedFinding==null && !grid.CurrentCell.IsValid,"Blank space clears the selection");
        }
        finally { window.Close(); }
    }

    static void CheckSetActions(string dir,string images)
    {
        var path=Path.Combine(dir,"saved-sets.json");
        var project=new Dictionary<string,string[]>();
        Func<TagSheetRow[]> sheets=()=>Enumerable.Range(1,4).Select(i=>new TagSheetRow{
            Id="q"+i, Number="A-10"+i, Name=new[]{"Site plan","Ground floor plan","First floor plan","Roof plan"}[i-1],
            Included=i==1 || i==3
        }).ToArray();
        foreach (bool shared in new[]{false,true})
        {
            var save=new TagSheetPicker(sheets(),project,new TagSheetSetStore(path),TagSetAction.Save,
                (key,ids)=>project.Add(key,ids)){WindowStartupLocation=WindowStartupLocation.Manual,Left=-10000,Top=-10000};
            Exception failure=null;
            save.ContentRendered+=delegate
            {
                try
                {
                    var button=Descendants<Button>(save).Single(b=>Equals(b.Content,"Save Set"));
                    Check(!button.IsEnabled,"Empty set name");
                    Descendants<TextBox>(save).First(b=>b.IsVisible).Text="QA 01";
                    Named<ComboBox>(save,"Save location").SelectedIndex=shared ? 1 : 0;
                    save.UpdateLayout();
                    if(shared && images!=null) Capture(save,Path.Combine(images,"tags-save-set.png"));
                    Check(button.IsEnabled,"Set name and checked sheets");
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(save.DialogResult==true,"Save and return to Tags Check");
                }
                catch(Exception ex){failure=ex;save.Close();}
            };
            Check(save.ShowDialog()==true && failure==null,"Save dialog "+failure);
            Check(save.SavedAs==(shared?"Revit / ":"My sets / ")+"QA 01","Correct storage target");
            Check(project.Count==(shared?1:0),"Only write to project when requested");
        }
        var fresh=sheets();
        foreach (var s in fresh) s.Included=false;
        fresh[2].Number="A-201";
        project["Other"]=new[]{"q4"};
        var reload=new TagSheetPicker(fresh,project,new TagSheetSetStore(path),TagSetAction.Load)
            {WindowStartupLocation=WindowStartupLocation.Manual,Left=-10000,Top=-10000};
        try
        {
            reload.Show();Layout(reload);
            var sets=Descendants<ComboBox>(reload).Single(b=>b.IsVisible);
            Check(sets.Items.Count==3 && reload.SelectedIds.SequenceEqual(new[]{"q1","q3"}),"Reopen personal set after renumber");
            sets.SelectedItem="Revit / Other";
            Check(reload.SelectedIds.SequenceEqual(new[]{"q4"}),"Preview another Revit set");
            sets.SelectedItem="Revit / QA 01";
            Check(reload.SelectedIds.SequenceEqual(new[]{"q1","q3"}),"Preview saved project set");
        }
        finally {reload.Close();}
        var empty=new TagSheetPicker(sheets(),new Dictionary<string,string[]>(),
            new TagSheetSetStore(Path.Combine(dir,"none.json")),TagSetAction.Load)
            {WindowStartupLocation=WindowStartupLocation.Manual,Left=-10000,Top=-10000};
        try
        {
            empty.Show();Layout(empty);
            Check(!Descendants<Button>(empty).Single(b=>Equals(b.Content,"Use Sheets")).IsEnabled &&
                Descendants<TextBlock>(empty).Any(t=>t.Text.StartsWith("No saved sets")),"No stale selection without sets");
        }
        finally {empty.Close();}
    }

    static void CheckTags(string dir,string images)
    {
        Check(TagLabelCheck.Classify("A-123")==null && TagLabelCheck.Classify("Wall inside")==null,"Valid text");
        foreach (var text in new[]{"\u200b \r\n","?","??","？","Brick - ?","Material: ?","IWV\n?\n150"})
            Check(TagLabelCheck.Classify(text)=="Blank","Empty value or question mark");
        Check(TagLabelCheck.Classify("Panel\n\nTile")=="Incomplete label","Missing label");
        Check(TagLabelCheck.Classify("<varies>")=="Varies" && TagLabelCheck.Classify("Wall: <VARIES>")=="Varies","Varies text");
        Check(TagLabelCheck.Classify("Color varies")==null,"Ordinary description is not the varies marker");
        Check(TagLabelCheck.MaterialIssue("",new List<string>{"Material:","WOOD VENEER","IWV","150"},false,false,false,false)==null,"Prefix and label in separate text nodes");
        Check(TagLabelCheck.MaterialIssue("",new List<string>{"WOOD VENEER","Code:"},false,false,false,false)=="Incomplete label","Missing final value");
        var full=new List<string>{"WOOD VENEER","IWV","150"};
        Check(TagLabelCheck.MaterialIssue("",full,false,false,false,false)==null,"Complete material tag with three labels");
        Check(TagLabelCheck.MaterialIssue("?",full,false,false,false,true)==null,"Matching displayed values despite different host materials");
        Check(TagLabelCheck.MaterialIssue("",new List<string>{"STONE FLOOR","STN"},false,false,false,false)==null,"Rendered fragment count is not a required label count");
        Check(TagLabelCheck.MaterialIssue("",new List<string>{"WOOD VENEER","","150"},false,false,false,false)=="Blank","Blank middle label");
        Check(TagLabelCheck.MaterialIssue("",new List<string>{"WOOD VENEER","IWV","?"},false,false,false,true)=="Blank","Missing label takes precedence over differing materials");
        Check(TagLabelCheck.MaterialIssue("",new List<string>{"<varies>","<varies>","<varies>"},false,false,false,true)=="Varies - different","Multiple material tag references");
        Check(TagLabelCheck.MaterialIssue("<varies><varies>",null,false,false,false,true)=="Varies - different","Raw varies fallback");
        Check(TagLabelCheck.MaterialIssue("",new List<string>{"A","<VARIES>","150"},false,false,false,false)=="Varies","Single-host varies is not a material difference");
        Check(TagLabelCheck.MaterialIssue("?",null,false,false,true,false)=="Blank","No material value");
        Check(TagLabelCheck.MaterialIssue("",null,true,false,false,false).Contains("host"),"Missing host");
        Check(TagLabelCheck.MaterialIssue("",null,false,true,false,false).Contains("outside"),"Misplaced leader");
        Check(TagLabelCheck.MaterialIssue("",null,false,false,false,false)==null,"Unrendered text alone is not proof of a missing material value");

        var rows=Enumerable.Range(1,102).Select(i=>new TagSheetRow{
            Id="s"+i, Number="A-"+(100+i), Name=i==102 ? new string('X',46) : i<5 ? new[]{"Site plan","Ground floor plan","First floor plan","Roof plan"}[i-1] : "Section "+i
        }).ToArray();
        var store=new TagSheetSetStore(Path.Combine(dir,"sets.json"));
        var native=new Dictionary<string,string[]>{{"For review",new[]{"s1","s3","missing"}}};
        var picker=new TagSheetPicker(rows,native,store,TagSetAction.Choose,(key,ids)=>native.Add(key,ids)){WindowStartupLocation=WindowStartupLocation.Manual,Left=-10000,Top=-10000};
        try
        {
            picker.Show(); Layout(picker);
            var grid=Descendants<DataGrid>(picker).First();
            Action<string> click=label=>{
                var b=Descendants<Button>(picker).Single(i=>Equals(i.Content,label));
                Check(b.IsEnabled,label+" enabled");
                b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Layout(picker);
            };
            var boxes=Descendants<TextBox>(picker).Where(i=>i.IsVisible).ToArray();
            click("Load Set");
            Check(picker.SelectedIds.SequenceEqual(new[]{"s1","s3"}),"Revit set, missing sheet ignored");
            if (images!=null) {
                rows[1].Included=true; Layout(picker);
                Check(Descendants<TextBlock>(picker).Any(t=>t.Text=="3 of 102 sheets selected"),"Updated summary");
                Capture(picker,Path.Combine(images,"tags-sheet-set.png"));
                rows[1].Included=false; Layout(picker);
            }
            boxes[0].Text="Đợt 1";click("Save Set");
            Check(store.Load()["Đợt 1"].SequenceEqual(new[]{"s1","s3"}),"Save by UniqueId");
            click("Clear"); Check(picker.SelectedIds.Length==0,"Clear");
            rows[0].Number="Renumbered"; click("Load Set");
            Check(picker.SelectedIds.SequenceEqual(new[]{"s1","s3"}),"Load after renumber");
            grid.SelectedItems.Add(rows[0]);grid.SelectedItems.Add(rows[2]);
            var check=Descendants<SheetSelectionUi.RowCheckBox>(grid).First(c=>c.DataContext==rows[0]);
            typeof(SheetSelectionUi.RowCheckBox).GetMethod("OnToggle",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(check,null);
            Check(picker.SelectedIds.Length==0,"Batch uncheck");
            boxes[1].Text="Roof plan";Layout(picker);click("Select all");
            Check(picker.SelectedIds.SequenceEqual(new[]{"s4"}),"Select visible only");
            ResizeHeader(picker,grid,grid.Columns[1]);
            boxes[1].Text="no hits";Layout(picker);
            Check(grid.Items.Count==0,"No match");
            ResizeHeader(picker,grid,grid.Columns[1]); boxes[1].Clear();
            picker.Width=555;Layout(picker);ResizeHeader(picker,grid,grid.Columns[1]);
        }
        finally {picker.Close();}
        var annotation = new Rect(new Point(-3,-2), new Point(9,8));
        Check(TagAnnotationCrop.Position(annotation,new Point(8.5,1))=="Inside", "Inside annotation margin");
        Check(TagAnnotationCrop.Position(annotation,new Point(9,6))=="Inside", "On annotation edge");
        Check(TagAnnotationCrop.Position(annotation,new Point(-3,-2))=="Inside", "On annotation corner");
        foreach (var head in new[]{new Point(-4,2),new Point(10,1),new Point(0,-3),new Point(0,9)})
            Check(TagAnnotationCrop.Position(annotation,head)=="Outside", "Outside annotation crop");
        Check(TagAnnotationCrop.Position(Rect.Empty,new Point())=="Unknown", "Missing annotation boundary");
        CheckTagNavigation();
        CheckSetActions(dir,images);
        Console.WriteLine("PASS Tags Check scan defaults, project warning, navigation selection, annotation crop edges and margins, labels, material hosts, leaders, varies, sheet selection, resizing, saved sets and renumbering.");
    }
}