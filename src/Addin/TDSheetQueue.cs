using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace BimTd.Revit
{
    internal static class TDReport
    {
        internal static void Auto(List<TDJob> jobs,TDProfile profile)
        {
            bool html=profile.AutoReport=="HTML report";
            if(!html && profile.AutoReport!="CSV report") return;
            string name=TDExportLabels.Name + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+(html?".html":".csv");
            string file=Path.Combine(profile.Folder,name);
            if (File.Exists(file)) throw new IOException("Report already exists.");
            Write(jobs,file,html,profile.Columns);
        }
        internal static void Write(List<TDJob> jobs,string path,bool html,string[] parameters)
        {
            using (var file=new StreamWriter(path,false,new System.Text.UTF8Encoding(true)))
            {
                if(html)file.WriteLine("<!doctype html><meta charset=utf-8><title>" + TDExportLabels.Name + "</title><style>body{font:14px Segoe UI,sans-serif}table{border-collapse:collapse}td{padding:6px;border:1px solid #ddd}tr:first-child{background:#ffe4d2;font-weight:bold}</style><h1>" + TDExportLabels.Name + "</h1><table>");
                Action<string[]> line=values=>{
                    if(html)file.WriteLine("<tr>"+String.Concat(values.Select(s=>"<td>"+System.Net.WebUtility.HtmlEncode(s)+"</td>"))+"</tr>");
                    else file.WriteLine(String.Join(",",values.Select(s=>"\""+("=+-@\t\r".Contains(s.TrimStart().FirstOrDefault())?"'":"")+s.Replace("\"","\"\"")+"\"")));
                };
                line(new[]{"Format","Source","Number","Name","Pages","Size","Orientation","Output","Status"}.Concat(parameters).ToArray());
                foreach(var j in jobs)line(new[]{j.Format,j.Source,j.Number,j.Name,j.Count.ToString(),j.Size,j.Orientation,j.Target,j.Status}
                    .Concat(parameters.Select(key=>String.Join(" / ",j.Items.Select(r=>r.Get(key)).Distinct()))).ToArray());
                if(html)file.WriteLine("</table>");
            }
        }
    }

    internal sealed partial class TDSheetWindow
    {
        readonly Dictionary<string,string[]> paperRules=new Dictionary<string,string[]>();
        readonly CheckBox showExcluded=Check("Show excluded items");
        FrameworkElement paperTools;
        DataGridColumn sizeColumn,directionColumn,numberColumn;
        static bool Excluded(TDJob job)
        {
            return job.Status.StartsWith("Requires ") || job.Status.StartsWith("Open the linked") || job.Status.StartsWith("Skipped");
        }
        void QueueColumns()
        {
            output.Columns.Add(numberColumn=Column("Number","Number",111));
            output.Columns.Add(Column("Sheet / View","Name",200));
            output.Columns.Add(Column("Format","Format",90));
            output.Columns.Add(sizeColumn=Column("Size","Size",94));
            output.Columns.Add(directionColumn=Column("Orientation","Orientation",104));
            output.Columns.Add(Column("Output file","Target",260));
            output.Columns.Add(Column("Progress","Status",174));
            var header=new FrameworkElementFactory(typeof(TextBlock));
            header.SetBinding(TextBlock.TextProperty,new Binding("Name"));
            header.SetValue(TextBlock.BackgroundProperty,Surface);
            header.SetValue(TextBlock.FontWeightProperty,FontWeights.SemiBold);
            header.SetValue(TextBlock.PaddingProperty,new Thickness(8,4,0,4));
            output.GroupStyle.Add(new GroupStyle { HeaderTemplate=new DataTemplate { VisualTree=header } });
            VirtualizingPanel.SetIsVirtualizingWhenGrouping(output,true);
        }
        void UpdateQueueTools()
        {
            var all=jobs??new List<TDJob>();
            bool printable=all.Any(j=>j.Printable);
            sizeColumn.Visibility=directionColumn.Visibility=printable ? Visibility.Visible:Visibility.Collapsed;
            numberColumn.Visibility=all.Any(j=>j.Number.Length>0)?Visibility.Visible:Visibility.Collapsed;
            paperTools.Visibility=printable && all.Any(j=>CanSetPaper(j)) ? Visibility.Visible:Visibility.Collapsed;
        }
        bool CanSetPaper(TDJob j)
        {
            return j.Printable && !Excluded(j) && (j.Format!="PDF" || preset.SelectedIndex<=0);
        }
        void SetPaper(string size,string direction,bool clear)
        {
            var selected=output.SelectedItems.Cast<TDJob>().Where(CanSetPaper).ToList();
            var selectedKeys=new HashSet<string>(selected.Select(j=>j.Key));
            if(selected.Count==0) { note.Text="Select PDF, DWF or DWFx rows without a locked setup.";return; }
            if(!clear && direction!="Auto" && size=="Default") { note.Text="Select a fixed paper size for a specific orientation."; return; }
            foreach(var job in selected)
            {
                if(clear)paperRules.Remove(job.Key);
                else paperRules[job.Key]=new[]{size,direction};
            }
            Preview();
            foreach(var job in output.Items.Cast<TDJob>().Where(j=>selectedKeys.Contains(j.Key)).ToList())
                output.SelectedItems.Add(job);
        }
        FrameworkElement PaperTools()
        {
            var size=Combo(data.Papers,126);
            var direction=Combo(new[]{"Auto","Portrait","Landscape"},114);
            if(size.Items.Contains("Default"))size.SelectedItem="Default";
            var button=ActionButton("Apply to selection",()=>SetPaper((string)size.SelectedItem,(string)direction.SelectedItem,false));
            var reset=ActionButton("Reset selection",()=>SetPaper(null,null,true));
            var tools=Line(Field("Set paper size",size),Field("Set orientation",direction),button,reset);
            tools.MaxWidth=562;
            button.IsEnabled=reset.IsEnabled=false;
            output.SelectionChanged+=delegate
            {
                var selected=output.SelectedItems.Cast<TDJob>().Where(CanSetPaper).ToList();
                var first=selected.FirstOrDefault();
                button.IsEnabled=first!=null;
                reset.IsEnabled=selected.Any(j=>paperRules.ContainsKey(j.Key));
                if(first!=null){size.SelectedItem=first.Paper;direction.SelectedItem=first.Direction;}
            };
            paperTools=Details("Set paper size and orientation",tools);
            paperTools.Margin=new Thickness(0,1,0,4);
            return paperTools;
        }
    }
}
