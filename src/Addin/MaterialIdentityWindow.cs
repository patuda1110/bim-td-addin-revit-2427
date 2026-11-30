using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace BimTd.Revit
{
    internal sealed class MaterialIdentityWindow : Window
    {
        internal MaterialIdentityWindow(string materialName, IList<MaterialIdentityField> fields,
            Func<IList<MaterialIdentityField>, PatternActionResult> apply)
        {
            Title = "BIM TD - Pattern";
            Width = 590;
            Height = 580;
            MinWidth = 435;
            MinHeight = 330;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));

            var layout = new DockPanel { Margin = new Thickness(18) };
            Content = layout;
            var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            heading.Children.Add(new TextBlock { Text = "Identity Data", FontSize = 19, FontWeight = FontWeights.SemiBold });
            heading.Children.Add(new TextBlock { Text = materialName, TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromRgb(198, 90, 17)), FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 4, 0, 0) });
            DockPanel.SetDock(heading, Dock.Top);
            layout.Children.Add(heading);

            var footer = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Firebrick };
            footer.Children.Add(error);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var accept = RevitButtonLayout.Center(new Button { Content = "Apply", MinWidth = 82, Height = 32,
                Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromRgb(198, 90, 17)),
                Margin = new Thickness(0, 0, 8, 0), IsEnabled = false });
            var cancel = RevitButtonLayout.Center(new Button { Content = apply == null ? "Close" : "Cancel",
                MinWidth = 82, Height = 32, IsCancel = true });
            if (apply != null) actions.Children.Add(accept);
            actions.Children.Add(cancel);
            footer.Children.Add(actions);
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);

            Action update = () => accept.IsEnabled = apply != null && fields.Any(field => field.IsEditable && field.Value != field.OriginalValue);
            var form = new Grid { Margin = new Thickness(0, 0, 7, 0) };
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(145) });
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var scroll = new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            layout.Children.Add(scroll);

            foreach (var field in fields)
            {
                int row = form.RowDefinitions.Count;
                form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var label = new TextBlock { Text = field.Label, TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 8) };
                Grid.SetRow(label, row);
                form.Children.Add(label);

                bool editable = apply != null && field.IsEditable;
                Control editor;
                if (editable && field.Choices != null)
                {
                    var picker = new ComboBox { ItemsSource = field.Choices, DisplayMemberPath = "Label",
                        SelectedValuePath = "Value", SelectedValue = field.Value };
                    picker.SelectionChanged += (sender, args) =>
                    {
                        if (picker.SelectedValue == null) return;
                        field.Value = (string)picker.SelectedValue;
                        update();
                    };
                    editor = picker;
                }
                else
                {
                    var input = new TextBox { Text = field.Value, IsReadOnly = !editable,
                        Padding = new Thickness(6, 0, 6, 0) };
                    if (!editable)
                    {
                        input.Background = new SolidColorBrush(Color.FromRgb(239, 240, 242));
                        input.ToolTip = "This field is read-only.";
                    }
                    input.TextChanged += (sender, args) => { field.Value = input.Text; update(); };
                    editor = input;
                }
                editor.Height = 30;
                editor.Margin = new Thickness(0, 0, 0, 8);
                editor.VerticalContentAlignment = VerticalAlignment.Center;
                AutomationProperties.SetName(editor, field.Label);
                Grid.SetRow(editor, row);
                Grid.SetColumn(editor, 1);
                form.Children.Add(editor);
            }

            accept.Click += (sender, args) =>
            {
                if (!accept.IsEnabled) return;
                var result = apply(fields);
                if (result.Success) DialogResult = true;
                else { error.Text = result.Message; error.Margin = new Thickness(0, 0, 0, 8); }
            };
        }
    }
}
