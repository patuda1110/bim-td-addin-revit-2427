using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace BimTd.Revit
{
    internal sealed class HelpTool
    {
        internal readonly string Panel, Name, Guide;
        internal readonly string[] Phrases;

        internal HelpTool(string panel, string name, string guide, params string[] phrases)
        {
            Panel = panel;
            Name = name;
            Guide = guide;
            Phrases = phrases;
        }

        public string Location { get { return Engine.RibbonTabName + " \u203a " + Panel + " \u203a " + Name; } }
    }

    internal static class HelpCatalog
    {
        internal const string ToolName = "Quick Search";

        static readonly IReadOnlyList<HelpTool> Tools = Array.AsReadOnly(new[] {
            new HelpTool("Sheet", TDExportLabels.Name, "Select sheets and views, choose export formats, review file names and click Create.",
                "tdsheet", "td sheet", "tdexporter", "batch export", "print sheets", "publish", "pdf", "dwg", "xuat ban ve"),
            new HelpTool("Sheet", "Fast Sheets", "Create sheets in bulk. Enter or paste sheet names and numbers, choose a title block, add sheet parameters, then click Create.",
                "create sheets", "create sheet", "batch sheets", "sheet number", "sheet name", "title block", "tao sheet", "tao ban ve", "tao to ban ve", "tao sheet hang loat"),
            new HelpTool("Sheet", "Fast Views", "Click + View, choose a source, and enter the number of views. Use + Row to add to the selected group. Enter or paste the view names, then enter Prefix, Suffix and the row range in the group, then click Update Name. Type to find a duplication mode. Check Place on Sheet to choose a destination sheet.",
                "create views", "duplicate view", "duplicate views", "place views on sheets", "place view on sheet", "view onto sheet", "tao view", "nhan ban view", "dat view vao sheet", "dua view len sheet", "dat view vao ban ve"),
            new HelpTool("Sheet", "Modify Sheets", "Export a sheet list to Excel in preview column order with Group by and Then by. Edit sheet names and numbers. Choose Show Title Block to change a single sheet or several sheets. Review placed viewports before applying.",
                "export sheet list", "renumber sheets", "sheet number sequence", "show viewports", "danh so sheet", "doi so ban ve", "rename sheets", "rename sheet", "modify sheets", "xuat danh sach ban ve", "doi ten sheet", "doi ten ban ve"),
            new HelpTool("Annotation", "Tags Check", "Check tags, material tags and keynotes for missing labels, hosts or varying values. Start on Current Sheet. Confirm before scanning Entire Project. Only views placed on sheets are scanned. Ctrl or Shift selects multiple tags for Delete. Deleted tags disappear automatically. Reload rechecks listed tags only. + Set stores sheets locally or in the project. Choose Load Set, Use Sheets, then Scan. Annotation Crop shows the position of the tag head. Press Ctrl+C in an Element ID cell to copy the tag ID.",
                "annotation crop", "save set", "load set", "empty tags", "material tags", "varies", "sheet set", "empty tag", "empty keynote", "blank tag", "missing tag text", "orphaned tag", "tag rong", "keynote rong", "tag thieu noi dung", "tag dau hoi", "kiem tra tag rong"),
            new HelpTool("Annotation", "Annotation Overlaps", "Start on Current Sheet. Use Save Pair Set and Load Pair Set to reuse annotation pairs. Click Scan, then use Go to View or Go to Sheet to review the overlaps.",
                "overlap tags", "overlapping tags", "overlapping text", "clash tag", "clash tags", "tag clash", "check clash tag", "check clash tags", "kiem tra clash tag", "text clash", "annotation clash", "dimension overlap", "tag chong len nhau", "tag bi de", "chu bi de", "chu chong nhau", "dim bi de", "dim chong nhau", "trung chu"),
            new HelpTool("Annotation", "Auto Tag Elevation", "Place horizontal spot elevations at visible floor and ceiling midpoints. Choose the spot types, alignment and offset. Check the views you want to tag, then click Apply. Use Preview if you want to review a view first.",
                "spot elevation", "elevation tags", "level tags", "tag floor elevation", "tag ceiling elevation", "tag cao do", "gan cao do", "danh cao do", "ghi cao do tran", "ghi cao do san", "cao do mat dung", "cao do mat cat"),
            new HelpTool("Family", "Convert In-Place", "Convert selected Model In-Place instances into loadable families. Use Convert and Open to center the geometry and open the Ref. Level plan, or choose Convert Only or Save Family As.",
                "convert in place", "model in place", "in-place to family", "in place to rfa", "doi in place", "doi model in place thanh family", "chuyen in place", "chuyen in place thanh family"),
            new HelpTool("Family", "Create Families", "Create RFA files in bulk with reference planes and labeled EQ dimensions. Set category, hosting, dimensions, type or instance parameters, and an output folder.",
                "create family", "batch families", "reference plane", "reference planes", "family dimensions", "eq dimensions", "tao family", "tao family hang loat", "tao nhieu family", "tao ref plane", "dim eq", "mat phang tham chieu"),
            new HelpTool("Family", "Modify Families", "Use Export and Import for RFA files. Edit family names, types and categories. Assign worksets by rule and check family warnings in Health.",
                "modify families", "worksets", "family health", "export family", "import family", "rename family", "rename families", "change family category", "doi ten family", "doi category family", "sua family"),
            new HelpTool("Selection", "Elements", "Find placed elements in the current view or entire project using Category and Properties filters. Save filters for repeated use and select the matching elements.",
                "select elements", "filter elements", "saved filter", "filter wall", "select walls", "what does elements do", "elements lam duoc gi", "loc doi tuong", "chon doi tuong", "loc element", "loc tuong", "loc theo level", "loc theo category", "loc theo parameter", "luu bo loc"),
            new HelpTool("Selection", "Pattern", "Review Line Styles, Line Patterns, and Fill Patterns. Use Select All on filtered rows. Items in use cannot be deleted. Rename and Undo are available.",
                "line styles", "line style", "line patterns", "line pattern", "fill patterns", "fill pattern", "rename patterns", "what does pattern do", "pattern lam duoc gi", "doi ten pattern", "xoa pattern", "kieu net", "mau to", "net ve"),
            new HelpTool("Detection", "Model Clash", "Choose a Scope Box or Entire Project before scanning or creating a 3D review. Choose None to clear the scope. Show Pair focuses both elements in the current scanned view or Revit's default 3D view. Use Open 3D Scanned View to find an existing review.",
                "model clash", "solid clash", "clash detection", "clash model", "check clash", "element clash", "va cham model", "kiem tra va cham", "kiem tra clash", "va cham mo hinh", "va cham doi tuong"),
            new HelpTool("About", "MCP Server", "Check desktop setup and start or stop the local Revit listener. Connected shows active Desktop, CLI or VS Code sessions for Claude, Codex and Antigravity. Keep this window open while testing Revit.",
                "set up mcp", "setup claude", "setup codex", "cai mcp", "connect mcp", "disconnect mcp", "mcp status", "ket noi mcp", "ngat mcp"),
            new HelpTool("About", "Update", "Check the official bimTD release and automatically load the latest verified engine for your Revit version.",
                "check for updates", "update bim td", "cap nhat addin", "cap nhat bim td", "reload addin", "reload bim td", "reload engine", "nap lai addin", "nap lai btd"),
            new HelpTool("About", "Information", "Check the installed engine version and author.",
                "addin version", "bim td version", "addin author", "phien ban addin", "phien ban bim td"),
            new HelpTool("Help", ToolName, "Ask about bimTD tools or click New Feedback, describe a workflow and click Send Feedback.",
                "chatbot", "ask chatbot", "help chatbot", "feature request", "send feedback", "save feedback", "gui feedback", "luu feedback", "de xuat cong cu")
        });

        internal static IReadOnlyList<HelpTool> All { get { return Tools; } }

        internal static IReadOnlyList<HelpTool> Find(string question)
        {
            string query = Normalize(question);
            if (query.Length == 0) return new HelpTool[0];
            string padded = " " + query + " ";
            var matches = Tools.Select(tool => new { Tool = tool, Score = Score(tool, query, padded) })
                .Where(result => result.Score > 0).OrderByDescending(result => result.Score).ToArray();
            if (matches.Length == 0) return new HelpTool[0];
            return matches.Where(result => result.Score >= matches[0].Score - 5).Take(4).Select(result => result.Tool).ToArray();
        }

        static int Score(HelpTool tool, string query, string padded)
        {
            var name = Normalize(tool.Name);
            if (query == name) return 100;
            int score = name.Contains(" ") && padded.Contains(" " + name + " ") ? 18 + Words(name) * 5 : 0;
            foreach (var phrase in tool.Phrases.Select(Normalize))
                if (padded.Contains(" " + phrase + " ")) score = Math.Max(score, 10 + Words(phrase) * 6);
            return score;
        }

        static int Words(string text) { return 1 + text.Count(c => c == ' '); }

        internal static bool IsToolOverview(string question)
        {
            var query = Normalize(question);
            return query == "help" || query == "cong cu" || query.Contains("what tools") || query.Contains("list tools") ||
                query.Contains("cong cu nao") && (query.Contains("co nhung") || query.Contains("gom nhung")) ||
                query.Contains("lam duoc gi") || query.Contains("lam duoc cai gi") || query.Contains("what can bimtd do");
        }

        static string Normalize(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return "";
            var result = new StringBuilder(text.Length);
            foreach (char character in text.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
                result.Append(character == '\u0111' ? 'd' : Char.IsLetterOrDigit(character) ? character : ' ');
            }
            return string.Join(" ", result.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                .Replace("bim td", "bimtd");
        }
    }
}
