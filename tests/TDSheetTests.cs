using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BimTd.Revit;

class TDSheetTests
{
    static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }
    static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T) yield return (T)child;
            foreach (var item in Descendants<T>(child)) yield return item;
        }
    }

    static void Layout(Window window)
    {
        window.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(delegate { }));
        window.UpdateLayout();
    }

    static void ResizeHeader(Window window, DataGrid grid, DataGridColumn column)
    {
        foreach (var delta in new[] { -900d, 85d })
        {
            var header = Descendants<DataGridColumnHeader>(grid).Single(h => h.Column == column);
            var grip = (Thumb)header.Template.FindName("PART_RightHeaderGripper", header);
            grip.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            grip.RaiseEvent(new DragDeltaEventArgs(delta, 0) { RoutedEvent = Thumb.DragDeltaEvent });
            grip.RaiseEvent(new DragCompletedEventArgs(delta, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            Layout(window);
            var viewer = Descendants<ScrollViewer>(grid).First();
            var last = Descendants<DataGridColumnHeader>(grid).Single(h => h.Column == grid.Columns.Last(c => c.Visibility == Visibility.Visible));
            Check(last.TranslatePoint(new Point(), grid).X + last.ActualWidth >= viewer.ViewportWidth - 1, "Trailing space.");
        }
    }

    static void Capture(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        var image = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        var capture = new DrawingVisual();
        using (var context = capture.RenderOpen())
        {
            var bounds = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
            context.DrawRectangle(window.Background, null, bounds);
            context.DrawRectangle(new VisualBrush(content), null, bounds);
        }
        image.Render(capture);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using (var stream = File.Create(path)) encoder.Save(stream);
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            var source=new TDData();
            source.Papers.AddRange(new[]{"Default","ISO_A1"});
            source.Quality.Add("300");
            source.Projects.Add("Studio");
            for(int i=1;i<=256;i++)
            {
                var row=new TDItem { Id="sheet"+i, Sheet=true, Included=i<=4 };
                row.Fields["Project"]="Studio";
                row.Fields["Number"]="A-"+(100+i);
                row.Fields["Name"]=new[]{"Ground floor plan","First floor plan","Roof plan","North elevation","South elevation","Building section","Stair details","Wall details"}[(i-1)%8];
                row.Fields["Revision"]=i%3==0?"B":"A";
                row.Fields["Size"]="841 x 594 mm";
                source.Rows.Add(row);
            }
            string dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var p=new TDProfile { Folder=dir, Pattern="test", Split=false, Formats=new[]{"PDF","DWG"} };
            string config=Path.Combine(dir,"settings.json");
            p.Save(config);
            p=TDProfile.Read(config);
            File.WriteAllText(Path.Combine(dir,"test.pdf"),"existing");
            var jobs=TDPlan.Create(source.Rows,p);
            Check(jobs.Count==8 && jobs[0].Target=="test (2).pdf","Collision");
            p.Skip=true; p.Combine="Revision";
            Check(TDPlan.Create(source.Rows,p).Count==6,"Grouping");
            Check(TDPlan.Clean("../A:9")==".._A_9" && TDPlan.Clean("CON")=="_CON","Invalid names");
            foreach(var r in source.Rows) r.Included=true;
            p.Combine="";
            Check(TDPlan.Create(source.Rows,p).Count==512,"Unlimited jobs");
            foreach(var r in source.Rows.Skip(4)) r.Included=false;
            foreach (string viewKind in new[]{"ThreeD","FloorPlan"})
            {
                var view=new TDItem { Id=viewKind };
                view.Fields["Type"]=viewKind;
                view.Fields["Name"]=viewKind+" QA view";
                source.Rows.Add(view);
            }
            var w=new TDSheetWindow(source) { WindowStartupLocation=WindowStartupLocation.Manual,Left=-10000,Top=-10000 };
            int exports=0;
            source.Run=(j,o)=>exports++;
            try
            {
                w.Show(); Layout(w);
                var grid=Descendants<DataGrid>(w).First();
                Check(grid.Items.Count==256,"Row count");
                if (args.Length>1) Capture(w,args[1]);
                ResizeHeader(w,grid,grid.Columns[2]);
                var checks=Descendants<SheetSelectionUi.RowCheckBox>(grid).Take(3).ToArray();
                grid.SelectedItems.Add(source.Rows[0]); grid.SelectedItems.Add(source.Rows[1]);
                typeof(SheetSelectionUi.RowCheckBox).GetMethod("OnToggle",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).Invoke(checks[0],null);
                Check(!source.Rows[0].Included && !source.Rows[1].Included,"Batch toggle");
                Descendants<RadioButton>(w).Single(r=>Equals(r.Content,"Views")).IsChecked=true;
                Layout(w);
                var viewType=Descendants<ComboBox>(w).Single(c=>c.Items.Contains("All view types"));
                viewType.SelectedItem="ThreeD";
                Layout(w);
                Check(grid.Items.Count==1 && ((TDItem)grid.Items[0]).Kind=="ThreeD","Filter by type");
                var header=Descendants<DataGridColumnHeader>(grid).First(h=>h.Column==grid.Columns[1]);
                header.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,
                    System.Windows.Input.MouseButton.Right){RoutedEvent=UIElement.PreviewMouseRightButtonUpEvent});
                Layout(w);
                Descendants<RadioButton>(w).Single(r=>Equals(r.Content,"Sheets")).IsChecked=true;
                var tabs=Descendants<TabControl>(w).First();
                tabs.SelectedIndex=1; Layout(w); tabs.SelectedIndex=2; Layout(w);
                grid=Descendants<DataGrid>(w).First();
                Check(grid.Items.Count==2,"Create preview");
                ResizeHeader(w,grid,grid.Columns[1]);
                Descendants<CheckBox>(w).Single(b=>Equals(b.Content,"Open folder after export")).IsChecked=false;
                Descendants<Button>(w).Single(b=>Equals(b.Content,"Create")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(exports==2,"Create jobs");
            }
            finally { w.Close(); }
            Console.WriteLine("PASS TDSheet grouping, duplicates, profile, 512 outputs, header resizing, toggle and Create.");
            return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
