using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using ElementId = Autodesk.Revit.DB.ElementId;

namespace BimTd.Revit
{
    internal static class SheetViewParameterGrid
    {
        const string ParameterPath = "Parameters[";
        const string SingleCellFormat = "BIMTD.SheetGrid.Cell";
        static readonly char[] ColumnSeparators = { '\t', '\r', '\n' };
        static readonly ConditionalWeakTable<DataGridColumn, Func<object, CellTarget>> ChoiceCells =
            new ConditionalWeakTable<DataGridColumn, Func<object, CellTarget>>();

        internal static TextBlock ExcelHint()
        {
            return new TextBlock {
                Text = "Paste one column from Excel, or copy a cell and paste its value into selected cells.",
                Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 9)
            };
        }

        internal static Button OpenExcelButton(Window owner, Action<string> showError)
        {
            var open = RevitButtonLayout.Center(new Button {
                Content = "Open Excel File\u2026", Height = 32, Padding = new Thickness(13, 0, 13, 0),
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 9)
            });
            open.Click += (sender, args) => {
                var picker = new OpenFileDialog {
                    Title = owner.Title, Filter = "Excel workbooks and CSV files|*.xlsx;*.xlsm;*.xlsb;*.xls;*.csv", CheckFileExists = true
                };
                if (picker.ShowDialog(owner) != true) return;
                try { using (Process.Start(new ProcessStartInfo(picker.FileName) { UseShellExecute = true })) { } }
                catch (Win32Exception error) { showError("The Excel file could not be opened. " + error.Message); }
            };
            return open;
        }

        internal static SheetViewParameterOption Choose(Window owner, string title, IEnumerable<SheetViewParameterOption> choices, bool primaryAdd = false)
        {
            var all = choices.ToArray();
            var dialog = Dialog(owner, title, 510, 415);
            var root = new DockPanel { Margin = new Thickness(16) };
            dialog.Content = root;
            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            header.Children.Add(new TextBlock { Text = "Add Parameter", FontSize = 18, FontWeight = FontWeights.SemiBold });
            var search = new TextBox { Height = 29, Margin = new Thickness(0, 9, 0, 0), ToolTip = "Search by parameter name",
                VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(5, 0, 5, 0) };
            AutomationProperties.SetName(search, "Search parameters");
            header.Children.Add(search);
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);

            var actions = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 9, 0, 0) };
            var cancel = ModalButton("Cancel");
            cancel.IsCancel = true;
            DockPanel.SetDock(cancel, Dock.Right);
            actions.Children.Add(cancel);
            var add = RevitButtonLayout.IconAction(RevitButtonLayout.AddGlyph, "", "Add", "Add the selected parameter.", primaryAdd);
            add.Height = 29;
            add.IsDefault = true;
            add.IsEnabled = false;
            add.Margin = new Thickness(0, 0, 7, 0);
            DockPanel.SetDock(add, Dock.Right);
            actions.Children.Add(add);
            var hint = new TextBlock { Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 7, 0) };
            actions.Children.Add(hint);
            DockPanel.SetDock(actions, Dock.Bottom);
            root.Children.Add(actions);

            var list = new ListBox { ItemsSource = all, DisplayMemberPath = "Name" };
            AutomationProperties.SetName(list, "Available parameters");
            root.Children.Add(list);
            search.TextChanged += (sender, args) => {
                var text = search.Text.Trim();
                list.ItemsSource = all.Where(item => item.Name.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0).ToArray();
            };
            list.SelectionChanged += (sender, args) => {
                var option = list.SelectedItem as SheetViewParameterOption;
                hint.Text = option == null ? "" : option.Hint;
                add.IsEnabled = option != null;
            };
            add.Click += (sender, args) => dialog.DialogResult = true;
            list.MouseDoubleClick += (sender, args) => {
                var source = args.OriginalSource as DependencyObject;
                if (source != null && list.SelectedItem != null && ItemsControl.ContainerFromElement(list, source) is ListBoxItem)
                    dialog.DialogResult = true;
            };
            dialog.Loaded += (sender, args) => search.Focus();
            return dialog.ShowDialog() == true ? list.SelectedItem as SheetViewParameterOption : null;
        }

        internal static DataGridColumn AddColumn(DataGrid grid, SheetViewParameterOption option, bool restrictToSource = false)
        {
            var path = ParameterPath + option.Key + "]";
            if (grid.Columns.OfType<DataGridTextColumn>().Any(existing => BindingPath(existing) == path)) return null;
            var column = new ParameterColumn {
                Header = option.Name, Width = 140,
                Binding = new Binding(path) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.Explicit },
                SortMemberPath = path,
                Option = option,
                RestrictedParameter = restrictToSource ? option : null
            };
            if (restrictToSource)
            {
                var style = new Style(typeof(DataGridCell), grid.CellStyle);
                var unavailable = new DataTrigger {
                    Binding = new Binding("SourceViewId") { Converter = new SourceApplicability(option) }, Value = false
                };
                unavailable.Setters.Add(new Setter(UIElement.IsEnabledProperty, false));
                unavailable.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Gainsboro));
                style.Triggers.Add(unavailable);
                column.CellStyle = style;
            }
            grid.Columns.Add(column);
            return column;
        }

        internal static void RegisterChoice<TRow, TChoice>(DataGridColumn column, Func<TRow, TChoice> selected,
            Func<TRow, IEnumerable<TChoice>> choices, Func<TChoice, string> label, Action<TRow, TChoice> set,
            Func<TRow, Action> restore = null, Predicate<TRow> canEdit = null) where TRow : class
        {
            ChoiceCells.Add(column, item => {
                var row = item as TRow;
                if (row == null || (canEdit != null && !canEdit(row))) return null;
                var previous = selected(row);
                return new CellTarget {
                    Value = label(previous), Read = () => label(selected(row)),
                    Restore = restore == null ? new Action(() => set(row, previous)) : restore(row),
                    Write = text => {
                        foreach (var choice in choices(row))
                        {
                            if (!String.Equals(label(choice), text.Trim(), StringComparison.CurrentCultureIgnoreCase)) continue;
                            set(row, choice);
                            return true;
                        }
                        return false;
                    }
                };
            });
        }

        internal static void EnableEditing<TRow>(DataGrid grid, IList<TRow> rows, Func<TRow, TRow> newRow,
            SheetGridHistory history, Action updated, Action<string> showError, bool skipBlankClipboardRows = false) where TRow : class
        {
            grid.ClipboardCopyMode = DataGridClipboardCopyMode.ExcludeHeader;
            PreserveSelectionOnEdit(grid);
            CellTarget editing = null;
            var editSelection = Array.Empty<DataGridCellInfo>();
            bool valueEntered = false;
            Action stopObserving = null;
            grid.PreparingCellForEdit += (sender, args) =>
            {
                if (editSelection.Length == 0 && !(args.EditingElement is ISheetViewSearchEditor)) return;
                stopObserving = ObserveEditor(grid, args.EditingElement, () => valueEntered = true);
            };
            grid.BeginningEdit += (sender, args) =>
            {
                var current = new DataGridCellInfo(args.Row.Item, args.Column);
                editing = EditTarget(current);
                valueEntered = args.EditingEventArgs is TextCompositionEventArgs;
                editSelection = SelectedPeers(grid, current);
            };
            grid.CellEditEnding += (sender, args) =>
            {
                var before = editing;
                editing = null;
                if (stopObserving != null)
                {
                    stopObserving();
                    stopObserving = null;
                }
                if (args.EditAction != DataGridEditAction.Commit || before == null) return;
                string value = EditingText(args.EditingElement);
                bool valueChanged = value != (before.Value ?? "");
                if (editSelection.Length == 0 || value == null || (!valueChanged && !valueEntered))
                {
                    history.Record(() =>
                    {
                        if (before.Read() == before.Value) return false;
                        before.Restore();
                        return true;
                    });
                    return;
                }

                var changes = new List<Action>();
                if (valueChanged) changes.Add(before.Restore);
                ApplyToCells(grid, editSelection, value, changes, history, showError);
            };
            grid.AddHandler(CommandManager.PreviewExecutedEvent, new ExecutedRoutedEventHandler((sender, args) =>
            {
                if (args.Command != ApplicationCommands.Copy || args.OriginalSource is TextBoxBase || grid.SelectedCells.Count != 1) return;
                var cell = EditTarget(grid.SelectedCells[0]);
                if (cell == null) return;
                args.Handled = true;
                try
                {
                    var data = new DataObject();
                    data.SetData(SingleCellFormat, cell.Value ?? "");
                    data.SetData(DataFormats.UnicodeText, cell.Value ?? "");
                    Clipboard.SetDataObject(data, true);
                }
                catch (ExternalException) { showError("The clipboard is in use. Try copying again."); }
            }));

            Action<string, string, DataGridCellInfo, DataGridCellInfo[]> paste = (text, single, cell, selected) =>
                PasteColumn(grid, rows, newRow, history, updated, showError, text, single, cell, selected, skipBlankClipboardRows);
            // The default TextBox command raises Pasting even when its editor owns keyboard focus.
            DataObject.AddPastingHandler(grid, (sender, args) =>
            {
                if (args.IsDragDrop) return;
                var single = args.DataObject.GetData(SingleCellFormat, false) as string;
                var text = args.DataObject.GetData(DataFormats.UnicodeText, true) as string;
                if (single == null && string.IsNullOrEmpty(text)) return;
                if (single == null && text.IndexOfAny(ColumnSeparators) < 0 && grid.SelectedCells.Count <= 1)
                {
                    List<string> values;
                    if (skipBlankClipboardRows && TryReadColumn(text, out values) && values.All(string.IsNullOrWhiteSpace))
                    {
                        args.CancelCommand();
                        args.Handled = true;
                    }
                    return;
                }
                var cell = grid.CurrentCell;
                var selection = grid.SelectedCells.ToArray();
                if (selection.Length <= 1 && single != null && single.IndexOfAny(ColumnSeparators) < 0 && args.OriginalSource is TextBoxBase) return;
                args.CancelCommand();
                args.Handled = true;
                grid.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => paste(text, single, cell, selection)));
            });
            grid.CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste, (sender, args) =>
            {
                try
                {
                    var data = Clipboard.GetDataObject();
                    var text = data == null ? null : data.GetData(DataFormats.UnicodeText, true) as string;
                    var single = data == null ? null : data.GetData(SingleCellFormat, false) as string;
                    if (single != null || !string.IsNullOrEmpty(text)) paste(text, single, grid.CurrentCell, grid.SelectedCells.ToArray());
                }
                catch (ExternalException)
                {
                    showError("The clipboard is in use. Try pasting again.");
                }
                args.Handled = true;
            }, (sender, args) =>
            {
                args.CanExecute = true;
                args.Handled = true;
            }));
        }

        static DataGridCellInfo[] SelectedPeers(DataGrid grid, DataGridCellInfo current)
        {
            return grid.SelectedCells.Count > 1 && grid.SelectedCells.Contains(current)
                ? grid.SelectedCells.Where(cell => !cell.Equals(current)).ToArray()
                : Array.Empty<DataGridCellInfo>();
        }

        internal static void ApplyChoiceEdit(DataGrid grid, DataGridCellInfo cell, string value,
            SheetGridHistory history, Action<string> showError, DataGridCellInfo[] peers = null)
        {
            if (EditTarget(cell) == null) return;
            var selection = peers ?? SelectedPeers(grid, cell);
            ApplyToCells(grid, new[] { cell }.Concat(selection), value, new List<Action>(), history, showError);
        }

        static void ApplyToCells(DataGrid grid, IEnumerable<DataGridCellInfo> cells, string value,
            List<Action> changes, SheetGridHistory history, Action<string> showError)
        {
            int skipped = 0;
            foreach (var cell in cells)
            {
                var target = EditTarget(cell);
                if (target != null && !WriteCell(target, value, changes)) skipped++;
            }
            RecordChanges(history, changes);
            if (changes.Count > 0)
                grid.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => RevitTableLayout.RefreshWidths(grid)));
            if (skipped > 0) ShowSkippedCells(showError, skipped);
        }

        internal static void EnableChoiceEditing(DataGrid grid, ComboBox editor, DataGridCellInfo cell,
            Func<string> readChoice, SheetGridHistory history, Action<string> showError)
        {
            DataGridCellInfo[] openingSelection = null;
            string appliedWhileOpen = null;

            editor.PreviewMouseLeftButtonDown += (sender, args) =>
            {
                if (!editor.IsDropDownOpen && Keyboard.Modifiers == ModifierKeys.None)
                    openingSelection = SelectedPeers(grid, cell);
            };
            editor.DropDownOpened += (sender, args) =>
            {
                if (openingSelection == null) openingSelection = SelectedPeers(grid, cell);
            };
            BindDropdownPick(editor, () =>
            {
                string value = readChoice();
                if (value != null && value != appliedWhileOpen)
                    ApplyChoiceEdit(grid, cell, value, history, showError, openingSelection);
            });
            editor.DropDownClosed += (sender, args) =>
            {
                openingSelection = null;
                appliedWhileOpen = null;
            };
            editor.IsKeyboardFocusWithinChanged += (sender, args) =>
            {
                if (!editor.IsKeyboardFocusWithin && !editor.IsDropDownOpen) openingSelection = null;
            };
            editor.SelectionChanged += (sender, args) =>
            {
                var target = EditTarget(cell);
                string value = readChoice();
                if (target == null || value == null || value == target.Value) return;
                ApplyChoiceEdit(grid, cell, value, history, showError, openingSelection);
                if (editor.IsDropDownOpen) appliedWhileOpen = value;
            };
        }

        static void PreserveSelectionOnEdit(DataGrid grid)
        {
            grid.PreviewMouseLeftButtonDown += (sender, args) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.None || grid.SelectedCells.Count < 2) return;
                var cell = RevitTableLayout.FindCell(args.OriginalSource as DependencyObject);
                if (cell == null || !cell.IsSelected || cell.IsEditing || cell.IsReadOnly) return;
                cell.Focus();
                grid.BeginEdit(args);
                args.Handled = true;
            };
        }

        static Action ObserveEditor(DataGrid grid, FrameworkElement editor, Action entered)
        {
            TextChangedEventHandler textChanged = (sender, args) => entered();
            editor.AddHandler(TextBoxBase.TextChangedEvent, textChanged);
            var combo = editor as ComboBox;
            if (combo == null) return () => editor.RemoveHandler(TextBoxBase.TextChangedEvent, textChanged);

            bool editing = true;
            Action accept = () =>
            {
                entered();
                // Update the combo's text/selection before committing its DataGrid binding.
                grid.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
                {
                    if (editing) grid.CommitEdit(DataGridEditingUnit.Cell, true);
                }));
            };
            var unbind = BindDropdownPick(combo, accept);
            var search = combo as ISheetViewSearchEditor;
            EventHandler searchAccepted = (sender, args) => accept();
            if (search != null) search.SearchChoiceAccepted += searchAccepted;
            return () =>
            {
                editing = false;
                editor.RemoveHandler(TextBoxBase.TextChangedEvent, textChanged);
                unbind();
                if (search != null) search.SearchChoiceAccepted -= searchAccepted;
            };
        }

        internal static Action BindDropdownPick(ComboBox combo, Action picked)
        {
            bool acceptedChoice = false;
            MouseButtonEventHandler chooseItem = (sender, args) =>
            {
                var item = ItemsControl.ContainerFromElement(combo, args.OriginalSource as DependencyObject);
                if (args.ChangedButton == MouseButton.Left && item is ComboBoxItem)
                    acceptedChoice = true;
            };
            KeyEventHandler chooseWithEnter = (sender, args) =>
            {
                if (combo.IsDropDownOpen && args.Key == Key.Enter) acceptedChoice = true;
            };
            EventHandler close = (sender, args) =>
            {
                if (!acceptedChoice) return;
                acceptedChoice = false;
                if (combo.SelectedIndex >= 0) picked();
            };
            combo.AddHandler(Mouse.PreviewMouseUpEvent, chooseItem, true);
            combo.AddHandler(Keyboard.PreviewKeyDownEvent, chooseWithEnter, true);
            combo.DropDownClosed += close;
            return () =>
            {
                combo.RemoveHandler(Mouse.PreviewMouseUpEvent, chooseItem);
                combo.RemoveHandler(Keyboard.PreviewKeyDownEvent, chooseWithEnter);
                combo.DropDownClosed -= close;
            };
        }

        static string EditingText(FrameworkElement editor)
        {
            var text = editor as TextBox;
            if (text != null) return text.Text;
            var search = editor as ISheetViewSearchEditor;
            if (search != null) return search.ChosenCaption;
            var choice = editor as ComboBox;
            return choice == null ? null : choice.Text;
        }

        internal static void FocusComboEditor(ComboBox editor, RoutedEventArgs args)
        {
            editor.ApplyTemplate();
            var input = editor.Template.FindName("PART_EditableTextBox", editor) as TextBox;
            if (input == null)
            {
                editor.Focus();
                return;
            }
            input.Focus();
            var typed = args as TextCompositionEventArgs;
            if (typed == null) input.SelectAll();
            else
            {
                input.Text = typed.Text == "\b" ? "" : typed.Text;
                input.Select(input.Text.Length, 0);
            }
        }

        static void PasteColumn<TRow>(DataGrid grid, IList<TRow> rows, Func<TRow, TRow> newRow, SheetGridHistory history, Action updated,
            Action<string> showError, string text, string single, DataGridCellInfo cell, DataGridCellInfo[] selection, bool skipBlankClipboardRows) where TRow : class
        {
            List<string> values = single == null ? null : new List<string> { single };
            if (values == null && !TryReadColumn(text, out values))
            {
                showError("Copy one column from Excel and paste it into the table.");
                return;
            }
            bool fillSelection = values.Count == 1 && selection.Length > 1;
            if (single == null && skipBlankClipboardRows) values.RemoveAll(string.IsNullOrWhiteSpace);
            if (values.Count == 0 || !grid.CommitEdit(DataGridEditingUnit.Cell, true)
                || !grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
            var changes = new List<Action>();
            int skipped = 0;
            if (fillSelection)
            {
                foreach (var selected in selection)
                    if (!WriteCell(EditTarget(selected), values[0], changes)) skipped++;
                FinishPaste(grid, history, updated, showError, changes, skipped);
                return;
            }

            var column = cell.Column;
            if (cell.Column == null && rows.Count == 0)
                column = grid.Columns.OfType<DataGridTextColumn>().FirstOrDefault(item => !item.IsReadOnly);
            if (column == null || (rows.Count > 0 && EditTarget(cell) == null))
            {
                showError("Select an editable cell before pasting.");
                return;
            }
            // Grid.Items reflects the visible order, including the Fast Views source groups.
            var items = grid.Items.OfType<TRow>().ToList();
            var first = cell.Item as TRow;
            int index = first == null ? 0 : items.IndexOf(first);
            if (index < 0) return;
            TRow lastWritable = null;
            foreach (var value in values)
            {
                bool append = index >= items.Count;
                var row = append ? newRow(lastWritable) : items[index];
                if (row == null)
                {
                    FinishPaste(grid, history, updated, showError, changes, skipped);
                    return;
                }
                var target = EditTarget(new DataGridCellInfo(row, column));
                if (!WriteCell(target, value, changes)) skipped++;
                else
                {
                    if (append)
                    {
                        rows.Add(row);
                        changes.Add(() => rows.Remove(row));
                    }
                    lastWritable = row;
                }
                index++;
            }
            FinishPaste(grid, history, updated, showError, changes, skipped);
        }

        static bool WriteCell(CellTarget target, string text, ICollection<Action> changes)
        {
            if (target == null || !target.Write(text)) return false;
            if (target.Read() != target.Value) changes.Add(target.Restore);
            return true;
        }

        static void RecordChanges(SheetGridHistory history, IList<Action> changes)
        {
            if (changes.Count > 0) history.Record(() => {
                for (int index = changes.Count - 1; index >= 0; index--) changes[index]();
            });
        }

        static void FinishPaste(DataGrid grid, SheetGridHistory history, Action updated, Action<string> showError, IList<Action> changes, int skipped)
        {
            RecordChanges(history, changes);
            RevitTableLayout.RefreshWidths(grid);
            updated();
            if (skipped > 0) ShowSkippedCells(showError, skipped);
        }

        static void ShowSkippedCells(Action<string> showError, int skipped)
        {
            showError("Skipped " + skipped + (skipped == 1 ? " cell that cannot accept this value." : " cells that cannot accept this value."));
        }

        static bool TryReadColumn(string text, out List<string> values)
        {
            values = new List<string>();
            int position = 0;
            do
            {
                values.Add(ReadCell(text, ref position));
                if (position >= text.Length) return true;
                if (text[position] == '\t') return false;
                if (text[position++] == '\r' && position < text.Length && text[position] == '\n') position++;
            } while (position < text.Length);
            return true;
        }

        static string ReadCell(string text, ref int position)
        {
            int start = position;
            if (start < text.Length && text[start] == '"')
                for (int cursor = start + 1; cursor < text.Length; cursor++)
                {
                    if (text[cursor] != '"') continue;
                    int end = cursor + 1;
                    if (end < text.Length && text[end] == '"')
                    {
                        cursor++;
                        continue;
                    }
                    if (end == text.Length || Array.IndexOf(ColumnSeparators, text[end]) >= 0)
                    {
                        position = end;
                        return text.Substring(start + 1, cursor - start - 1).Replace("\"\"", "\"");
                    }
                    break;
                }
            position = text.IndexOfAny(ColumnSeparators, start);
            if (position < 0) position = text.Length;
            return text.Substring(start, position - start);
        }

        static ComboBox ParameterEditor(SheetViewParameterOption option)
        {
            var suggestions = option.SuggestedValues.Select(value => new SheetViewSearchChoice<string>(value, value)).ToArray();
            ComboBox editor;
            if (suggestions.Length == 0)
            {
                editor = new ComboBox { IsEditable = true, IsTextSearchEnabled = false, StaysOpenOnEdit = true,
                    MaxDropDownHeight = 32, VerticalContentAlignment = VerticalAlignment.Center };
                editor.Items.Add(new ComboBoxItem { Content = "Empty", Foreground = Brushes.Gray, IsEnabled = false, Focusable = false });
            }
            else
                editor = new SheetViewSearchCombo<string>(suggestions) { AllowCustomText = true,
                    AutoSelectSingleMatch = option.HasNamedChoices, MaxDropDownHeight = 280 };
            editor.ToolTip = option.Hint;
            AutomationProperties.SetName(editor, option.Name);
            return editor;
        }

        static CellTarget TextCellTarget(DataGridCellInfo cell)
        {
            var column = cell.Column as DataGridTextColumn;
            if (!cell.IsValid || column == null || column.IsReadOnly || cell.Item == null) return null;
            var restricted = column as ParameterColumn;
            var view = cell.Item as SheetViewRequest;
            if (restricted != null && restricted.RestrictedParameter != null &&
                (view == null || !restricted.RestrictedParameter.AppliesTo(view.SourceViewId))) return null;
            var path = BindingPath(column);
            if (string.IsNullOrEmpty(path)) return null;
            if (path.StartsWith(ParameterPath, StringComparison.Ordinal) && path.EndsWith("]", StringComparison.Ordinal))
            {
                var row = cell.Item as ISheetViewParameterRow;
                if (row == null) return null;
                var key = path.Substring(ParameterPath.Length, path.Length - ParameterPath.Length - 1);
                var option = restricted == null ? null : restricted.ChoicesFor(row);
                return TextTarget(() => row.Parameters[key], text => {
                    if (option != null) row.Parameters.UseOption(option);
                    row.Parameters[key] = text;
                    if (option != null) option.AddSuggestedValue(text);
                });
            }
            var property = cell.Item.GetType().GetProperty(path);
            if (property == null || property.PropertyType != typeof(string) || property.GetSetMethod() == null) return null;
            return TextTarget(() => (string)property.GetValue(cell.Item, null), text => property.SetValue(cell.Item, text, null));
        }

        static CellTarget EditTarget(DataGridCellInfo cell)
        {
            if (!cell.IsValid || cell.Column == null) return null;
            Func<object, CellTarget> choice;
            return ChoiceCells.TryGetValue(cell.Column, out choice) ? choice(cell.Item) : TextCellTarget(cell);
        }

        internal static string SortText(DataGridColumn column, ISheetViewParameterRow row)
        {
            var cell = EditTarget(new DataGridCellInfo(row, column));
            return cell == null ? null : cell.Value;
        }

        static CellTarget TextTarget(Func<string> read, Action<string> write)
        {
            string old = read();
            return new CellTarget { Value = old, Read = read,
                Write = text => { write(text); return true; }, Restore = () => write(old) };
        }

        static string BindingPath(DataGridTextColumn column)
        {
            var binding = column.Binding as Binding;
            return binding == null || binding.Path == null ? null : binding.Path.Path;
        }

        static Window Dialog(Window owner, string title, double width, double height)
        {
            return new Window {
                Owner = owner, Title = title.StartsWith("bimTD - ", StringComparison.Ordinal) ? title : "bimTD - " + title,
                Width = width, Height = height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, FontFamily = new FontFamily("Segoe UI"),
                FontSize = 13, Background = new SolidColorBrush(Color.FromRgb(246, 247, 249))
            };
        }

        static Button ModalButton(string caption)
        {
            return RevitButtonLayout.Center(new Button { Content = caption, MinWidth = 83, Height = 29 });
        }

        sealed class CellTarget
        {
            internal string Value;
            internal Func<string> Read;
            internal Func<string, bool> Write;
            internal Action Restore;
        }

        sealed class ParameterColumn : DataGridTextColumn
        {
            internal SheetViewParameterOption Option;
            internal SheetViewParameterOption RestrictedParameter;

            internal SheetViewParameterOption ChoicesFor(ISheetViewParameterRow row)
            {
                var view = row as SheetViewRequest;
                return Option.SourceChoices != null && view != null ? Option.SourceChoices(view.SourceViewId) : Option;
            }

            protected override FrameworkElement GenerateEditingElement(DataGridCell cell, object dataItem)
            {
                var row = (ISheetViewParameterRow)dataItem;
                var choices = ChoicesFor(row);
                row.Parameters.UseOption(choices);
                var editor = ParameterEditor(choices);
                editor.SetBinding(ComboBox.TextProperty, Binding);
                return editor;
            }

            protected override object PrepareCellForEdit(FrameworkElement editingElement, RoutedEventArgs args)
            {
                var editor = (ComboBox)editingElement;
                string original = editor.Text;
                FocusComboEditor(editor, args);
                return original;
            }

            protected override bool CommitCellEdit(FrameworkElement editingElement)
            {
                if (!base.CommitCellEdit(editingElement)) return false;
                var editor = (ComboBox)editingElement;
                editor.GetBindingExpression(ComboBox.TextProperty).UpdateSource();
                Option.AddSuggestedValue(editor.Text);
                return true;
            }
        }

        sealed class SourceApplicability : IValueConverter
        {
            readonly SheetViewParameterOption parameter;
            internal SourceApplicability(SheetViewParameterOption option) { parameter = option; }

            public object Convert(object value, Type targetType, object parameterValue, CultureInfo culture)
            {
                return parameter.AppliesTo(value as ElementId);
            }

            public object ConvertBack(object value, Type targetType, object parameterValue, CultureInfo culture)
            {
                return Binding.DoNothing;
            }
        }
    }
}
