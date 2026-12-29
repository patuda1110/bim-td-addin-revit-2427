using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;

namespace BimTd.Revit
{
    internal static class TDExportLabels
    {
#if TDSHEET_STANDALONE
        internal const string Name = "TDSheet";
#else
        internal const string Name = "TD Exporter";
#endif
        internal static readonly string Ribbon = Name.Replace(' ', '\n');
    }

    public sealed class TDProfile
    {
        public string Prefix="", Suffix="";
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

        public string CadVersion="Default", CadUnit="Default", CadSolid="Polymesh", CadLine="ModelSpace", CadColors="IndexColors", Seed="";
        public bool CadOverride, CadShared, CadPlanes=true, CadScope=true, CadTags=true, CadCoincident, CadAreas, DgnRefs;
        public string DwfQuality="Default", DwfImage="Lossless", DwfPaper="Default", DwfOrientation="Auto";
        public bool DwfProperties=true, NwcIds=true, NwcLevels=true, NwcRooms, NwcRoomData=true, NwcLights, NwcCad=true,
            NwcMaterials=true, NwcUrls=true, NwcParts, NwcModel;
        public string NwcParameters="All", NwcFactor="1", ImageScale="Fit", ImageZoom="100", ImageShaded="Same", ImageLine="Same";
        public string XmlMode="Document", XmlRoot="View", AutoReport="No report";
        public string[] XmlFields=new string[0], PaperRules=new string[0], Weekdays=new string[0];
        public TDIfcConfig IfcOptions=new TDIfcConfig();
        public bool XmlCustom;

        internal TDProfile ForJob(TDJob job)
        {
            if (!job.Printable) return this;
            var copy=(TDProfile)MemberwiseClone();
            if (job.Format=="PDF") { copy.Paper=job.Paper; copy.Orientation=job.Direction; }
            else { copy.DwfPaper=job.Paper; copy.DwfOrientation=job.Direction; }
            return copy;
        }

