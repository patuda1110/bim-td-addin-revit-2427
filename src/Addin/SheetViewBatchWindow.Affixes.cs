using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ElementId = Autodesk.Revit.DB.ElementId;

namespace BimTd.Revit
{
    internal sealed partial class SheetViewBatchWindow
    {
        const string MissingAffixesNotice = "Enter a prefix or suffix.";
        readonly Dictionary<SheetViewRequest, AffixBand> affixBands = new Dictionary<SheetViewRequest, AffixBand>();
        readonly ComboBox affixSource = new ComboBox {
            Width = 185, Height = 26, Margin = new Thickness(0, 0, 9, 0),
            VerticalContentAlignment = VerticalAlignment.Center, DisplayMemberPath = "Caption"
        };
        readonly Border sourceAffixToolbar;

        static string FinalViewName(SheetViewRequest row)
        {
            return ComposeViewName(row.Name, row.Prefix, row.Suffix);
        }

        static string ComposeViewName(string name, string prefix, string suffix)
        {
            return string.IsNullOrWhiteSpace(name) ? "" : (prefix + name.Trim() + suffix).Trim();
        }

        SheetViewRequest[] SourceRows(ElementId id)
        {
            return grid.Items.OfType<SheetViewRequest>().Where(row => row.SourceViewId.Equals(id)).ToArray();
        }

        void CopyAffixesInsideRange(SheetViewRequest row, SheetViewRequest anchor, bool below)
        {
            var sourceRows = SourceRows(anchor.SourceViewId);
            int index = Array.IndexOf(sourceRows, anchor) + (below ? 1 : 0);
            if (index <= 0 || index >= sourceRows.Length) return;
            var before = sourceRows[index - 1];
            var after = sourceRows[index];
            if (before.Prefix == after.Prefix) row.Prefix = before.Prefix;
            if (before.Suffix == after.Suffix) row.Suffix = before.Suffix;
        }

        void RefreshAffixBands()
        {
            bool hasAffixes = rows.Any(row => row.Prefix.Length > 0 || row.Suffix.Length > 0);
            bool wasGrouped = groupedRows.GroupDescriptions.Count == 2;
            if (!hasAffixes && !wasGrouped) return;
            var current = grid.CurrentCell;
            var selection = grid.SelectedCells.ToArray();

            affixBands.Clear();
            if (hasAffixes)
            {
                int firstPosition = 1;
                foreach (var source in rows.GroupBy(row => row.SourceViewId))
                {
                    var items = source.ToArray();
                    var prefixes = ReadAffixRanges(items, firstPosition, true);
                    var suffixes = ReadAffixRanges(items, firstPosition, false);
                    var headers = AffixBandLayout.PairRanges(prefixes, suffixes, range => range.Position,
                        (left, right) => new AffixBand(left, right));
                    var band = new AffixBand(null, null);
                    for (int i = 0; i < items.Length; i++)
                    {
                        AffixBand startingBand;
                        if (headers.TryGetValue(firstPosition + i, out startingBand)) band = startingBand;
                        affixBands.Add(items[i], band);
                    }
                    firstPosition += items.Length;
                }
            }

            if (!hasAffixes) groupedRows.GroupDescriptions.RemoveAt(1);
            else if (!wasGrouped) groupedRows.GroupDescriptions.Add(new AffixBandGrouping(affixBands));
            else groupedRows.Refresh();

            if (current.IsValid && current.Item is SheetViewRequest && grid.Items.Contains(current.Item))
                grid.CurrentCell = new DataGridCellInfo(current.Item, current.Column);
            grid.SelectedCells.Clear();
            foreach (var selected in selection.Where(cell => grid.Items.Contains(cell.Item)))
                grid.SelectedCells.Add(new DataGridCellInfo(selected.Item, selected.Column));
        }

        List<AffixRange> ReadAffixRanges(SheetViewRequest[] items, int firstPosition, bool isPrefix)
        {
            var ranges = new List<AffixRange>();
            int start = 0;
            while (start < items.Length)
            {
                string value = Affix(items[start], isPrefix);
                int end = start + 1;
                while (end < items.Length && Affix(items[end], isPrefix) == value) end++;
                if (value.Length > 0)
                {
                    int first = SheetGridHistory.NumberAt(grid, firstPosition + start, rows.Count);
                    int last = SheetGridHistory.NumberAt(grid, firstPosition + end - 1, rows.Count);
                    ranges.Add(new AffixRange(isPrefix, value, firstPosition + start, first, last,
                        items.Skip(start).Take(end - start).ToArray()));
                }
                start = end;
            }
            return ranges;
        }

