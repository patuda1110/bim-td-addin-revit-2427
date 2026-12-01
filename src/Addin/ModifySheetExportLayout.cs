using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;

namespace BimTd.Revit
{
    internal sealed class ModifySheetExportField : INotifyPropertyChanged
    {
        internal static readonly ModifySheetExportField Number = new ModifySheetExportField { Id = long.MinValue, Name = "Sheet Number", Required = true };
        internal static readonly ModifySheetExportField SheetName = new ModifySheetExportField { Id = long.MinValue + 1, Name = "Sheet Name", Required = true };
        internal static readonly ModifySheetExportField Position = new ModifySheetExportField { Id = long.MinValue + 2, Name = "No." };
        internal long Id;
        public string Name { get; set; }
        internal bool Required { get; private set; }
        bool chosen;
        public bool Editable { get { return !Required; } }
        public bool Included { get { return Required || chosen; } }
        public event PropertyChangedEventHandler PropertyChanged;

        internal void Choose(bool value)
        {
            if (!Editable || chosen == value) return;
            chosen = value;
            var changed = PropertyChanged;
            if (changed != null) changed(this, new PropertyChangedEventArgs("Included"));
        }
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
        public int RowNumber { get; internal set; }
        public string Number { get; set; }
        public string Name { get; set; }
        internal readonly Dictionary<long, string> Values = new Dictionary<long, string>();

        public string this[string fieldId]
        {
            get
            {
                long id;
                string value;
                return long.TryParse(fieldId, NumberStyles.Integer, CultureInfo.InvariantCulture, out id) && Values.TryGetValue(id, out value) ? value : "";
            }
        }

        internal string Value(ModifySheetExportField field)
        {
            if (field == ModifySheetExportField.Position) return RowNumber.ToString(CultureInfo.InvariantCulture);
            if (field == ModifySheetExportField.Number) return Number;
            if (field == ModifySheetExportField.SheetName) return Name;
            string value;
            return field != null && Values.TryGetValue(field.Id, out value) ? value : "";
        }
    }

    internal sealed class ModifySheetExportGroup
    {
        internal int Depth;
        internal string FieldName, Value;
        public string Label { get { return FieldName + ": " + Value; } }
        public string IndentedLabel { get { return new string(' ', Depth * 4) + Label; } }
    }

    internal sealed class ModifySheetExportPath
    {
        public string Ancestors { get; private set; }
        public string Leaf { get; private set; }
        public string Description { get; private set; }

        internal ModifySheetExportPath(IList<ModifySheetExportGroup> levels)
        {
            Ancestors = levels.Count > 1 ? string.Join("  ›  ", levels.Take(levels.Count - 1).Select(level => SingleLine(level.Value))) + "  ›  " : "";
            Leaf = SingleLine(levels[levels.Count - 1].Value);
            Description = string.Join(Environment.NewLine, levels.Select(level => level.Label));
        }

        static string SingleLine(string value)
        {
            return value.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
        }
    }

    internal static class ModifySheetExportOrder
    {
        internal static IEnumerable<object> Preview(IEnumerable<ModifySheetExportRow> sheets, IList<ModifySheetExportField> groups)
        {
            var path = new List<ModifySheetExportGroup>();
            int rowNumber = 0;
            bool changed = false;
            foreach (var item in Arrange(sheets, groups))
            {
                var group = item as ModifySheetExportGroup;
                if (group != null)
                {
                    path.RemoveRange(group.Depth, path.Count - group.Depth);
                    path.Add(group);
                    changed = true;
                    continue;
                }
                if (changed)
                {
                    yield return new ModifySheetExportPath(path);
                    changed = false;
                }
                var row = (ModifySheetExportRow)item;
                row.RowNumber = ++rowNumber;
                yield return row;
            }
        }

        internal static IEnumerable<object> Arrange(IEnumerable<ModifySheetExportRow> sheets, IList<ModifySheetExportField> groups, int depth = 0)
        {
            if (depth == groups.Count)
            {
                foreach (var row in sheets.OrderBy(item => item.Number, ModifySheetExportWorkbook.Natural)
                    .ThenBy(item => item.Name, ModifySheetExportWorkbook.Natural)) yield return row;
                yield break;
            }
            var field = groups[depth];
            var buckets = sheets.GroupBy(row => string.IsNullOrWhiteSpace(row.Value(field)) ? "" : row.Value(field), StringComparer.Ordinal)
                .OrderBy(bucket => bucket.Key.Length == 0).ThenBy(bucket => bucket.Key, ModifySheetExportWorkbook.Natural);
            foreach (var bucket in buckets)
            {
                yield return new ModifySheetExportGroup { Depth = depth, FieldName = field.Name, Value = bucket.Key.Length == 0 ? "(No value)" : bucket.Key };
                foreach (var item in Arrange(bucket, groups, depth + 1)) yield return item;
            }
        }
    }
}
