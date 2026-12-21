using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;

namespace BimTd.Revit
{
    public sealed class TDProfile
    {
        public string Pattern = "{Number} - {Name}", Folder = "", Subfolder = "", Bundle = "{Project} - {Date}";
        public string[] Formats = { "PDF" }, Columns = new string[0], Selection = new string[0];
        public string Paper = "Default", Orientation = "Landscape", Color = "Color", Scale = "100", Quality = "300";
        public string PdfPrinter="Revit Native", PdfSetup="", PdfCombine, PdfBundle, PdfOrder="";
        public bool PdfAssistant, PdfOffset, PdfDescending, Mask;
        public double PdfX, PdfY;
        public string Dwg = "Default", Dgn = "Default", Ifc = "Default", Combine = "", Pixels = "2400";
        public bool Split = true, Skip, Raster, HideCrop = true, HideScope = true, HidePlanes = true, HideTags, Thin, Blue;
        public bool Xrefs, Links, Properties = true, Shared = true, Open = true;
        public string RasterQuality="High", ImageAxis="Horizontal", ImageDpi="150", Jpeg="Lossless", Boundary="0";
        public bool Quantities, SplitWalls, Textures, Areas, ProjectXml;
        public string[] Overrides = new string[0];

        internal static TDProfile Read(string path)
        {
            using (var input = File.OpenRead(path))
            {
                var p = (TDProfile)new DataContractJsonSerializer(typeof(TDProfile)).ReadObject(input);
                if (p == null || p.Formats == null || p.Pattern == null || p.Columns == null || p.Selection == null ||
                    p.Overrides == null || p.Overrides.Length % 2 != 0 || p.Subfolder == null || p.Bundle == null)
                    throw new InvalidDataException("Choose a TDSheet profile.");
                // Older profiles shared a single combine rule across PDF, DWF and HTML.
                if (String.IsNullOrEmpty(p.PdfPrinter)) p.PdfPrinter="Revit Native";
                return p;
            }
        }

