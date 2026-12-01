using System;
using System.Collections.Generic;
using System.Globalization;
using System.ComponentModel;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace BimTd.Revit
{
    internal sealed class ModifySheetExportField
    {
        internal static readonly ModifySheetExportField Number = new ModifySheetExportField { Id = long.MinValue, Name = "Sheet Number" };
        internal static readonly ModifySheetExportField SheetName = new ModifySheetExportField { Id = long.MinValue + 1, Name = "Sheet Name" };
        internal long Id;
        public string Name { get; set; }
    }

    internal sealed class ModifySheetExportRow : INotifyPropertyChanged
    {
        bool included = true;
        public bool Included
        {
            get { return included; }
            set
            {
                if (included == value) return;
                included = value;
                var changed = PropertyChanged;
                if (changed != null) changed(this, new PropertyChangedEventArgs("Included"));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public string Number { get; set; }
        public string Name { get; set; }
        internal readonly Dictionary<long, string> Values = new Dictionary<long, string>();

        internal string Value(ModifySheetExportField field)
        {
            if (field == ModifySheetExportField.Number) return Number;
            if (field == ModifySheetExportField.SheetName) return Name;
            string value;
            return field != null && Values.TryGetValue(field.Id, out value) ? value : "";
        }
    }

    internal static class ModifySheetExportWorkbook
    {
        const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string PartType = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
        static readonly Regex ExcelEscapes = new Regex(@"_x[0-9a-fA-F]{4}_|[\x00-\x08\x0B\x0C\x0E-\x1F\uFFFE\uFFFF]", RegexOptions.CultureInvariant);
        internal static readonly IComparer<string> Natural = Comparer<string>.Create(CompareText);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int StrCmpLogicalW(string left, string right);

        static int CompareText(string left, string right)
        {
            var comparison = StrCmpLogicalW(left ?? "", right ?? "");
            return comparison != 0 ? comparison : string.CompareOrdinal(left, right);
        }

        internal static void Write(string path, IList<ModifySheetExportRow> selected, IList<ModifySheetExportField> fields,
            ModifySheetExportField group)
        {
            var columns = fields.ToList();
            if (group != null && group != ModifySheetExportField.Number && group != ModifySheetExportField.SheetName && columns.All(field => field.Id != group.Id)) columns.Add(group);
            if (selected.Count == 0) throw new InvalidOperationException("Select at least one sheet.");
            if (selected.Count >= 1048576 || columns.Count + 2 > 16384)
                throw new InvalidOperationException("The selection exceeds Excel's worksheet limits.");
            var ordered = selected.OrderBy(row => group != null && string.IsNullOrWhiteSpace(row.Value(group)))
                .ThenBy(row => string.IsNullOrWhiteSpace(row.Value(group)) ? "" : row.Value(group), Natural).ThenBy(row => row.Number, Natural).ThenBy(row => row.Name, Natural);
            var temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var package = Package.Open(temp, FileMode.CreateNew, FileAccess.ReadWrite))
                {
                    var book = Part(package, "/xl/workbook.xml", "sheet.main+xml");
                    var sheet = Part(package, "/xl/worksheets/sheet1.xml", "worksheet+xml");
                    package.CreateRelationship(book.Uri, TargetMode.Internal, Relations + "/officeDocument", "rId1");
                    book.CreateRelationship(PackUriHelper.GetRelativeUri(book.Uri, sheet.Uri), TargetMode.Internal, Relations + "/worksheet", "rId1");
                    using (var xml = Writer(book))
                    {
                        xml.WriteStartElement("workbook", Main);
                        xml.WriteStartElement("sheets", Main);
                        xml.WriteStartElement("sheet", Main);
                        xml.WriteAttributeString("name", "Sheets");
                        xml.WriteAttributeString("sheetId", "1");
                        xml.WriteAttributeString("r", "id", Relations, "rId1");
                        xml.WriteEndDocument();
                    }
                    using (var xml = Writer(sheet))
                    {
                        xml.WriteStartElement("worksheet", Main);
                        xml.WriteStartElement("cols", Main);
                        for (var n = 0; n < columns.Count + 2; n++)
                        {
                            xml.WriteStartElement("col", Main);
                            var index = (n + 1).ToString(CultureInfo.InvariantCulture);
                            xml.WriteAttributeString("min", index);
                            xml.WriteAttributeString("max", index);
                            xml.WriteAttributeString("width", n == 0 ? "22" : n == 1 ? "48" : "32");
                            xml.WriteAttributeString("customWidth", "1");
                            xml.WriteEndElement();
                        }
                        xml.WriteEndElement();
                        xml.WriteStartElement("sheetData", Main);
                        WriteRow(xml, 1, new[] { "Sheet Number", "Sheet Name" }.Concat(columns.Select(field => field.Name)));
                        var rowIndex = 1;
                        foreach (var row in ordered)
                        {
                            var values = columns.Select(field => group != null && field.Id == group.Id && string.IsNullOrWhiteSpace(row.Value(field))
                                ? "(No value)" : row.Value(field));
                            WriteRow(xml, ++rowIndex, new[] { row.Number, row.Name }.Concat(values));
                        }
                        xml.WriteEndElement();
                        xml.WriteStartElement("autoFilter", Main);
                        xml.WriteAttributeString("ref", "A1:" + ColumnName(columns.Count + 2) + rowIndex.ToString(CultureInfo.InvariantCulture));
                        xml.WriteEndDocument();
                    }
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        static PackagePart Part(Package package, string name, string type)
        {
            return package.CreatePart(new Uri(name, UriKind.Relative), PartType + type, CompressionOption.Normal);
        }

        static XmlWriter Writer(PackagePart part)
        {
            return XmlWriter.Create(part.GetStream(FileMode.Create, FileAccess.Write),
                new XmlWriterSettings { Encoding = new UTF8Encoding(false), CloseOutput = true, NewLineHandling = NewLineHandling.Entitize });
        }

        static void WriteRow(XmlWriter xml, int rowNumber, IEnumerable<string> values)
        {
            var row = rowNumber.ToString(CultureInfo.InvariantCulture);
            xml.WriteStartElement("row", Main);
            xml.WriteAttributeString("r", row);
            int column = 0;
            foreach (var value in values)
            {
                var text = value ?? "";
                if (text.Length > 32767)
                    throw new InvalidOperationException("Cell " + ColumnName(column + 1) + row + " exceeds Excel's 32,767-character limit.");
                xml.WriteStartElement("c", Main);
                xml.WriteAttributeString("r", ColumnName(++column) + row);
                xml.WriteAttributeString("t", "inlineStr");
                xml.WriteStartElement("is", Main);
                xml.WriteStartElement("t", Main);
                xml.WriteAttributeString("xml", "space", null, "preserve");
                xml.WriteString(ExcelEscapes.Replace(text, match => match.Length > 1 ? "_x005F_" + match.Value.Substring(1)
                    : "_x" + ((int)match.Value[0]).ToString("X4", CultureInfo.InvariantCulture) + "_"));
                xml.WriteEndElement();
                xml.WriteEndElement();
                xml.WriteEndElement();
            }
            xml.WriteEndElement();
        }

        static string ColumnName(int column)
        {
            var name = "";
            while (column > 0)
            {
                column--;
                name = (char)('A' + column % 26) + name;
                column /= 26;
            }
            return name;
        }
    }
}
