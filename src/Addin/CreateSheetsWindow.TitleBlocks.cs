using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ElementId = Autodesk.Revit.DB.ElementId;

namespace BimTd.Revit
{
    internal sealed partial class CreateSheetsWindow
    {
        private const string TitleBlockHeader = "Title Block";
        private const string TitleBlockDropdownTrigger = "TitleBlockDropdownTrigger";
        private const double TitleBlockArrowWidth = 18;

        private TitleBlockPickerColumn TitleBlockColumn(IList<CreateSheetTitleBlock> titleBlocks)
        {
            double minimum = Math.Max(MeasureText(TitleBlockHeader) + 20,
                titleBlocks.Max(option => MeasureText(option.Name)) + TitleBlockArrowWidth + 20);
            return new TitleBlockPickerColumn(titleBlocks)
            {
                Header = TitleBlockHeader,
                MinWidth = minimum,
                Width = Math.Max(minimum, 250)
            };
        }

        private void EnableTitleBlockDropdown(TitleBlockPickerColumn column)
        {
            grid.PreviewTextInput += (sender, args) =>
            {
                var cell = RevitTableLayout.FindCell(args.OriginalSource as DependencyObject);
                if (cell == null || cell.Column != column || cell.IsEditing || cell.IsReadOnly || string.IsNullOrEmpty(args.Text)) return;
                args.Handled = grid.BeginEdit(args);
            };
            grid.PreviewMouseLeftButtonDown += (sender, args) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.None) return;
                var trigger = args.OriginalSource as Border;
                if (trigger == null || trigger.Name != TitleBlockDropdownTrigger) return;
                var cell = RevitTableLayout.FindCell(trigger);
                if (cell == null || cell.Column != column || cell.IsEditing || cell.IsReadOnly) return;
                args.Handled = true;
                if (!CommitGrid()) return;

                var clicked = new DataGridCellInfo(cell.DataContext, column);
                var selection = cell.IsSelected ? grid.SelectedCells.ToArray() : new[] { clicked };
                grid.CurrentCell = clicked;
                cell.Focus();
                foreach (var previous in grid.SelectedCells.Where(item => !selection.Contains(item)).ToArray())
                    grid.SelectedCells.Remove(previous);
                foreach (var selected in selection)
                    if (!grid.SelectedCells.Contains(selected)) grid.SelectedCells.Add(selected);

                if (grid.BeginEdit())
                {
                    var editor = cell.Content as ComboBox;
                    if (editor != null) editor.IsDropDownOpen = true;
                }
            };
        }

        private sealed class TitleBlockPickerColumn : DataGridColumn
        {
            private static readonly Geometry Arrow = Geometry.Parse("M0,0 L4,4 L8,0");
            private readonly IList<SheetViewSearchChoice<CreateSheetTitleBlock>> choices;
            private readonly TitleBlockCaption caption;

            internal TitleBlockPickerColumn(IList<CreateSheetTitleBlock> options)
            {
                choices = options.Select(option => new SheetViewSearchChoice<CreateSheetTitleBlock>(option, option.Name)).ToArray();
                caption = new TitleBlockCaption(options);
            }

            protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
            {
                var display = new DockPanel { LastChildFill = true };
                var arrow = new Path {
                    Data = Arrow, Stroke = SystemColors.ControlTextBrush, StrokeThickness = 1.2,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false
                };
                arrow.SetBinding(UIElement.VisibilityProperty, new Binding("IsMouseOver") {
                    Source = cell, Converter = new BooleanToVisibilityConverter()
                });
                var arrowSlot = new Border {
                    Name = TitleBlockDropdownTrigger, Width = TitleBlockArrowWidth, Background = Brushes.Transparent, Child = arrow
                };
                DockPanel.SetDock(arrowSlot, Dock.Right);
                display.Children.Add(arrowSlot);
                var text = new TextBlock {
                    Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                text.SetBinding(TextBlock.TextProperty, new Binding("TitleBlockTypeId") { Converter = caption });
                display.Children.Add(text);
                return display;
            }

            protected override FrameworkElement GenerateEditingElement(DataGridCell cell, object dataItem)
            {
                var row = (CreateSheetRow)dataItem;
                var editor = new SheetViewSearchCombo<CreateSheetTitleBlock>(choices) {
                    Margin = new Thickness(2), ToolTip = "Type to find a title block.",
                    SelectedItem = choices.FirstOrDefault(choice => choice.Value.Id.Equals(row.TitleBlockTypeId))
                };
                AutomationProperties.SetName(editor, TitleBlockHeader);
                return editor;
            }

            protected override object PrepareCellForEdit(FrameworkElement editingElement, RoutedEventArgs args)
            {
                var editor = (ComboBox)editingElement;
                var original = editor.Text;
                SheetViewParameterGrid.FocusComboEditor(editor, args);
                return original;
            }

            protected override bool CommitCellEdit(FrameworkElement editingElement)
            {
                if (!base.CommitCellEdit(editingElement)) return false;
                var editor = (SheetViewSearchCombo<CreateSheetTitleBlock>)editingElement;
                var choice = editor.ExactChoice();
                if (choice != null) ((CreateSheetRow)editor.DataContext).TitleBlockTypeId = choice.Value.Id;
                return true;
            }
        }

        private sealed class TitleBlockCaption : IValueConverter
        {
            private readonly Dictionary<ElementId, string> captions;

            internal TitleBlockCaption(IEnumerable<CreateSheetTitleBlock> options)
            {
                captions = options.ToDictionary(option => option.Id, option => option.Name);
            }

            public object Convert(object value, Type type, object parameter, CultureInfo culture)
            {
                var id = value as ElementId;
                string caption;
                return id != null && captions.TryGetValue(id, out caption) ? caption : "";
            }

            public object ConvertBack(object value, Type type, object parameter, CultureInfo culture)
            {
                return Binding.DoNothing;
            }
        }
    }
}
