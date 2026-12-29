using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Autodesk.Windows;
using Autodesk.Private.Windows;
using BimTd.Revit;
class RibbonAlignmentTests
{
    public sealed class Tab {public string Title{get;set;}public System.Collections.IList Panels{get;set;}}
    public sealed class Panel {public Source Source{get;set;}}
    public sealed class Source {public string Title{get;set;}public object[] Items{get;set;}}
    public sealed class Root : StackPanel {public Tab[] Tabs{get;set;}}
    public sealed class Setting {public VerticalAlignment Alignment{get{return VerticalAlignment.Top;}}}
    static Panel Make(params object[] items){return new Panel{Source=new Source{Items=items}};}
    static RibbonButton Button(){return new RibbonButton{Id=Guid.NewGuid().ToString("N"),Size=RibbonItemSize.Large,ShowText=true,Orientation=Orientation.Vertical,IsVisible=true};}
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    [STAThread]static void Main()
    {
        AppDomain.CurrentDomain.AssemblyResolve+=(sender,e)=>{var path=System.IO.Path.Combine(@"D:\REVIT 2023\Revit 2023",new AssemblyName(e.Name).Name+".dll");return System.IO.File.Exists(path)?Assembly.LoadFrom(path):null;};
        Run();
    }
    static void Run()
    {
        var middle = Button(); var bottom = Button(); var rowItems = new RibbonRowPanel().Items;
        rowItems.Add(Button()); rowItems.Add(new RibbonRowBreak()); rowItems.Add(middle); rowItems.Add(new RibbonRowBreak()); rowItems.Add(bottom);
        RibbonColumnAlignment.SwapRows((System.Collections.IList)rowItems);
        Check(ReferenceEquals(rowItems[2],bottom)&&ReferenceEquals(rowItems[4],middle)&&rowItems[1] is RibbonRowBreak&&rowItems[3] is RibbonRowBreak,"Reload moves above Information without changing button identity");
        RibbonColumnAlignment.SwapRows((System.Collections.IList)rowItems);
        Check(ReferenceEquals(rowItems[2],middle)&&ReferenceEquals(rowItems[4],bottom),"row order restores on engine stop");
        var mcpPanel=Make(Button());mcpPanel.Source.Title="About";
        var selectionPanel=Make(Button());selectionPanel.Source.Title="Selection";
        var unrelatedPanel=Make(Button());unrelatedPanel.Source.Title="Other";
        var panels=new List<object>{mcpPanel,unrelatedPanel,selectionPanel};
        var panelRoot=new Root{Tabs=new[]{new Tab{Title="bimTD",Panels=panels}}};
        using(var alignment=new RibbonColumnAlignment())
        {
            alignment.Apply(panelRoot);
            Check(ReferenceEquals(panels[0],selectionPanel)&&ReferenceEquals(panels[1],mcpPanel)&&ReferenceEquals(panels[2],unrelatedPanel),"Selection panel moves immediately before About using the same objects");
            alignment.Apply(panelRoot);
            Check(panels.Count==3&&ReferenceEquals(panels[0],selectionPanel),"panel ordering is idempotent");
        }
        Check(ReferenceEquals(panels[0],mcpPanel)&&ReferenceEquals(panels[1],unrelatedPanel)&&ReferenceEquals(panels[2],selectionPanel),"panel order restores on engine shutdown");
        var clash=Button();clash.Id="CustomCtrl_%CustomCtrl_%bimTD%Detection%BimTd.ModelClash";clash.ShowText=false;clash.Orientation=Orientation.Horizontal;
        var tags=Button();tags.Id="CustomCtrl_%CustomCtrl_%bimTD%Detection%BimTd.EmptyTags";tags.ShowText=false;tags.Orientation=Orientation.Horizontal;
        var detectionPanel=Make(clash,tags);detectionPanel.Source.Title="Detection";
        panels.Add(detectionPanel);
        using(var alignment=new RibbonColumnAlignment())
        {
            alignment.Apply(panelRoot);
            Check(ReferenceEquals(panels[0],selectionPanel)&&ReferenceEquals(panels[1],detectionPanel)
                && ReferenceEquals(panels[2],mcpPanel)&&ReferenceEquals(panels[3],unrelatedPanel),
                "Detection appears immediately to the right of Selection and before About");
            Check(clash.ShowText&&tags.ShowText&&clash.Orientation==Orientation.Vertical&&tags.Orientation==Orientation.Vertical,
                "Detection captions appear below their icons");
            alignment.Apply(panelRoot);
            Check(panels.Count==4&&ReferenceEquals(panels[1],detectionPanel),"Detection ordering is idempotent");
        }
        Check(ReferenceEquals(panels[0],mcpPanel)&&ReferenceEquals(panels[1],unrelatedPanel)&&ReferenceEquals(panels[2],selectionPanel)
            &&ReferenceEquals(panels[3],detectionPanel)&&!clash.ShowText&&!tags.ShowText,"Detection order and captions restore on engine shutdown");
        var familyPanel = Make(Button(), Button());
        familyPanel.Source.Title = "Family";
        panels.Clear();
        panels.AddRange(new object[] { selectionPanel, detectionPanel, mcpPanel, familyPanel, unrelatedPanel });
        using (var alignment = new RibbonColumnAlignment())
        {
            alignment.Apply(panelRoot);
            Check(ReferenceEquals(panels[0], familyPanel) && ReferenceEquals(panels[1], selectionPanel)
                && ReferenceEquals(panels[2], detectionPanel) && ReferenceEquals(panels[3], mcpPanel)
                && ReferenceEquals(panels[4], unrelatedPanel), "Family moves immediately to the left of Selection");
            alignment.Apply(panelRoot);
            Check(panels.Count == 5 && ReferenceEquals(panels[0], familyPanel), "Family panel ordering is idempotent");
        }
        Check(ReferenceEquals(panels[0], selectionPanel) && ReferenceEquals(panels[3], familyPanel),
            "Family panel order restores on engine shutdown");
        var annotationPanel = Make(Button(), Button());
        annotationPanel.Source.Title = "Annotation";
        panels.Clear();
        panels.AddRange(new object[] { familyPanel, selectionPanel, detectionPanel, mcpPanel, annotationPanel });
        using (var alignment = new RibbonColumnAlignment())
        {
            alignment.Apply(panelRoot);
            Check(ReferenceEquals(panels[0], annotationPanel) && ReferenceEquals(panels[1], familyPanel)
                && ReferenceEquals(panels[2], selectionPanel) && ReferenceEquals(panels[3], detectionPanel)
                && ReferenceEquals(panels[4], mcpPanel), "Annotation moves to the far left and preserves the other panels");
            alignment.Apply(panelRoot);
            Check(panels.Count == 5 && ReferenceEquals(panels[0], annotationPanel), "Annotation ordering is idempotent");
        }
        Check(ReferenceEquals(panels[0], familyPanel) && ReferenceEquals(panels[4], annotationPanel),
            "Annotation panel order restores on engine shutdown");
        var exporter = Button();
        exporter.Id = "CustomCtrl_%CustomCtrl_%bimTD%Sheet%BimTd.TDSheet";
        exporter.Text = "TD\nExporter";
        exporter.ShowText = false;
        exporter.Orientation = Orientation.Horizontal;
        var sheetPanel = Make(Button(), Button(), Button(), exporter);
        sheetPanel.Source.Title = "Sheet";
        panels.Add(sheetPanel);
        using (var alignment = new RibbonColumnAlignment())
        {
            alignment.Apply(panelRoot);
            Check(ReferenceEquals(panels[0], sheetPanel) && ReferenceEquals(panels[1], annotationPanel)
                && ReferenceEquals(panels[2], familyPanel) && ReferenceEquals(panels[3], selectionPanel)
                && ReferenceEquals(panels[4], detectionPanel) && ReferenceEquals(panels[5], mcpPanel),
                "Sheet is the leftmost panel and Annotation follows it");
            alignment.Apply(panelRoot);
            Check(panels.Count == 6 && ReferenceEquals(panels[0], sheetPanel) && ReferenceEquals(panels[1], annotationPanel),
                "Sheet and Annotation retain their positions when reapplied");
            Check(exporter.ShowText && exporter.Orientation == Orientation.Vertical && exporter.Text == "TD\nExporter",
                "TD Exporter keeps its two-line caption below the icon after reapplying the ribbon");
        }
        Check(ReferenceEquals(panels[0], familyPanel) && ReferenceEquals(panels[4], annotationPanel)
            && ReferenceEquals(panels[5], sheetPanel), "Sheet and Annotation positions restore on engine shutdown");
        var info=Button();var other=Button();var stacked1=Button();var stacked2=Button();
        var selection=Button();selection.Id="CustomCtrl_%CustomCtrl_%bimTD%Selection%BimTd.SelectElements";
        var patterns=Button();patterns.Id="CustomCtrl_%CustomCtrl_%bimTD%Selection%BimTd.PatternDefinitions";
        var control=new RibbonItemControl{Content=info};var binding=new Binding("Alignment"){Source=new Setting()};
        BindingOperations.SetBinding(control,Control.VerticalContentAlignmentProperty,binding);
        var root=new Root{Tabs=new[]{new Tab{Title="bimTD",Panels=new object[]{Make(info),Make(stacked1,stacked2),Make(selection,patterns)}},new Tab{Title="Other",Panels=new object[]{Make(other)}}}};
        root.Children.Add(control);
        using(var alignment=new RibbonColumnAlignment())
        {
            alignment.Apply(root);
            Check(!info.ShowText&&info.Orientation==Orientation.Horizontal,"single large icon removes reserved caption");
            Check(control.VerticalContentAlignment==VerticalAlignment.Center&&control.HorizontalContentAlignment==HorizontalAlignment.Center&&control.VerticalAlignment==VerticalAlignment.Stretch,"real AdWindows control centers content in stretched column");
            Check(other.ShowText&&other.Orientation==Orientation.Vertical,"other tabs unchanged");
            Check(stacked1.ShowText&&stacked2.ShowText,"multi-button columns unchanged");
            Check(selection.ShowText&&patterns.ShowText&&selection.Orientation==Orientation.Vertical&&patterns.Orientation==Orientation.Vertical,"Elements and Pattern captions appear below their icons");
        }
        Check(info.ShowText&&info.Orientation==Orientation.Vertical,"data properties restored on engine stop");
        Check(selection.ShowText&&patterns.ShowText&&selection.Orientation==Orientation.Vertical&&patterns.Orientation==Orientation.Vertical,"adjacent selection button properties restore on engine stop");
        Check(BindingOperations.GetBindingBase(control,Control.VerticalContentAlignmentProperty)==binding,"original WPF binding restored");

        var oldLoaderButton = Button();
        var otherButton = Button();
        var oldLoaderRoot = new Root { Tabs = new[] {
            new Tab { Title = "BIM TD", Panels = new object[] { Make(oldLoaderButton) } },
            new Tab { Title = "Other", Panels = new object[] { Make(otherButton) } }
        }};
        using (var alignment = new RibbonColumnAlignment("BIM TD"))
        {
            alignment.Apply(oldLoaderRoot);
            Check(!oldLoaderButton.ShowText && otherButton.ShowText, "an engine update reuses the old loader tab");
        }

        var sheetModel = new RibbonPanel { Source = new RibbonPanelSource { Title = "Sheet" } };
        var fastSheets = Button(); fastSheets.Id = "BimTd.CreateSheets";
        var fastViews = Button(); fastViews.Id = "BimTd.CreateViewsFromSheets";
        var modifySheets = Button(); modifySheets.Id = "BimTd.ModifySheets";
        var sheetButtons = sheetModel.Source.Items;
        sheetButtons.Add(fastSheets);
        sheetButtons.Add(fastViews);
        sheetButtons.Add(modifySheets);
        var annotationModel = new RibbonPanel { Source = new RibbonPanelSource { Title = "Annotation" } };
        var emptyTags = Button(); emptyTags.Id = "CustomCtrl_%CustomCtrl_%bimTD%Annotation%BimTd.EmptyTags";
        var autoTag = Button(); autoTag.Id = "CustomCtrl_%CustomCtrl_%bimTD%Annotation%BimTd.AutoTagElevation";
        var overlaps = Button(); overlaps.Id = "CustomCtrl_%CustomCtrl_%bimTD%Annotation%BimTd.AnnotationOverlaps";
        var annotationButtons = annotationModel.Source.Items;
        annotationButtons.Add(emptyTags);
        annotationButtons.Add(autoTag);
        annotationButtons.Add(overlaps);
        var unrelatedModel = new RibbonPanel { Source = new RibbonPanelSource { Title = "Other" } };
        var sheetControl = new RibbonPanelControl { Panel = sheetModel, Margin = new Thickness(2, 1, 3, 1) };
        var annotationControl = new RibbonPanelControl { Panel = annotationModel };
        var unrelatedControl = new RibbonPanelControl { Panel = unrelatedModel };
        var spacingRoot = new Root { Tabs = new[] {
            new Tab { Title = "bimTD", Panels = new List<object> { sheetModel, annotationModel } },
            new Tab { Title = "Other", Panels = new List<object> { unrelatedModel } }
        }};
        spacingRoot.Children.Add(sheetControl);
        spacingRoot.Children.Add(annotationControl);
        spacingRoot.Children.Add(unrelatedControl);
        using (var alignment = new RibbonColumnAlignment())
        {
            alignment.Apply(spacingRoot);
            Check(ReferenceEquals(annotationButtons[0], emptyTags) && ReferenceEquals(annotationButtons[1], overlaps)
                && ReferenceEquals(annotationButtons[2], autoTag), "Annotation overlaps follows Tags Check using the same button objects");
            alignment.Apply(spacingRoot);
            Check(sheetButtons.Count == 3 && ReferenceEquals(sheetButtons[0], modifySheets)
                && ReferenceEquals(sheetButtons[1], fastSheets) && ReferenceEquals(sheetButtons[2], fastViews),
                "Modify Sheets stays immediately left of Fast Sheets after repeated layout");
            Check(annotationButtons.Count == 3 && ReferenceEquals(annotationButtons[1], overlaps), "Annotation buttons keep their order when reapplied");
            Check(sheetControl.Margin == new Thickness(2, 1, 7, 1)
                && annotationControl.Margin == new Thickness(4, 0, 0, 0), "native panels add one eight-DIP gap, preserving the outside margins");
            Check(unrelatedControl.Margin == new Thickness(0), "native panels in other tabs receive no added spacing");
        }
        Check(sheetControl.Margin == new Thickness(2, 1, 3, 1) && annotationControl.Margin == new Thickness(0),
            "native panel spacing restores on engine shutdown");
        Check(ReferenceEquals(annotationButtons[1], autoTag) && ReferenceEquals(annotationButtons[2], overlaps),
            "Annotation button order restores on engine shutdown");
    }
}
