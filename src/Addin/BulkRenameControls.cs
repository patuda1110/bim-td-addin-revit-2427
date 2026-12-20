using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace BimTd.Revit
{
    internal sealed class BulkRenameControls : WrapPanel
    {
        static readonly Brush PrefixAccent = new SolidColorBrush(Color.FromRgb(162, 70, 13));
        static readonly Brush SuffixAccent = new SolidColorBrush(Color.FromRgb(24, 91, 169));

        readonly TextBox find, replace, prefix, suffix;
        readonly Button preview;
        string previewPrefix = "", previewSuffix = "";

        internal BulkRenameControls(Button preview, double inputWidth)
        {
            this.preview = preview;
            find = AddInput("Find", inputWidth);
            replace = AddInput("Replace", inputWidth);
            prefix = AddInput("Add Prefix", inputWidth, PrefixAccent);
            suffix = AddInput("Add Suffix", inputWidth, SuffixAccent);
            Children.Add(preview);
            preview.IsEnabled = false;

            foreach (var input in new[] { find, replace, prefix, suffix })
            {
                input.TextChanged += (sender, args) => preview.IsEnabled =
                    find.Text.Length > 0 || prefix.Text.Length > 0 || suffix.Text.Length > 0;
                input.PreviewKeyDown += (sender, args) =>
                {
                    if (args.Key != Key.Enter) return;
                    if (preview.IsEnabled) preview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    args.Handled = true;
                };
            }
        }

        TextBox AddInput(string label, double width, Brush accent = null)
        {
            var field = new StackPanel { Orientation = Orientation.Horizontal };
            field.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center });
            var input = new TextBox
            {
                Tag = label, Width = width, Height = 32, Margin = new Thickness(0, 0, 9, 0),
                Padding = new Thickness(6, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center
            };
            if (accent != null) input.Foreground = accent;
            AutomationProperties.SetName(input, label);
            field.Children.Add(input);
            Children.Add(field);
            return input;
        }

        internal DataGridTextColumn NewNameColumn(string property, DataGridLength width)
        {
            return new NameColumn(this, property) { Width = width };
        }

        internal bool Matches(string name, bool matchCase)
        {
            return find.Text.Length > 0 && (name ?? "").IndexOf(find.Text,
                matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal string FamilyPreview(string name, bool matchCase, bool affixes)
        {
            name = name ?? "";
            if (find.Text.Length > 0)
                name = matchCase ? name.Replace(find.Text, replace.Text) : PatternBulkRename.Preview(name, find.Text, replace.Text, "", "");
            if (!affixes) return name;
            if (!name.StartsWith(prefix.Text, StringComparison.Ordinal)) name = prefix.Text + name;
            if (!name.EndsWith(suffix.Text, StringComparison.Ordinal)) name += suffix.Text;
            return name;
        }

        internal string PreviewName(string originalName)
        {
            return PatternBulkRename.Preview(originalName, find.Text, replace.Text, previewPrefix, previewSuffix);
        }

        internal void Connect(DataGrid grid, DataGridColumn nameColumn, Action applyPreview)
        {
            preview.Click += (sender, args) =>
            {
                if (!preview.IsEnabled || !grid.CommitEdit(DataGridEditingUnit.Cell, true)
                    || !grid.CommitEdit(DataGridEditingUnit.Row, true)) return;
                previewPrefix = prefix.Text;
                previewSuffix = suffix.Text;
                applyPreview();
                grid.Items.Refresh();
                RevitTableLayout.RefreshWidths(grid);
            };
            RevitTableLayout.EditOnDoubleClick(grid, nameColumn);
        }

        sealed class NameColumn : DataGridTextColumn
        {
            readonly BulkRenameControls controls;
            readonly string property;

            internal NameColumn(BulkRenameControls controls, string property)
            {
                this.controls = controls;
                this.property = property;
                Header = "New Name";
                SortMemberPath = property;
                Binding = new Binding(property) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged };
            }

            protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
            {
                var text = new NameText(controls.previewPrefix, controls.previewSuffix)
                {
                    Style = ElementStyle, ToolTip = "Double-click or press F2 to edit the new name."
                };
                text.SetBinding(NameText.NameValueProperty, new Binding(property) { Mode = BindingMode.OneWay });
                return text;
            }
        }

        sealed class NameText : TextBlock
        {
            internal static readonly DependencyProperty NameValueProperty = DependencyProperty.Register(
                "NameValue", typeof(string), typeof(NameText), new PropertyMetadata("", OnNameChanged));

            readonly string prefix, suffix;

            internal NameText(string prefix, string suffix)
            {
                this.prefix = prefix;
                this.suffix = suffix;
            }

            static void OnNameChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
            {
                var text = (NameText)sender;
                string name = (string)args.NewValue ?? "";
                int start = name.StartsWith(text.prefix, StringComparison.Ordinal) ? text.prefix.Length : 0;
                int end = name.Length - start >= text.suffix.Length && name.EndsWith(text.suffix, StringComparison.Ordinal)
                    ? name.Length - text.suffix.Length : name.Length;

                text.Inlines.Clear();
                if (start > 0) text.Inlines.Add(new Run(name.Substring(0, start)) { Foreground = PrefixAccent });
                if (end > start) text.Inlines.Add(new Run(name.Substring(start, end - start)));
                if (end < name.Length) text.Inlines.Add(new Run(name.Substring(end)) { Foreground = SuffixAccent });
            }
        }
    }
}