        internal static TDProfile Read(string path)
        {
            using (var input = File.OpenRead(path))
            {
                var p = (TDProfile)new DataContractJsonSerializer(typeof(TDProfile)).ReadObject(input);
                if (p == null || p.Formats == null || p.Pattern == null || p.Columns == null || p.Selection == null ||
                    p.Overrides == null || p.Overrides.Length % 2 != 0 || p.Subfolder == null || p.Bundle == null)
                    throw new InvalidDataException("Choose a " + TDExportLabels.Name + " profile.");
                // Older profiles shared a single combine rule across PDF, DWF and HTML.
                if (String.IsNullOrEmpty(p.PdfPrinter)) p.PdfPrinter="Revit Native";
                p.IfcOptions=p.IfcOptions??new TDIfcConfig();
                p.XmlFields=p.XmlFields??new string[0];
                p.Weekdays=p.Weekdays??new string[0];
                p.PaperRules=p.PaperRules??new string[0];
                if (p.PaperRules.Length%3!=0 || p.XmlFields.Length%3!=0) throw new InvalidDataException("Invalid " + TDExportLabels.Name + " field list.");
                if (p.NwcFactor==null) { p.NwcFactor="1"; p.NwcCad=p.NwcIds=p.NwcLevels=p.NwcRoomData=p.NwcMaterials=p.NwcUrls=true; p.DwfProperties=p.Properties; }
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
        List<string> sets;
        internal Func<List<string>> ReadSets;
        internal List<string> Sets
        {
            get
            {
                if (sets==null) sets=(ReadSets==null ? null : ReadSets()) ?? new List<string>();
                return sets;
            }
        }
        internal Func<string,string> Lookup;
        internal Action Changed;
        internal string Id, Override;
        internal bool Shaded, Sheet, ThreeD, Open, Active;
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
                Fields[key] = value = String.Equals(key,"Set",StringComparison.OrdinalIgnoreCase) ?
                    String.Join(", ",Sets) : Lookup == null ? "" : Lookup(key) ?? "";
            return value;
        }
        bool included;
        public bool Included
        {
            get { return included; }
            set { if (included != value) { included = value; Notify("Included"); if (Changed != null) Changed(); } }
        }
        string suggested;
        Func<TDItem,string> naming;
        internal void SetNaming(Func<TDItem,string> rule)
        {
            naming=rule;
            suggested=null;
            Notify("FileName");
        }

        public string FileName
        {
            get
            {
                if (!String.IsNullOrWhiteSpace(Override)) return Override;
                if (suggested==null && naming!=null) suggested=naming(this);
                return suggested;
            }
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
        public string Number { get { return Items[0].Number; } }
        public string Name { get { return Count==1 ? Items[0].Name : Items[0].Name+" + "+(Count-1); } }
        public string Paper, Direction;
        public bool Printable { get { return Format=="PDF" || Format=="DWF" || Format=="DWFx"; } }
        public string Key { get { return Format+"|"+String.Join("|",Items.Select(i=>i.Id)); } }
        public string Size { get { return !Printable ? "-" : Paper=="Default" ? (Count>1 ? "By sheet" : String.IsNullOrEmpty(Items[0].Size) ? "Auto" : Items[0].Size) : Paper.Replace("ISO_",""); } }
        public string Orientation { get { return Printable ? (Paper=="Default" ? "Auto" : Direction) : "-"; } }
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
        internal static bool IsImage(string format) { return format=="PNG" || format=="JPG" || format=="TIFF" || format=="BMP" || format=="TGA"; }
        internal static string SheetSize(double width,double height)
        {
            var sizes=new[]{1189,841,594,420,297,210};
            for(int i=0;i<5;i++)
                if (Math.Abs(Math.Max(width,height)-sizes[i])<=2 && Math.Abs(Math.Min(width,height)-sizes[i+1])<=2) return "A"+i;
            return Math.Min(width,height)<=0 ? "-" : Math.Round(width)+" x "+Math.Round(height)+" mm";
        }

        internal static DateTime NextRun(DateTime previous,DateTime now,int interval,string[] days)
        {
            var next=previous;
            if(interval<=0) return DateTime.MaxValue;
            if(interval==10080 && days!=null && days.Length>0)
            {
                next=now.Date.Add(previous.TimeOfDay);
                if (next<=now) next=next.AddDays(1);
                for(int n=0;n<7;n++,next=next.AddDays(1)) if(days.Contains(next.DayOfWeek.ToString()))return next;
                throw new ArgumentException("Choose at least one weekday.");
            }
            return next.AddMinutes(interval*Math.Max(1,Math.Floor((now-next).TotalMinutes/interval)+1));
        }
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
        internal static string FileName(string prefix,string pattern,string suffix,TDItem item)
        {
            return Clean((prefix??"")+Expand(pattern,item)+(suffix??""));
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
            var rules=new Dictionary<string,string[]>();
            for (int i=0;i+2<p.PaperRules.Length;i+=3) rules[p.PaperRules[i]]=new[]{p.PaperRules[i+1],p.PaperRules[i+2]};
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
                        String.IsNullOrWhiteSpace(item.Override) ? FileName(p.Prefix,p.Pattern,p.Suffix,item) : item.Override);
                    var dir = p.Split ? format : "";
                    if (p.Subfolder.Length != 0)
                        dir = Path.Combine(dir,Clean(g.Key.Folder));
                    if (name.Length == 0) throw new InvalidDataException("Empty file name for " + item.Name + ". Edit Custom file name or the naming rule.");
                    var ext = "." + format.ToLowerInvariant();
                    if (format=="IFC" && p.IfcOptions!=null) ext=p.IfcOptions.Extension;
                    if (IsImage(format))
                    {
                        var image=item.Shaded?p.ImageShaded:p.ImageLine;
                        if(IsImage(image)) ext="."+image.ToLowerInvariant();
                    }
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
                    var job=new TDJob { Items=g.ToList(), Format=format, Target=target, Status=state,
                        Paper=pdf?p.Paper:p.DwfPaper??"Default", Direction=pdf?p.Orientation:p.DwfOrientation??"Auto" };
                    string[] values;
                    if (job.Printable && (!pdf || String.IsNullOrEmpty(p.PdfSetup)) && rules.TryGetValue(job.Key,out values))
                    { job.Paper=values[0]; job.Direction=values[1]; }
                    result.Add(job);
                }
            }
            return result;
        }
    }
}
