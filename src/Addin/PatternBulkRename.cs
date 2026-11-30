using System;
using System.Text.RegularExpressions;

namespace BimTd.Revit
{
    internal static class PatternBulkRename
    {
        internal static string Preview(string currentName, string find, string replacement, string prefix, string suffix)
        {
            string name = currentName ?? "";
            if (!String.IsNullOrEmpty(find))
                name = Regex.Replace(name, Regex.Escape(find), match => replacement ?? "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return (prefix ?? "") + name + (suffix ?? "");
        }
    }
}
