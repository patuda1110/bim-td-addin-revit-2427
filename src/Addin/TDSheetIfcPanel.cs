using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace BimTd.Revit
{
    internal sealed partial class TDSheetWindow
    {
        readonly Dictionary<string,Control> ifcInputs=new Dictionary<string,Control>();
        readonly Dictionary<string,string> ifcDefaults=new Dictionary<string,string>();
        ComboBox ifcSetup;
        static readonly string[] levels={"0.25","0.5","0.75","1"};
        static readonly string[] boundaries={"0","1","2"};

        static string ValueOf(Control c)
        {
            if(c is TextBox) return ((TextBox)c).Text;
            if(c is CheckBox) return (((CheckBox)c).IsChecked==true).ToString();
            var combo=(ComboBox)c;
            return combo.IsEditable ? combo.Text : (string)combo.SelectedItem;
        }
        static void ShowValue(Control c,string value)
        {
            if(c is TextBox) ((TextBox)c).Text=value??"";
            else if(c is CheckBox) ((CheckBox)c).IsChecked=value==Boolean.TrueString;
            else
            {
                var combo=(ComboBox)c;
                if(combo.IsEditable) combo.Text=value;
                else combo.SelectedIndex=Math.Max(0,combo.Items.IndexOf(value));
            }
        }
        Control IfcInput(string field,Control c)
        {
            ifcInputs[field]=c;
            ifcDefaults[field]=ValueOf(c);
            return c;
        }
        CheckBox IfcFlag(string field,string label,bool value=false)
        {
            return (CheckBox)IfcInput(field,Check(label,value));
        }
        FrameworkElement IfcChoice(string field,string title,IEnumerable<string> list,string initial)
        {
            var c=Combo(list.Distinct(),178);
            if(c.Items.Contains(initial))c.SelectedItem=initial;
            return SettingField(title,IfcInput(field,c));
        }
        static FrameworkElement PathField(TextBox value,string filter)
        {
            var button=ActionButton("Browse...",delegate {
                var dialog=new OpenFileDialog { Filter=filter };
                if(dialog.ShowDialog(Window.GetWindow(value))==true) value.Text=dialog.FileName;
            });
            var panel=new DockPanel { Margin=new Thickness(0,3,0,7) };
            button.Margin=new Thickness(6,0,0,0);
            DockIn(panel,button,Dock.Right);
            value.Width=Double.NaN;
            panel.Children.Add(value);
            return panel;
        }
        FrameworkElement IfcPath(string field,string name)
        {
            var flag=IfcFlag(field,name);
            var file=PathField((TextBox)IfcInput(field+"FileName",Input("",160)),"IFC text files|*.txt");
            file.SetBinding(IsEnabledProperty,new System.Windows.Data.Binding("IsChecked"){Source=flag});
            return new StackPanel { Children={flag,file}, Margin=new Thickness(0,3,0,0) };
        }
        FrameworkElement IfcDetail(string title,string prefix,params string[] pairs)
        {
            var body=new StackPanel();
            for(int i=0;i<pairs.Length;i+=2)
                body.Children.Add(SettingField(pairs[i],IfcInput(prefix+"."+pairs[i+1],Input("",175))));
            return Details(title,body);
        }
        TDIfcConfig IfcValues()
        {
            var config=new TDIfcConfig();
            foreach(var pair in ifcInputs) config.Values[pair.Key]=ValueOf(pair.Value);
            if(!data.IfcMaterials)config.Values.Remove("ExportMaterialPsets");
            if(!data.IfcGrids)config.Values.Remove("ExportCeilingGrids");
            if(!data.CanExportIfcLinks)config.Values["LinkedFiles"]="Do not export";
            config.Values["SpaceBoundaries"]=boundaries[((ComboBox)ifcInputs["SpaceBoundaries"]).SelectedIndex];
            config.Values["TessellationLevelOfDetail"]=levels[((ComboBox)ifcInputs["TessellationLevelOfDetail"]).SelectedIndex];
            if (!config.Has("ExportSchedulesAsPsets")) config.Values["ExportSpecificSchedules"]="False";
            if (!config.Has("VisibleElementsOfCurrentView")) config.Values["ExportRoomsInView"]="False";
            return config;
        }
        void LoadIfc(TDIfcConfig config)
        {
            foreach(var pair in ifcInputs)
            {
                string key=pair.Key;
                var value=config.Get(key,ifcDefaults[key]);
                if (key=="SpaceBoundaries") ((ComboBox)pair.Value).SelectedIndex=Math.Max(0,Array.IndexOf(boundaries,value));
                else if(key=="TessellationLevelOfDetail")
                {
                    double n;
                    if (!Double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out n)) n=0.5;
                    ((ComboBox)pair.Value).SelectedIndex=Math.Max(0,Math.Min(3,(int)Math.Round(n*4)-1));
                }
                else ShowValue(pair.Value,value);
            }
        }
        void ImportIfc()
        {
            var openFile=new OpenFileDialog { Filter=TDExportLabels.Name + " or Autodesk IFC settings|*.json" };
            if(openFile.ShowDialog(this)!=true) return;
            using(var stream=File.OpenRead(openFile.FileName))
            {
                var cfg=(TDIfcConfig)new DataContractJsonSerializer(typeof(TDIfcConfig)).ReadObject(stream);
                if(cfg==null || cfg.Get("IFCVersion")=="")cfg=TDSheetIfc.FromJson(File.ReadAllText(openFile.FileName));
                ifcSetup.SelectedIndex=0;
                LoadIfc(cfg);
            }
        }
        void ExportIfc()
        {
            var save=new SaveFileDialog { Filter=TDExportLabels.Name + " or Autodesk IFC settings|*.json",FileName=TDExportLabels.Name + "-IFC.json" };
            if(save.ShowDialog(this)==true)
                using(var stream=File.Create(save.FileName)) new DataContractJsonSerializer(typeof(TDIfcConfig)).WriteObject(stream,IfcValues());
        }
        void IfcSettings()
        {
            StackPanel a,b,c;
            FormatColumns("IFC",out a,out b,out c);
            ifcSetup=Combo(new[]{"In-session"}.Concat(data.IfcSetups.Keys.OrderBy(v=>v)),180);
            a.Children.Add(PdfBox("Setup",SettingField("Current setup",ifcSetup)));
            var versions=data.IfcVersions.Count>0 ? data.IfcVersions.ToArray() : new[]{"Default","IFC2x3CV2","IFC4","IFC4RV"};
            var visible=IfcFlag("VisibleElementsOfCurrentView","Only elements visible in view",true);
            var rooms=IfcFlag("ExportRoomsInView","Export rooms in 3D view");
            rooms.SetBinding(IsEnabledProperty,new System.Windows.Data.Binding("IsChecked"){Source=visible});
            var phase=IfcChoice("Phase","Phase",new[]{"Default phase"}.Concat(data.Phases),"Default phase");
            visible.Checked+=delegate { phase.IsEnabled=false; };
            visible.Unchecked+=delegate { phase.IsEnabled=true; };
            phase.IsEnabled=false;
            phase.ToolTip="When exporting visible elements the view controls the phase.";
            a.Children.Add(PdfBox("General",
                IfcChoice("IFCVersion","IFC version",versions,"IFC2x3CV2"),
                IfcChoice("IFCFileType","File type",new[]{"Ifc","IfcXML","IfcZIP","IfcXMLZIP"},"Ifc"),phase,
                IfcChoice("SpaceBoundaries","Boundaries",new[]{"None","1st level","2nd level"},"None"),
                IfcChoice("SitePlacement","Project origin",new[]{"Shared","Site","Project","Internal","ProjectInTN","InternalInTN"},"Shared"),
                IfcFlag("SplitWallsAndColumns","Split walls and columns by level"),IfcFlag("IncludeSteelElements","Include steel elements",true),
                IfcDetail("File header information","Header","Description","FileDescription","Author","AuthorName",
                    "Email","AuthorEmail","Organization","Organization","Authorization","Authorization"),
                IfcDetail("Project address","ProjectAddress","Address","AddressLine1","Address 2","AddressLine2","City","TownOrCity",
                    "Region","RegionOrState","Postcode","PostalCode","Country","Country")));
            var linked=IfcChoice("LinkedFiles","Linked files",new[]{"Do not export","Separate files"},"Do not export");
            linked.IsEnabled=data.CanExportIfcLinks;
            linked.ToolTip=linked.IsEnabled ? "Export all loaded links separately." : "Requires loaded links and a compatible Autodesk IFC exporter.";
            var grids=IfcFlag("ExportCeilingGrids","Export ceiling grids");
            var materials=IfcFlag("ExportMaterialPsets","Export material property sets");
            grids.IsEnabled=data.IfcGrids; materials.IsEnabled=data.IfcMaterials;
            foreach (var flag in new[]{grids,materials})
                if (!flag.IsEnabled)
                {
                    ToolTipService.SetShowOnDisabled(flag,true);
                    flag.ToolTip="Unavailable in the installed Autodesk IFC exporter.";
                }
            a.Children.Add(PdfBox("Additional contents",linked,IfcFlag("Export2DElements","Export 2D plan view elements"),
                grids,visible,rooms));
            b.Children.Add(PdfBox("Level of detail",IfcChoice("TessellationLevelOfDetail","Detail level",new[]{"Extra low","Low","Medium","High"},"Low")));
            var schedules=IfcFlag("ExportSchedulesAsPsets","Export schedules as property sets");
            var specific=IfcFlag("ExportSpecificSchedules","Only schedules with IFC, Pset or Common");
            specific.SetBinding(IsEnabledProperty,new System.Windows.Data.Binding("IsChecked"){Source=schedules});
            b.Children.Add(PdfBox("Property sets",IfcFlag("ExportInternalRevitPropertySets","Export Revit property sets"),
                IfcFlag("ExportIFCCommonPropertySets","Export IFC common property sets",true),
                IfcFlag("ExportBaseQuantities","Export base quantities"),materials,schedules,specific,
                IfcPath("ExportUserDefinedPsets","User-defined property sets"),
                IfcPath("ExportUserDefinedParameterMapping","Parameter mapping table"),
                IfcDetail("Classification settings","ClassificationSettings","Name","ClassificationName","Edition","ClassificationEdition",
                    "Source","ClassificationSource","Location","ClassificationLocation","Field","ClassificationFieldName")));
            c.Children.Add(PdfBox("Advanced",
                IfcFlag("ExportPartsAsBuildingElements","Export parts as building elements"),
                IfcFlag("ExportSolidModelRep","Allow mixed solid models"),
                IfcFlag("UseActiveViewGeometry","Use view geometry"),
                IfcFlag("UseFamilyAndTypeNameForReference","Use family and type name for reference"),
                IfcFlag("Use2DRoomBoundaryForVolume","Use 2D room boundaries for volume"),
                IfcFlag("IncludeSiteElevation","Include site elevation in local origin"),
                IfcFlag("StoreIFCGUID","Store IFC GUIDs after export"),
                IfcFlag("ExportBoundingBox","Export bounding box"),
                IfcFlag("UseOnlyTriangulation","Keep tessellation as triangulation"),
                IfcFlag("UseTypeNameOnlyForIfcType","Use type name only for IFC type"),
                IfcFlag("UseVisibleRevitNameAsEntityName","Use visible Revit name as IFC entity name")));
            c.Children.Add(PdfBox(TDExportLabels.Name + " IFC settings",Line(ActionButton("Import...",ImportIfc),ActionButton("Export...",ExportIfc))));
            ifcSetup.SelectionChanged+=delegate
            {
                if (!loading) LoadIfc(ifcSetup.SelectedIndex<=0 ? new TDIfcConfig() : data.IfcSetups[(string)ifcSetup.SelectedItem]);
            };
        }
    }
}
