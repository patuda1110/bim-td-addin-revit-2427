using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Text;
using System.Xml;

namespace BimTd.Revit
{
    internal static class FamilyWorkbook
    {
        static readonly string[] Headers = { "Family Name", "Type Name", "Category", "Element ID", "Unique ID" };
        static string Id(ModifyFamilyRow row) { return RevitDispatcher.Id(row.Id).ToString(System.Globalization.CultureInfo.InvariantCulture); }

        internal static void Write(string path, IList<ModifyFamilyRow> rows, bool csv)
        {
            if (csv)
            {
                File.WriteAllLines(path, new[] { "Element ID" }.Concat(rows.Select(Id)), new UTF8Encoding(true));
                return;
            }
            var columns = Headers.Select((name, i) => new ModifySheetExportField { Id = i, Name = name }).ToArray();
            var records = rows.Select((r, i) =>
            {
                var record = new ModifySheetExportRow { Number = (i + 1).ToString() };
                var values = new[] { r.FamilyText, r.TypeText, r.DisplayCategory, Id(r), r.UniqueId };
                for (int j = 0; j < values.Length; ++j) record.Values[j] = values[j];
                return record;
            }).ToArray();
            ModifySheetExportWorkbook.Write(path, records, columns, new ModifySheetExportField[0], "Families");
        }

        static XmlDocument Load(Package package, Uri uri)
        {
            var xml = new XmlDocument { XmlResolver = null };
            using (var part = package.GetPart(uri).GetStream())
            using (var reader = XmlReader.Create(part, new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 32000000 }))
                xml.Load(reader);
            return xml;
        }

        static string Text(XmlNode node)
        {
            return string.Concat(node.SelectNodes(".//*[local-name()='t']").Cast<XmlNode>().Select(n => n.InnerText));
        }

        static IEnumerable<string[]> Records(Package package)
        {
            var uri = new Uri("/xl/sharedStrings.xml", UriKind.Relative);
            var strings = !package.PartExists(uri) ? new string[0] :
                Load(package, uri).GetElementsByTagName("si", "*").Cast<XmlNode>().Select(Text).ToArray();
            var sheet = Load(package, new Uri("/xl/worksheets/sheet1.xml", UriKind.Relative));
            foreach (XmlElement row in sheet.GetElementsByTagName("row", "*"))
            {
                var fields = Enumerable.Repeat("", Headers.Length).ToArray();
                foreach (XmlElement cell in row.SelectNodes("./*[local-name()='c']"))
                {
                    string address = cell.GetAttribute("r");
                    if (address.Length < 2 || !char.IsDigit(address[1])) continue;
                    int index = address[0] - 'A';
                    if (index < 0 || index >= fields.Length) continue;
                    if (cell.SelectSingleNode("./*[local-name()='f']") != null)
                        throw new InvalidDataException("Paste values instead of formulas in " + address + ".");
                    var value = cell.SelectSingleNode("./*[local-name()='v']");
                    string text = value == null ? "" : value.InnerText;
                    string kind = cell.GetAttribute("t");
                    fields[index] = kind == "inlineStr" ? Text(cell) : kind == "s" ? strings[int.Parse(text)] : text;
                }
                if (fields.Any(v => v != "")) yield return fields;
            }
        }

        internal static Dictionary<ModifyFamilyRow, string> Read(string path, IList<ModifyFamilyRow> rows)
        {
            var result = new Dictionary<ModifyFamilyRow, string>();
            var available = rows.ToDictionary(r => r.UniqueId);
            bool header = true;
            using (var package = Package.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                foreach (var fields in Records(package))
                {
                    if (header)
                    {
                        if (!Headers.SequenceEqual(fields)) throw new InvalidDataException("Choose a workbook exported by Modify Families.");
                        header = false;
                        continue;
                    }
                    ModifyFamilyRow row;
                    if (!available.TryGetValue(fields[4], out row) || Id(row) != fields[3])
                        throw new InvalidDataException("Unknown or repeated item in this scope. Check element " + fields[3] + ".");
                    available.Remove(fields[4]);
                    if (row.DisplayCategory != fields[2] || (!row.CanEditFamily && row.FamilyText != fields[0]) ||
                        (!row.CanEditType && row.TypeText != fields[1]))
                        throw new InvalidDataException("A locked value changed for element " + fields[3] + ".");
                    if (row.CanEditFamily) Propose(result, row.FamilyRow, fields[0]);
                    if (row.CanEditType) Propose(result, row, fields[1]);
                }
            }
            if (header) throw new InvalidDataException("The workbook is empty.");
            return result;
        }

        static void Propose(Dictionary<ModifyFamilyRow, string> result, ModifyFamilyRow item, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException("Enter a name for " + item.OriginalName + ".");
            string previous;
            if (result.TryGetValue(item, out previous) && previous != value)
                throw new InvalidDataException("Use one family name for all types of " + item.OriginalName + ".");
            result[item] = value;
        }
    }
}
