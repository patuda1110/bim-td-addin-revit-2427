using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace BimTd.Revit
{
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

        internal static void Write(string path, IList<ModifySheetExportRow> selected, IList<ModifySheetExportField> columns,
            IList<ModifySheetExportField> groups, string sheetName = "Sheets")
        {
            if (selected.Count == 0) throw new InvalidOperationException("Select at least one sheet.");
            var ordered = ModifySheetExportOrder.Arrange(selected, groups).ToList();
            if (ordered.Count >= 1048576 || columns.Count > 16384)
                throw new InvalidOperationException("The selection exceeds Excel's worksheet limits.");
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
                        xml.WriteAttributeString("name", sheetName);
                        xml.WriteAttributeString("sheetId", "1");
                        xml.WriteAttributeString("r", "id", Relations, "rId1");
                        xml.WriteEndDocument();
                    }
                    using (var xml = Writer(sheet))
                    {
                        xml.WriteStartElement("worksheet", Main);
                        if (groups.Count > 0)
                        {
                            xml.WriteStartElement("sheetPr", Main);
                            xml.WriteStartElement("outlinePr", Main);
                            xml.WriteAttributeString("summaryBelow", "0");
                            xml.WriteEndElement();
                            xml.WriteEndElement();
                            xml.WriteStartElement("sheetFormatPr", Main);
                            xml.WriteAttributeString("defaultRowHeight", "15");
                            xml.WriteAttributeString("outlineLevelRow", Math.Min(7, groups.Count).ToString(CultureInfo.InvariantCulture));
                            xml.WriteEndElement();
                        }
                        xml.WriteStartElement("cols", Main);
                        for (var n = 0; n < columns.Count; n++)
                        {
                            xml.WriteStartElement("col", Main);
                            var index = (n + 1).ToString(CultureInfo.InvariantCulture);
                            xml.WriteAttributeString("min", index);
                            xml.WriteAttributeString("max", index);
                            xml.WriteAttributeString("width", columns[n] == ModifySheetExportField.Position ? "8" :
                                columns[n] == ModifySheetExportField.Number ? "22" : columns[n] == ModifySheetExportField.SheetName ? "48" : "32");
                            xml.WriteAttributeString("customWidth", "1");
                            xml.WriteEndElement();
                        }
                        xml.WriteEndElement();
                        xml.WriteStartElement("sheetData", Main);
                        WriteRow(xml, 1, columns.Select(field => field.Name), 0);
                        var rowIndex = 1;
                        int numericColumn = columns.IndexOf(ModifySheetExportField.Position);
                        var mergedRows = new List<int>();
                        foreach (var item in ordered)
                        {
                            var header = item as ModifySheetExportGroup;
                            if (header != null)
                            {
                                WriteRow(xml, ++rowIndex, new[] { header.IndentedLabel }, header.Depth);
                                mergedRows.Add(rowIndex);
                            }
                            else
                            {
                                var row = (ModifySheetExportRow)item;
                                WriteRow(xml, ++rowIndex, columns.Select(row.Value), groups.Count, numericColumn);
                            }
                        }
                        xml.WriteEndElement();
                        string finalColumn = ColumnName(columns.Count);
                        if (groups.Count == 0)
                        {
                            xml.WriteStartElement("autoFilter", Main);
                            xml.WriteAttributeString("ref", "A1:" + finalColumn + rowIndex.ToString(CultureInfo.InvariantCulture));
                            xml.WriteEndElement();
                        }
                        else if (mergedRows.Count > 0)
                        {
                            xml.WriteStartElement("mergeCells", Main);
                            foreach (int index in mergedRows)
                            {
                                string row = index.ToString(CultureInfo.InvariantCulture);
                                xml.WriteStartElement("mergeCell", Main);
                                xml.WriteAttributeString("ref", "A" + row + ":" + finalColumn + row);
                                xml.WriteEndElement();
                            }
                            xml.WriteEndElement();
                        }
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

        static void WriteRow(XmlWriter xml, int rowNumber, IEnumerable<string> values, int depth, int numericColumn = -1)
        {
            var row = rowNumber.ToString(CultureInfo.InvariantCulture);
            xml.WriteStartElement("row", Main);
            xml.WriteAttributeString("r", row);
            if (depth > 0) xml.WriteAttributeString("outlineLevel", Math.Min(7, depth).ToString(CultureInfo.InvariantCulture));
            int column = 0;
            foreach (var value in values)
            {
                var text = value ?? "";
                if (text.Length > 32767)
                    throw new InvalidOperationException("Cell " + ColumnName(column + 1) + row + " exceeds Excel's 32,767-character limit.");
                xml.WriteStartElement("c", Main);
                xml.WriteAttributeString("r", ColumnName(++column) + row);
                if (column - 1 == numericColumn)
                {
                    xml.WriteElementString("v", Main, text);
                    xml.WriteEndElement();
                    continue;
                }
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
