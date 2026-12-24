using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using BimTd.Revit;

partial class TDSheetTests
{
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
        Check(TagLabelCheck.Classify("\u200b \r\n")=="Blank text" && TagLabelCheck.Classify("??")=="Question mark","Empty text");
        Check(TagLabelCheck.Classify("Brick - ?")=="Incomplete label" && TagLabelCheck.Classify("Panel\n\nTile")=="Incomplete label","Missing label");
        Check(TagLabelCheck.Classify("<varies>")=="Varies" && TagLabelCheck.Classify("Wall: <VARIES>")=="Varies","Varies text");
        var good=new List<string>{"Brick"};
        Check(TagLabelCheck.MaterialIssue("",good,1,false,false,false,false)==null,"Displayed text takes precedence over blank TagText");
        Check(TagLabelCheck.MaterialIssue("",good,2,false,false,false,false).Contains("incomplete"),"Missing material label");
        Check(TagLabelCheck.MaterialIssue("",good,1,false,false,false,true).StartsWith("Varies"),"Different materials");
        Check(TagLabelCheck.MaterialIssue("?",null,0,false,true,false,false).Contains("outside"),"Misplaced leader");
        Check(TagLabelCheck.MaterialIssue("?",null,0,false,false,true,false).Contains("No material"),"Missing material");
        Check(TagLabelCheck.MaterialIssue("",null,0,true,false,false,false).Contains("host"),"Missing host");
        Check(TagLabelCheck.MaterialIssue("",null,0,false,false,false,false).Contains("verify"),"Unconfirmed label");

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
        CheckSetActions(dir,images);
        Console.WriteLine("PASS Tags Check annotation crop edges and margins, labels, material hosts, leaders, varies, sheet selection, resizing, saved sets and renumbering.");
    }
}