        DataTemplate SourceHeader()
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(241, 243, 246)));
            border.SetValue(Border.PaddingProperty, new Thickness(9, 5, 9, 5));
            var title = new FrameworkElementFactory(typeof(TextBlock));
            title.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            title.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
            title.SetValue(MaxWidthProperty, 560.0);
            title.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            title.SetBinding(ToolTipProperty, new Binding("Name.Caption"));

            var name = new FrameworkElementFactory(typeof(Run));
            name.SetBinding(Run.TextProperty, new Binding("Name.Name") { Mode = BindingMode.OneWay });
            name.SetValue(Run.FontWeightProperty, FontWeights.SemiBold);
            title.AppendChild(name);
            var kind = new FrameworkElementFactory(typeof(Run));
            kind.SetBinding(Run.TextProperty, new Binding("Name.Kind") { StringFormat = "  {0}", Mode = BindingMode.OneWay });
            kind.SetValue(Run.ForegroundProperty, Brushes.DimGray);
            title.AppendChild(kind);
            border.AppendChild(title);
            return new DataTemplate { VisualTree = border };
        }

        Border BuildSourceAffixToolbar()
        {
            var form = new WrapPanel();
            var source = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
            source.Children.Add(new Label {
                Content = "Source View", Target = affixSource, Padding = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            AutomationProperties.SetName(affixSource, "Source View");
            affixSource.SetBinding(ToolTipProperty, new Binding("SelectedItem.Caption") {
                Source = affixSource
            });
            source.Children.Add(affixSource);
            form.Children.Add(source);

            var inputs = new FrameworkElementFactory(typeof(WrapPanel));
            SheetAffixControls.AppendInputs(inputs);
            inputs.AppendChild(SheetAffixControls.UpdateNameButton((sender, args) =>
            {
                var selected = ((FrameworkElement)sender).DataContext as SourceAffixEditor;
                if (selected != null) UpdateNames(selected);
            }));
            var content = new ContentControl {
                ContentTemplate = new DataTemplate { VisualTree = inputs },
                Margin = new Thickness(0, 0, 0, 3)
            };
            content.SetBinding(ContentControl.ContentProperty, new Binding("SelectedItem") { Source = affixSource });
            content.PreviewKeyDown += (sender, args) =>
            {
                var selected = content.Content as SourceAffixEditor;
                if (args.Key != Key.Enter || !(args.OriginalSource is TextBox) || selected == null) return;
                args.Handled = true;
                UpdateNames(selected);
            };
            form.Children.Add(content);
            return new Border {
                Background = new SolidColorBrush(Color.FromRgb(241, 243, 246)),
                Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 8),
                Visibility = Visibility.Collapsed, Child = form
            };
        }

        void UpdateAffixSources()
        {
            var sources = rows.Select(row => row.SourceViewId).Distinct().Select(id => sourceGroups[id]).ToArray();
            if (!affixSource.Items.Cast<SourceAffixEditor>().SequenceEqual(sources))
            {
                var selected = affixSource.SelectedItem as SourceAffixEditor;
                affixSource.ItemsSource = sources;
                affixSource.SelectedItem = sources.Contains(selected) ? selected : sources.FirstOrDefault();
            }
            sourceAffixToolbar.Visibility = sources.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        DataTemplate AffixBandTemplate()
        {
            return SheetAffixControls.BandTemplate("Name.", (sender, args) =>
            {
                var range = ((FrameworkElement)sender).DataContext as AffixRange;
                if (range != null) EditAffixRange(range);
            }, (sender, args) =>
            {
                var range = ((FrameworkElement)sender).DataContext as AffixRange;
                if (range != null && CommitPendingEdit())
                    ChangeAffixes(range, Array.Empty<SheetViewRequest>(), null, null);
            });
        }

        void EditAffixRange(AffixRange range)
        {
            if (!CommitPendingEdit()) return;
            var source = sourceGroups[range.Rows[0].SourceViewId];
            SheetViewRequest[] targets = null;
            string value = SheetAffixControls.EditRange(this, source.Caption, range.IsPrefix, range.Value, range.First, range.Last,
                (from, to) => FindAffixTargets(source.Id, from, to, out targets));
            if (value != null)
                ChangeAffixes(range, targets, range.IsPrefix ? value : null, range.IsPrefix ? null : value);
        }

        string FindAffixTargets(ElementId id, string fromText, string toText, out SheetViewRequest[] targets)
        {
            targets = null;
            SheetGridHistory.Renumber(grid);
            var items = SourceRows(id);
            if (items.Length == 0) return "Add a row to this source group first.";
            int first = Math.Min(items[0].RowNumber, items[items.Length - 1].RowNumber);
            int last = Math.Max(items[0].RowNumber, items[items.Length - 1].RowNumber);
            int from, to;
            if (!Int32.TryParse(fromText, out from) || !Int32.TryParse(toText, out to) ||
                from < first || to > last || from > to)
                return "Choose a range within this source group (No. " + first + "\u2013" + last + ").";
            targets = items.Where(row => row.RowNumber >= from && row.RowNumber <= to).ToArray();
            return null;
        }

        void EnableMissingAffixesNoticeDismissal()
        {
            AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler((sender, args) =>
            {
                if (validation.Visibility != Visibility.Visible || validation.Text != MissingAffixesNotice ||
                    ReferenceEquals(args.OriginalSource, validation)) return;
                validation.Visibility = Visibility.Collapsed;
                validation.Text = "";
            }), true);
        }

        void UpdateNames(SourceAffixEditor form)
        {
            if (!CommitPendingEdit()) return;
            string prefix = String.IsNullOrWhiteSpace(form.PrefixInput) ? null : form.PrefixInput;
            string suffix = String.IsNullOrWhiteSpace(form.SuffixInput) ? null : form.SuffixInput;
            if (prefix == null && suffix == null)
            {
                ShowError(MissingAffixesNotice);
                return;
            }

            SheetViewRequest[] targets;
            string error = FindAffixTargets(form.Id, form.FromRow, form.ToRow, out targets);
            if (error != null)
            {
                ShowError(error);
                return;
            }

            form.PrefixInput = form.SuffixInput = "";
            validation.Visibility = Visibility.Collapsed;
            ChangeAffixes(null, targets, prefix, suffix);
        }

        void ChangeAffixes(AffixRange previous, SheetViewRequest[] targets, string prefix, string suffix)
        {
            var oldRows = previous == null ? Array.Empty<SheetViewRequest>() : previous.Rows;
            var snapshot = oldRows.Concat(targets).Distinct().Select(row => new { Row = row, row.Prefix, row.Suffix }).ToArray();
            foreach (var row in oldRows) SetAffix(row, previous.IsPrefix, "");
            foreach (var row in targets)
            {
                if (prefix != null) row.Prefix = prefix;
                if (suffix != null) row.Suffix = suffix;
            }
            if (!snapshot.Any(item => item.Prefix != item.Row.Prefix || item.Suffix != item.Row.Suffix)) return;
            history.Record(() =>
            {
                foreach (var item in snapshot)
                {
                    item.Row.Prefix = item.Prefix;
                    item.Row.Suffix = item.Suffix;
                }
            });
            RowsChanged();
            RevitTableLayout.RefreshWidths(grid);
        }

        sealed class SourceAffixEditor : SheetAffixInputs
        {
            readonly SheetViewTemplateOption view;

            internal SourceAffixEditor(SheetViewTemplateOption view) { this.view = view; }
            internal ElementId Id { get { return view.Id; } }
            public string Name { get { return view.Name; } }
            public string Kind { get { return view.Kind; } }
            public string Caption { get { return Name + "  " + Kind; } }
        }

        static string Affix(SheetViewRequest row, bool isPrefix) { return isPrefix ? row.Prefix : row.Suffix; }

        static void SetAffix(SheetViewRequest row, bool isPrefix, string value)
        {
            if (isPrefix) row.Prefix = value;
            else row.Suffix = value;
        }

        sealed class AffixRange
        {
            internal AffixRange(bool isPrefix, string value, int position, int first, int last, SheetViewRequest[] rows)
            {
                IsPrefix = isPrefix;
                Value = value;
                Position = position;
                First = Math.Min(first, last);
                Last = Math.Max(first, last);
                Rows = rows;
            }

            internal bool IsPrefix { get; private set; }
            internal int Position { get; private set; }
            internal int First { get; private set; }
            internal int Last { get; private set; }
            internal SheetViewRequest[] Rows { get; private set; }
            public string Value { get; private set; }
            public string Caption { get { return " | No. " + First + (First == Last ? "" : "\u2013" + Last); } }
        }

        sealed class AffixBand
        {
            internal AffixBand(AffixRange prefix, AffixRange suffix) { Prefix = prefix; Suffix = suffix; }
            public AffixRange Prefix { get; private set; }
            public AffixRange Suffix { get; private set; }
            public bool HasAffixes { get { return Prefix != null || Suffix != null; } }
        }

        sealed class AffixBandGrouping : GroupDescription
        {
            readonly Dictionary<SheetViewRequest, AffixBand> bands;
            internal AffixBandGrouping(Dictionary<SheetViewRequest, AffixBand> bands) { this.bands = bands; }

            public override object GroupNameFromItem(object item, int level, CultureInfo culture)
            {
                AffixBand band;
                return bands.TryGetValue((SheetViewRequest)item, out band) ? band : null;
            }
        }

        sealed class ViewNameColumn : DataGridTextColumn
        {
            static readonly IMultiValueConverter FormatName = new ViewNameConverter();

            protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
            {
                var element = (TextBlock)base.GenerateElement(cell, dataItem);
                var formatted = new MultiBinding { Converter = FormatName, Mode = BindingMode.OneWay };
                formatted.Bindings.Add(new Binding("Name"));
                formatted.Bindings.Add(new Binding("Prefix"));
                formatted.Bindings.Add(new Binding("Suffix"));
                element.SetBinding(TextBlock.TextProperty, formatted);
                return element;
            }
        }

        sealed class ViewNameConverter : IMultiValueConverter
        {
            public object Convert(object[] values, Type type, object parameter, CultureInfo culture)
            {
                return ComposeViewName(values[0] as string, values[1] as string, values[2] as string);
            }

            public object[] ConvertBack(object value, Type[] types, object parameter, CultureInfo culture)
            {
                throw new NotSupportedException();
            }
        }
    }
}