        internal void Save(string path)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var file = File.Create(temp)) new DataContractJsonSerializer(typeof(TDProfile)).WriteObject(file, this);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
    }

    internal sealed class TDItem : INotifyPropertyChanged
    {
        internal readonly Dictionary<string,string> Fields = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal readonly List<string> Sets = new List<string>();
        internal Func<string,string> Lookup;
        internal Action Changed;
        internal string Id, Override;
        internal bool Sheet, ThreeD, Open, Active, Linked;
        public string Project { get { return Get("Project"); } }
        public string Name { get { return Get("Name"); } }
        public string Number { get { return Get("Number"); } }
        public string Revision { get { return Get("Revision"); } }
        public string Size { get { return Get("Size"); } }
        public string Kind { get { return Get("Type"); } }
        public string this[string key] { get { return Get(key); } }
        public string Get(string key)
        {
            string value;
            if (!Fields.TryGetValue(key, out value))
                Fields[key] = value = Lookup == null ? "" : Lookup(key) ?? "";
            return value;
        }
        bool included;
        public bool Included
        {
            get { return included; }
            set { if (included != value) { included = value; Notify("Included"); if (Changed != null) Changed(); } }
        }
        internal string Suggested;
        public string FileName
        {
            get { return String.IsNullOrWhiteSpace(Override) ? Suggested : Override; }
            set { Override = value; Notify("FileName"); }
        }
        public event PropertyChangedEventHandler PropertyChanged;
        internal void Notify(string key) { if (PropertyChanged != null) PropertyChanged(this,new PropertyChangedEventArgs(key)); }
    }

    internal sealed class TDJob : INotifyPropertyChanged
    {
        internal List<TDItem> Items;
        public string Format { get; set; }
        public string Source { get { return Items[0].Project; } }
        public int Count { get { return Items.Count; } }
        public string Description
        {
            get
            {
                var first=Items[0];
                var label=first.Number.Length>0 ? first.Number+" - "+first.Name : first.Name;
                return Count==1 ? label : label+" + "+(Count-1);
            }
        }
        public string Target { get; set; }
        public string Status { get; set; }
        public event PropertyChangedEventHandler PropertyChanged;
        internal void Report(string status)
        {
            Status = status;
            if (PropertyChanged != null) PropertyChanged(this,new PropertyChangedEventArgs("Status"));
        }
    }

    internal static class TDPlan
    {
        internal static readonly string[] Formats = { "PDF","DWG","DXF","DGN","DWF","DWFx","NWC","IFC","PNG","JPG","TIFF","BMP","TGA","HTML","XML" };
        static readonly char[] invalid=Path.GetInvalidFileNameChars();
        static readonly Regex token = new Regex(@"\{([^{}]+)\}");
        static readonly Regex device = new Regex(@"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\.|$)", RegexOptions.IgnoreCase);
        internal static string Clean(string text)
        {
            string s = String.Concat((text ?? "").Select(c => invalid.Contains(c) ? '_' : c)).Trim().TrimEnd(' ','.');
            if (device.IsMatch(s)) s = "_" + s;
            if (s.Length > 135) s = s.Substring(0,135).TrimEnd(' ','.');
            return s;
        }
        internal static string Expand(string pattern, TDItem item)
        {
            if (pattern == "{Number} - {Name}" && item.Number.Length == 0) return item.Name;
            return token.Replace(pattern, m => item.Get(m.Groups[1].Value)).Trim();
        }
        // A sheet in two Revit sets contributes one page to each set's PDF.
        internal static IEnumerable<string> GroupValues(TDItem row,string rule)
        {
            if (rule=="One file") return new[]{""};
            if (rule=="Set") return row.Sets.Distinct().DefaultIfEmpty("Ungrouped");
            string value=row.Get(rule);
            return new[]{String.IsNullOrWhiteSpace(value) ? "Ungrouped" : value};
        }

        internal static List<TDJob> Create(IEnumerable<TDItem> selection, TDProfile p)
        {
            var result = new List<TDJob>();
            var suffixes=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var rows = selection.Where(r=>r.Included).ToList();
            foreach (var format in p.Formats.Distinct())
            {
                if (!Formats.Contains(format)) throw new InvalidDataException("Unknown format.");
                bool pdf=format=="PDF";
                string rule=pdf ? p.PdfCombine??p.Combine : p.Combine;
                bool merge = (pdf || format == "DWF" || format == "DWFx" || format == "HTML") && !String.IsNullOrEmpty(rule);
                IEnumerable<TDItem> ordered=rows;
                if (pdf && merge && !String.IsNullOrEmpty(p.PdfOrder))
                    ordered=p.PdfDescending ? rows.OrderByDescending(r=>r.Get(p.PdfOrder),StringComparer.CurrentCultureIgnoreCase) :
                        rows.OrderBy(r=>r.Get(p.PdfOrder),StringComparer.CurrentCultureIgnoreCase);
                var groups = ordered.SelectMany(r=>!merge ? new[]{r.Id} : pdf ? GroupValues(r,rule) :
                    new[]{rule=="One file" ? "" : r.Get(rule)},(r,key)=>new { Row=r, Key=key })
                    .GroupBy(x=>new { x.Row.Project, Folder=p.Subfolder.Length==0 ? "" : x.Row.Get(p.Subfolder), x.Key },x=>x.Row);
                foreach (var g in groups)
                {
                    var item = g.First();
                    var name = Clean(merge ? Expand(pdf ? p.PdfBundle??p.Bundle : p.Bundle,item) + (g.Key.Key == "" ? "" : " - " + g.Key.Key) :
                        String.IsNullOrWhiteSpace(item.Override) ? Expand(p.Pattern,item) : item.Override);
                    var dir = p.Split ? format : "";
                    if (p.Subfolder.Length != 0)
                        dir = Path.Combine(dir,Clean(g.Key.Folder));
                    if (name.Length == 0) throw new InvalidDataException("Empty file name for " + item.Name + ". Edit Custom file name or the naming rule.");
                    var ext = "." + format.ToLowerInvariant();
                    string target = Path.Combine(dir,name + ext);
                    bool exists = File.Exists(Path.Combine(p.Folder,target));
                    string key=target;
                    int copy;
                    if (!suffixes.TryGetValue(key,out copy)) copy=1;
                    while (used.Contains(target) || (exists && !p.Skip))
                    {
                        target = Path.Combine(dir,name + " (" + (++copy) + ")" + ext);
                        exists = File.Exists(Path.Combine(p.Folder,target));
                    }
                    suffixes[key]=copy;
                    used.Add(target);
                    string state = exists ? "Skipped (exists)" : "Ready";
                    if ((format == "IFC" || format == "NWC") && !item.ThreeD) state = "Requires a 3D view";
                    if ((format == "IFC" || format.StartsWith("DWF")) && item.Linked) state = "Open the linked project to export " + format;
                    if (pdf && p.PdfPrinter=="PDF24" && p.PdfAssistant && item.Linked) state="Open the linked project to print.";
                    result.Add(new TDJob { Items = g.ToList(), Format = format, Target = target, Status = state });
                }
            }
            return result;
        }
    }
}
