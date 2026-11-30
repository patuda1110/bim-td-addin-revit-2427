using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using NamingUtils = Autodesk.Revit.DB.NamingUtils;

namespace BimTd.Revit
{
    internal sealed class FamilyInPlaceOptions
    {
        internal string SourceLabel;
        internal string Name;
        internal FamilyBatchCategory Category;
        internal bool Duplicate;
    }

    internal sealed class FamilyInPlaceOptionsWindow : RevitToolWindow
    {
        private sealed class Fields
        {
            internal TextBox Name;
            internal ComboBox Category;
            internal CheckBox Duplicate;
        }

        private readonly List<Fields> fields = new List<Fields>();
        private readonly TextBlock error = new TextBlock
        {
            Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed
        };

        internal FamilyInPlaceOptionsWindow(IList<FamilyInPlaceOptions> options,
            IList<FamilyBatchCategory> categories, ISet<string> existingNames)
        {
            Title = "BIM TD - Convert In-Place";
            Width = 800;
            Height = Math.Min(530, 286 + (options.Count - 1) * 38);
            MinWidth = 650;
            MinHeight = 286;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(245, 246, 248));
            FontSize = 13;

            var root = new DockPanel { Margin = new Thickness(18) };
            Content = root;
            var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            heading.Children.Add(new TextBlock { Text = "Convert In-Place", FontSize = 21, FontWeight = FontWeights.SemiBold });
            heading.Children.Add(new TextBlock
            {
                Text = "Choose a name and category for each new family. Check Duplicate to keep the original in the same location.",
                Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0)
            });
            DockPanel.SetDock(heading, Dock.Top);
            root.Children.Add(heading);

            var footer = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            footer.Children.Add(error);
            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0)
            };
            var next = RevitButtonLayout.Center(new Button
            {
                Content = "Continue", Width = 90, Height = 32, IsDefault = true, Foreground = Brushes.White,
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(198, 90, 17))
            });
            next.Click += (_, __) => Confirm(options, existingNames);
            actions.Children.Add(next);
            actions.Children.Add(RevitButtonLayout.Center(new Button
            {
                Content = "Cancel", Width = 78, Height = 32, IsCancel = true, Margin = new Thickness(8, 0, 0, 0)
            }));
            footer.Children.Add(actions);
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            var form = new Grid { Margin = new Thickness(12) };
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var labels = new[] { "Model In-Place", "Family Name", "Category", "Duplicate" };
            for (int column = 0; column < labels.Length; column++)
                AddField(form, new TextBlock { Text = labels[column], FontWeight = FontWeights.SemiBold }, 0, column);

            foreach (var option in options)
            {
                int row = form.RowDefinitions.Count;
                form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var name = new TextBox
                {
                    Text = option.Name, Height = 29, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 0, 6, 0)
                };
                var category = new ComboBox
                {
                    ItemsSource = categories, DisplayMemberPath = "Name", SelectedItem = option.Category,
                    Height = 29, VerticalContentAlignment = VerticalAlignment.Center
                };
                var duplicate = new CheckBox { IsChecked = option.Duplicate, HorizontalAlignment = HorizontalAlignment.Center };
                AddField(form, new TextBlock
                {
                    Text = option.SourceLabel, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = option.SourceLabel
                }, row, 0);
                AddField(form, name, row, 1);
                AddField(form, category, row, 2);
                AddField(form, duplicate, row, 3);
                AutomationProperties.SetName(name, "Family Name for " + option.SourceLabel);
                AutomationProperties.SetName(category, "Category for " + option.SourceLabel);
                AutomationProperties.SetName(duplicate, "Duplicate " + option.SourceLabel);
                fields.Add(new Fields { Name = name, Category = category, Duplicate = duplicate });
            }

            root.Children.Add(new Border
            {
                Background = Brushes.White, BorderBrush = Brushes.Gainsboro, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4), Child = new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            });
        }

        private static void AddField(Grid form, FrameworkElement control, int row, int column)
        {
            control.Margin = new Thickness(0, row == 0 ? 0 : 8, column == 3 ? 0 : 12, 0);
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            form.Children.Add(control);
        }

        internal static bool IsValidFamilyName(string name)
        {
            return !String.IsNullOrWhiteSpace(name) && !name.EndsWith(".", StringComparison.Ordinal) &&
                name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && NamingUtils.IsValidName(name) &&
                !Regex.IsMatch(name, @"^(?:CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private void Confirm(IList<FamilyInPlaceOptions> options, ISet<string> existingNames)
        {
            var names = new HashSet<string>(existingNames, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < fields.Count; i++)
            {
                var row = fields[i];
                string name = row.Name.Text.Trim();
                if (!IsValidFamilyName(name))
                {
                    ShowError("Enter a valid family name for " + options[i].SourceLabel + ".", row.Name);
                    return;
                }
                if (!names.Add(name))
                {
                    ShowError("The family name “" + name + "” is already in use. Enter a different name.", row.Name);
                    return;
                }
                if (row.Category.SelectedItem == null)
                {
                    ShowError("Choose a category for " + options[i].SourceLabel + ".", row.Category);
                    return;
                }
            }

            for (int i = 0; i < fields.Count; i++)
            {
                options[i].Name = fields[i].Name.Text.Trim();
                options[i].Category = (FamilyBatchCategory)fields[i].Category.SelectedItem;
                options[i].Duplicate = fields[i].Duplicate.IsChecked == true;
            }
            DialogResult = true;
        }

        private void ShowError(string message, Control control)
        {
            error.Text = message;
            error.Visibility = Visibility.Visible;
            control.BringIntoView();
            control.Focus();
        }
    }
}
