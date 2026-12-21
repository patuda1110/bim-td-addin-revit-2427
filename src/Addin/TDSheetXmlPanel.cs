using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Xml;

namespace BimTd.Revit
{
    internal sealed partial class TDSheetWindow
    {
        readonly StackPanel xmlRows=new StackPanel();
        void XmlSettings()
        {
            var panel=new Grid();
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(304) });
            panel.ColumnDefinitions.Add(new ColumnDefinition());
            var rootTag=Input("View",148);
            options["XmlRoot"]=rootTag;
            var mode=Setting("Output","XmlMode","Document|Fragment");
            var custom=Flag("XmlCustom","Choose elements");
            var general=PdfBox("XML output",mode,SettingField("Root name",rootTag),Flag("ProjectXml","Include project information"),custom,
                Hint("By default all view or sheet parameters are written. A fragment omits the root and XML declaration."));
            var fields=Combo(new[]{"Custom text"}.Concat(data.Keys.OrderBy(x=>x)),166);
            var add=ActionButton("Add element",()=>AddXmlRow(fields.SelectedIndex==0?"":fields.Text,null,""));
            var layout=PdfBox("Elements",Line(Field("Parameter",fields),add),Hint("Edit the tag or add text such as Issue {Date}. Use the arrows to change the order."),xmlRows);
            layout.SetBinding(IsEnabledProperty,new System.Windows.Data.Binding("IsChecked"){Source=custom});
            ((ComboBox)options["XmlMode"]).SelectionChanged+=delegate {rootTag.IsEnabled=ValueOf(options["XmlMode"])=="Document";};
            general.Margin=new Thickness(0,0,10,0);
            general.VerticalAlignment=layout.VerticalAlignment=VerticalAlignment.Top;
            Place(panel,general,0,0); Place(panel,layout,1,0);
            formatSections.Add(panel,new[]{"XML"});
            settingsBody.Children.Add(panel);
        }
        void AddXmlRow(string source,string name,string literal)
        {
            var tag=Input(name??(source.Length==0?"Text":XmlConvert.EncodeLocalName(source.Replace(" ",""))),130);
            var content=Input(source.Length==0?literal:source,164);
            content.IsReadOnly=source.Length!=0;
            content.ToolTip=source.Length==0?"Custom text":"Source parameter";
            tag.ToolTip="XML element name";
            var row=Line(tag,content);
            row.Tag=source;
            Action<int> move=by=>{
                int target=xmlRows.Children.IndexOf(row)+by;
                if(target<0 || target>=xmlRows.Children.Count)return;
                xmlRows.Children.Remove(row);
                xmlRows.Children.Insert(target,row);
            };
            Add(row,IconButton("Move up","M0,8 L6,2 L12,8",()=>move(-1)),IconButton("Move down","M0,2 L6,8 L12,2",()=>move(1)),
                IconButton("Remove element","M0,3 H14 M5,0 H9 M2,3 L3,15 H11 L12,3 M5,6 V12 M9,6 V12",()=>xmlRows.Children.Remove(row)));
            xmlRows.Children.Add(row);
        }
        void AdvancedSettings(TDProfile p)
        {
            p.IfcOptions=IfcValues();
            p.Ifc=p.IfcOptions.Get("IFCVersion");
            p.Quantities=p.IfcOptions.Has("ExportBaseQuantities");
            p.SplitWalls=p.IfcOptions.Has("SplitWallsAndColumns");
            p.Boundary=p.IfcOptions.Get("SpaceBoundaries");
            p.XmlFields=xmlRows.Children.Cast<WrapPanel>().SelectMany(r=>new[]{(string)r.Tag,
                ((TextBox)r.Children[0]).Text.Trim(),(string)r.Tag=="" ? ((TextBox)r.Children[1]).Text : ""}).ToArray();
            if(p.Formats.Contains("XML"))
            {
                if(p.XmlMode=="Document") XmlConvert.VerifyNCName(p.XmlRoot);
                if(p.XmlCustom)
                {
                    if(p.XmlFields.Length==0)throw new ArgumentException("Choose a parameter and add an XML element.");
                    for(int i=1;i<p.XmlFields.Length;i+=3)XmlConvert.VerifyNCName(p.XmlFields[i]);
                }
            }
            if(p.Formats.Count(TDPlan.IsImage)>1) p.ImageShaded=p.ImageLine="Same";
            if(p.Formats.Any(k=>TDPlan.IsImage(k)||k=="HTML"))
            {
                int n;
                if(p.ImageScale=="Fit" && (!Int32.TryParse(p.Pixels,out n) || n<1 || n>15000))
                    throw new ArgumentException("Enter a size between 1 and 15000 pixels.");
                if(p.ImageScale=="Zoom" && (!Int32.TryParse(p.ImageZoom,out n) || n<1 || n>1000))
                    throw new ArgumentException("Enter an image zoom between 1 and 1000%.");
            }
        }
        void RestoreAdvanced(TDProfile p)
        {
            ifcSetup.SelectedIndex=0;
            var options=p.IfcOptions??new TDIfcConfig();
            if(options.Get("IFCVersion")=="")
            {
                options.Values["IFCVersion"]=p.Ifc;
                options.Values["SpaceBoundaries"]=p.Boundary;
                options.Values["ExportBaseQuantities"]=p.Quantities.ToString();
                options.Values["SplitWallsAndColumns"]=p.SplitWalls.ToString();
            }
            LoadIfc(options);
            xmlRows.Children.Clear();
            for(int i=0;i<p.XmlFields.Length;i+=3) AddXmlRow(p.XmlFields[i],p.XmlFields[i+1],p.XmlFields[i+2]);
        }
    }
}
