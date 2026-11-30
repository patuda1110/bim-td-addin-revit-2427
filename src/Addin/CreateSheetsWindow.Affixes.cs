using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace BimTd.Revit
{
    internal sealed partial class CreateSheetsWindow
    {
        private const string MissingAffixesNotice = "Enter a prefix or suffix.";
        private readonly SheetNameAffixInputs affixInput = new SheetNameAffixInputs();
        private readonly ContentControl affixEditor = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        private readonly ItemsControl affixBands = new ItemsControl();
        private readonly ScrollViewer affixBandScroll = new ScrollViewer
        {
            MaxHeight = 104, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Visibility = Visibility.Collapsed
        };

        private DataTemplate AffixEditorTemplate()
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(241, 243, 246)));
            border.SetValue(Border.PaddingProperty, new Thickness(0, 5, 8, 5));
            border.SetValue(MarginProperty, new Thickness(0, 0, 0, 8));
            var fields = new FrameworkElementFactory(typeof(WrapPanel));
            var target = new FrameworkElementFactory(typeof(ComboBox));
            target.SetValue(AutomationProperties.NameProperty, "Apply to");
            target.SetValue(ToolTipProperty, "Apply to Sheet Name or Sheet Number.");
            target.SetValue(ItemsControl.ItemsSourceProperty, new[] { "Sheet Name", "Sheet Number" });
            target.SetValue(WidthProperty, 115.0);
            target.SetValue(HeightProperty, 26.0);
            target.SetValue(MarginProperty, new Thickness(0, 0, 9, 0));
            target.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            target.SetBinding(Selector.SelectedIndexProperty, new Binding("TargetIndex")
            {
                Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
            });
            fields.AppendChild(target);
            SheetAffixControls.AppendInputs(fields);
            fields.AppendChild(SheetAffixControls.UpdateNameButton((sender, args) => UpdateNames()));
            border.AppendChild(fields);

            affixEditor.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key != Key.Enter || !(args.OriginalSource is TextBox)) return;
                args.Handled = true;
                UpdateNames();
            };
            AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler((sender, args) =>
            {
                if (validation.Text == MissingAffixesNotice && !ReferenceEquals(args.OriginalSource, validation))
                    ClearValidation();
            }), true);
            return new DataTemplate { VisualTree = border };
        }

        private ScrollViewer BuildAffixBands()
        {
            affixBands.ItemTemplate = SheetAffixControls.BandTemplate("", (sender, args) =>
            {
                var range = ((FrameworkElement)sender).DataContext as SheetAffixRange;
                if (range != null) EditAffix(range);
            }, (sender, args) =>
            {
                var range = ((FrameworkElement)sender).DataContext as SheetAffixRange;
                if (range != null && CommitGrid())
                    ChangeAffixes(range, Array.Empty<CreateSheetRow>(), range.Number, null, null);
            });
            affixBandScroll.Content = affixBands;
            return affixBandScroll;
        }

        private void UpdateNames()
        {
            if (!CommitGrid()) return;
            string prefix = String.IsNullOrWhiteSpace(affixInput.PrefixInput) ? null : affixInput.PrefixInput;
            string suffix = String.IsNullOrWhiteSpace(affixInput.SuffixInput) ? null : affixInput.SuffixInput;
            if (prefix == null && suffix == null)
            {
                ShowValidation(MissingAffixesNotice);
                return;
            }
            CreateSheetRow[] targets;
            string error = FindAffixRows(affixInput.FromRow, affixInput.ToRow, out targets);
            if (error != null)
            {
                ShowValidation(error);
                return;
            }

            affixInput.PrefixInput = affixInput.SuffixInput = "";
            ClearValidation();
            ChangeAffixes(null, targets, affixInput.TargetIndex == 1, prefix, suffix);
            ShowPreview(true);
        }

        private string FindAffixRows(string fromText, string toText, out CreateSheetRow[] targets)
        {
            targets = null;
            int from, to;
            if (!Int32.TryParse(fromText, out from) || !Int32.TryParse(toText, out to) ||
                from < 1 || to > rows.Count || to < from)
                return "Choose a row range within No. 1\u2013" + rows.Count + ".";
            targets = rows.Where(row => row.RowNumber >= from && row.RowNumber <= to).ToArray();
            return null;
        }

        private void ChangeAffixes(SheetAffixRange previous, CreateSheetRow[] targets, bool number, string prefix, string suffix)
        {
            var previousRows = previous == null ? Array.Empty<CreateSheetRow>() : previous.Rows;
            var snapshot = previousRows.Concat(targets).Distinct()
                .Select(row => new { Row = row, Prefix = row.Affix(number, true), Suffix = row.Affix(number, false) }).ToArray();
            foreach (var row in previousRows) row.SetAffix(number, previous.IsPrefix, "");
            foreach (var row in targets)
            {
                if (prefix != null) row.SetAffix(number, true, prefix);
                if (suffix != null) row.SetAffix(number, false, suffix);
            }
            if (!snapshot.Any(item => item.Prefix != item.Row.Affix(number, true) || item.Suffix != item.Row.Affix(number, false)))
                return;
            history.Record(() =>
            {
                foreach (var item in snapshot)
                {
                    item.Row.SetAffix(number, true, item.Prefix);
                    item.Row.SetAffix(number, false, item.Suffix);
                }
            });
            RowsChanged();
            RevitTableLayout.RefreshWidths(grid);
        }

        private void EditAffix(SheetAffixRange range)
        {
            if (!CommitGrid()) return;
            CreateSheetRow[] targets = null;
            string value = SheetAffixControls.EditRange(this, range.Number ? "Sheet Number" : "Sheet Name",
                range.IsPrefix, range.Value, range.First, range.Last, (from, to) => FindAffixRows(from, to, out targets));
            if (value != null)
                ChangeAffixes(range, targets, range.Number, range.IsPrefix ? value : null, range.IsPrefix ? null : value);
        }

        private void RefreshAffixBands()
        {
            var bands = ReadAffixBands(false).Concat(ReadAffixBands(true)).ToArray();
            affixBands.ItemsSource = bands;
            affixBandScroll.Visibility = bands.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void CopyAffixesInsideRange(CreateSheetRow row, int index)
        {
            if (index == 0 || index >= rows.Count) return;
            var before = rows[index - 1];
            var after = rows[index];
            foreach (bool number in new[] { false, true })
            foreach (bool prefix in new[] { false, true })
            {
                string value = before.Affix(number, prefix);
                if (value.Length > 0 && value == after.Affix(number, prefix))
                    row.SetAffix(number, prefix, value);
            }
        }

        private IEnumerable<SheetAffixBand> ReadAffixBands(bool number)
        {
            return AffixBandLayout.PairRanges(ReadAffixRanges(number, true), ReadAffixRanges(number, false),
                range => range.Position, (prefix, suffix) => new SheetAffixBand(prefix, suffix))
                .OrderBy(pair => pair.Key).Select(pair => pair.Value);
        }

        private IList<SheetAffixRange> ReadAffixRanges(bool number, bool prefix)
        {
            var ranges = new List<SheetAffixRange>();
            for (int first = 0; first < rows.Count;)
            {
                string value = rows[first].Affix(number, prefix);
                int end = first + 1;
                while (end < rows.Count && rows[end].Affix(number, prefix) == value) end++;
                if (value.Length > 0)
                    ranges.Add(new SheetAffixRange(number, prefix, value, first + 1, rows.Skip(first).Take(end - first).ToArray()));
                first = end;
            }
            return ranges;
        }

        private sealed class SheetNameAffixInputs : SheetAffixInputs
        {
            public int TargetIndex { get; set; }
        }

        private sealed class SheetAffixRange
        {
            internal SheetAffixRange(bool number, bool isPrefix, string value, int position, CreateSheetRow[] rows)
            {
                Number = number;
                IsPrefix = isPrefix;
                Value = value;
                Position = position;
                First = Math.Min(rows[0].RowNumber, rows[rows.Length - 1].RowNumber);
                Last = Math.Max(rows[0].RowNumber, rows[rows.Length - 1].RowNumber);
                Rows = rows;
            }

            internal bool Number { get; private set; }
            internal bool IsPrefix { get; private set; }
            internal int Position { get; private set; }
            internal int First { get; private set; }
            internal int Last { get; private set; }
            internal CreateSheetRow[] Rows { get; private set; }
            public string Value { get; private set; }
            public string Caption
            {
                get { return " | No. " + First + (First == Last ? "" : "\u2013" + Last) + (Number ? " | Sheet Number" : " | Sheet Name"); }
            }
        }

        private sealed class SheetAffixBand
        {
            internal SheetAffixBand(SheetAffixRange prefix, SheetAffixRange suffix) { Prefix = prefix; Suffix = suffix; }
            public SheetAffixRange Prefix { get; private set; }
            public SheetAffixRange Suffix { get; private set; }
            public bool HasAffixes { get { return Prefix != null || Suffix != null; } }
        }

        private sealed class SheetAffixColumn : DataGridTextColumn
        {
            private readonly string formatted;

            internal SheetAffixColumn(string header, string editable, string formatted, double width)
            {
                Header = header;
                Binding = EditBinding(editable);
                Width = width;
                this.formatted = formatted;
            }

            protected override FrameworkElement GenerateElement(DataGridCell cell, object item)
            {
                var element = (TextBlock)base.GenerateElement(cell, item);
                element.SetBinding(TextBlock.TextProperty, new Binding(formatted) { Mode = BindingMode.OneWay });
                return element;
            }
        }
    }
}
