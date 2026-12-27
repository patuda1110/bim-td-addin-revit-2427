using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ShapePath = System.Windows.Shapes.Path;

namespace BimTd.Revit
{
    internal sealed class HelpChatWindow : RevitToolWindow
    {
        const string ChooseTool = "Choose a tool to see how to use it.";
        const string ToolsInformation = "Tools Information";
        const string NoMatchingTool = "No matching bimTD tool found.";
        const string RequesterLabel = "Requested by (optional)";
        const string OpenFeedbackFolderLabel = "Open Feedback Folder";
        const string FeedbackAccessDigest = "sefSnpAQdV5Mn5Bm7Soo+zLMF/Gf6QSIOwZfJEQpU9A=";
        const string FeedbackNotice = "Feedback goes to the Feedback folder on this computer for internal use only.";
        static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(198, 90, 17));
        readonly string version, feedbackFolder;
        readonly TextBox question = Editor("Question", 68);
        readonly TextBox requester = Editor(RequesterLabel, 32);
        readonly TextBox description = Editor("Requested workflow", 107);
        readonly TextBlock answer = Text(string.Empty);
        readonly TextBlock guide = Text(string.Empty);
        readonly TextBlock feedbackReason = Text(NoMatchingTool);
        readonly TextBlock feedbackStatus = Text(string.Empty);
        readonly ListBox matches = new ListBox { DisplayMemberPath = "Location", MaxHeight = 180, BorderThickness = new Thickness(0) };
        readonly StackPanel toolBrowser = new StackPanel();
        readonly StackPanel feedback = new StackPanel { Visibility = Visibility.Collapsed };
        readonly Button ask = ActionButton("Ask");
        readonly Button newFeedback = ActionButton("New Feedback");
        readonly RotateTransform toolsArrowDirection = new RotateTransform();
        readonly Border resultsCard;
        string feedbackQuestion;

        internal HelpChatWindow(string version, string feedbackFolder = null)
        {
            this.version = version;
            this.feedbackFolder = feedbackFolder ?? HelpFeedback.Folder;
            Title = "bimTD - " + HelpCatalog.ToolName;
            Width = 670;
            Height = 630;
            MinWidth = 460;
            MinHeight = 440;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var layout = new DockPanel { Margin = new Thickness(20) };
            Content = layout;
            var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 12, 0, 0) };
            var close = ActionButton("Close");
            close.IsCancel = true;
            close.Margin = new Thickness(0);
            DockPanel.SetDock(close, Dock.Right);
            footer.Children.Add(close);
            var folderButton = ActionButton(OpenFeedbackFolderLabel);
            folderButton.Click += (sender, args) => OpenFeedbackFolder();
            footer.Children.Add(folderButton);
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);

            var body = new StackPanel();
            layout.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            body.Children.Add(toolBrowser);
            toolBrowser.Children.Add(new TextBlock { Text = HelpCatalog.ToolName, FontSize = 23, FontWeight = FontWeights.SemiBold });
            toolBrowser.Children.Add(Text("Ask what a bimTD tool does or describe a task in Vietnamese or English."));
            question.Margin = new Thickness(0, 9, 0, 8);
            toolBrowser.Children.Add(question);

            var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 9) };
            ask.IsEnabled = false;
            ask.Background = Accent;
            ask.Foreground = Brushes.White;
            ask.Click += (sender, args) => Ask();
            actions.Children.Add(ask);
            var browse = ActionButton(ToolsInformation);
            AutomationProperties.SetName(browse, ToolsInformation);
            var browseContent = new StackPanel { Orientation = Orientation.Horizontal };
            var browseLabel = Text(ToolsInformation);
            browseLabel.VerticalAlignment = VerticalAlignment.Center;
            browseContent.Children.Add(browseLabel);
            browseContent.Children.Add(new ShapePath {
                Data = Geometry.Parse("M1,2 L6,7 11,2"), Width = 12, Height = 9, Stroke = Accent, StrokeThickness = 1.5,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = toolsArrowDirection, RenderTransformOrigin = new Point(.5, .5)
            });
            browse.Content = browseContent;
            actions.Children.Add(browse);
            toolBrowser.Children.Add(actions);

            var results = new StackPanel { Margin = new Thickness(12) };
            answer.FontWeight = FontWeights.SemiBold;
            answer.Text = "Enter a question or open Tools Information.";
            results.Children.Add(answer);
            matches.Visibility = Visibility.Collapsed;
            matches.Margin = new Thickness(0, 5, 0, 0);
            AutomationProperties.SetName(matches, "Matching tools and ribbon locations");
            results.Children.Add(matches);
            guide.Margin = new Thickness(0, 7, 0, 0);
            guide.Visibility = Visibility.Collapsed;
            results.Children.Add(guide);
            resultsCard = new Border {
                Child = results, Background = Brushes.White, BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromRgb(216, 221, 227)), CornerRadius = new CornerRadius(5)
            };
            toolBrowser.Children.Add(resultsCard);
            browse.Click += (sender, args) => {
                if (resultsCard.Visibility == Visibility.Visible && ReferenceEquals(matches.ItemsSource, HelpCatalog.All))
                {
                    resultsCard.Visibility = Visibility.Collapsed;
                    toolsArrowDirection.Angle = 0;
                }
                else ShowTools(HelpCatalog.All, ChooseTool);
            };
            newFeedback.Margin = new Thickness(0, 10, 0, 0);
            newFeedback.HorizontalAlignment = HorizontalAlignment.Left;
            newFeedback.Click += (sender, args) => BeginFeedback(question.Text.Trim());
            toolBrowser.Children.Add(newFeedback);

            var feedbackHeader = new DockPanel();
            var back = RevitButtonLayout.Center(new Button {
                Width = 36, Height = 34, Padding = new Thickness(0), Margin = new Thickness(0, 0, 8, 0),
                ToolTip = "Back to Quick Search",
                Content = new ShapePath {
                    Data = Geometry.Parse("M8,3 L3,8 8,13 M3,8 H13"), Width = 16, Height = 16,
                    Stroke = Accent, StrokeThickness = 1.7, StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
                }
            });
            AutomationProperties.SetName(back, "Back");
            back.Click += (sender, args) => {
                feedbackStatus.Visibility = Visibility.Collapsed;
                CloseFeedback();
            };
            DockPanel.SetDock(back, Dock.Left);
            feedbackHeader.Children.Add(back);
            var feedbackHeading = Text("Feedback");
            feedbackHeading.FontSize = 23;
            feedbackHeading.FontWeight = FontWeights.SemiBold;
            feedbackHeading.VerticalAlignment = VerticalAlignment.Center;
            feedbackHeader.Children.Add(feedbackHeading);
            feedback.Children.Add(feedbackHeader);
            feedbackReason.Margin = new Thickness(0, 9, 0, 0);
            feedback.Children.Add(feedbackReason);
            feedback.Children.Add(new Label { Target = requester, Content = RequesterLabel, Padding = new Thickness(0, 7, 0, 3) });
            feedback.Children.Add(requester);
            feedback.Children.Add(new Label { Target = description, Content = "Requested workflow",
                Padding = new Thickness(0, 7, 0, 3) });
            feedback.Children.Add(Text("Describe what the tool should take as input, the steps it should automate, and the expected result."));
            description.Margin = new Thickness(0, 4, 0, 8);
            feedback.Children.Add(description);
            var feedbackNotice = Text(FeedbackNotice);
            feedbackNotice.Foreground = Brushes.DimGray;
            feedbackNotice.Margin = new Thickness(0, 0, 0, 8);
            feedback.Children.Add(feedbackNotice);
            var send = ActionButton("Send Feedback");
            send.HorizontalAlignment = HorizontalAlignment.Left;
            send.Click += (sender, args) => SubmitFeedback();
            feedback.Children.Add(send);
            body.Children.Add(feedback);
            feedbackStatus.Margin = new Thickness(0, 8, 0, 0);
            feedbackStatus.Visibility = Visibility.Collapsed;
            body.Children.Add(feedbackStatus);

            matches.SelectionChanged += (sender, args) => {
                var selected = matches.SelectedItem as HelpTool;
                guide.Text = selected == null ? string.Empty : selected.Guide;
                guide.Visibility = selected == null ? Visibility.Collapsed : Visibility.Visible;
            };
            question.TextChanged += (sender, args) => ask.IsEnabled = !String.IsNullOrWhiteSpace(question.Text);
            question.PreviewKeyDown += (sender, args) => {
                if (args.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control || !ask.IsEnabled) return;
                args.Handled = true;
                Ask();
            };
            Loaded += (sender, args) => question.Focus();
        }

        void Ask()
        {
            string value = question.Text.Trim();
            var found = HelpCatalog.Find(value);
            if (found.Count > 0) ShowTools(found, found.Count == 1 ? "Matching bimTD tool" : "Matching bimTD tools");
            else if (HelpCatalog.IsToolOverview(value)) ShowTools(HelpCatalog.All, ChooseTool);
            else
            {
                ShowTools(new HelpTool[0], NoMatchingTool);
                if (OfferFeedback()) BeginFeedback(value, true);
                else question.Focus();
            }
        }

        bool OfferFeedback()
        {
            var content = new StackPanel { Margin = new Thickness(20) };
            var prompt = CreatePrompt(HelpCatalog.ToolName, content);

            var heading = Text(NoMatchingTool);
            heading.FontSize = 16;
            heading.FontWeight = FontWeights.SemiBold;
            content.Children.Add(heading);
            var message = Text("If you'd like to suggest a tool, you can send feedback here.");
            message.Margin = new Thickness(0, 6, 0, 0);
            content.Children.Add(message);

            var ok = ActionButton("OK");
            ok.IsDefault = true;
            ok.IsCancel = true;
            ok.Click += (sender, args) => prompt.DialogResult = false;
            var suggest = ActionButton("New Feedback");
            suggest.Background = Accent;
            suggest.Foreground = Brushes.White;
            suggest.Margin = new Thickness(0);
            suggest.Click += (sender, args) => prompt.DialogResult = true;
            var actions = new StackPanel {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };
            actions.Children.Add(ok);
            actions.Children.Add(suggest);
            content.Children.Add(actions);
            return prompt.ShowDialog() == true;
        }

        void ShowTools(IReadOnlyList<HelpTool> tools, string title)
        {
            bool showOverview = title == ChooseTool;
            answer.Text = title;
            answer.Foreground = showOverview ? Accent : SystemColors.ControlTextBrush;
            toolsArrowDirection.Angle = showOverview ? 180 : 0;
            if (!ReferenceEquals(matches.ItemsSource, tools))
            {
                matches.ItemsSource = tools;
                matches.SelectedIndex = tools.Count == 0 ? -1 : 0;
            }
            matches.Visibility = tools.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            resultsCard.Visibility = Visibility.Visible;
            feedbackStatus.Visibility = Visibility.Collapsed;
        }

        void BeginFeedback(string text, bool showNoMatch = false)
        {
            feedbackQuestion = text;
            requester.Clear();
            description.Text = text;
            feedbackReason.Visibility = showNoMatch ? Visibility.Visible : Visibility.Collapsed;
            toolBrowser.Visibility = Visibility.Collapsed;
            feedback.Visibility = Visibility.Visible;
            feedbackStatus.Visibility = Visibility.Collapsed;
            feedback.BringIntoView();
            description.Focus();
            description.CaretIndex = description.Text.Length;
        }

        void CloseFeedback()
        {
            feedback.Visibility = Visibility.Collapsed;
            toolBrowser.Visibility = Visibility.Visible;
            newFeedback.Focus();
        }

        void SubmitFeedback()
        {
            try
            {
                string path = HelpFeedback.Save(feedbackFolder, requester.Text, feedbackQuestion, description.Text, version);
                CloseFeedback();
                SetStatus("Feedback submitted locally as " + Path.GetFileName(path), false);
            }
            catch (Exception ex) { SetStatus(ex.Message, true); }
        }

        void OpenFeedbackFolder()
        {
            try
            {
                if (!ConfirmFeedbackFolderAccess()) return;
                Directory.CreateDirectory(feedbackFolder);
                using (var explorer = Process.Start(new ProcessStartInfo(feedbackFolder) { UseShellExecute = true })) { }
            }
            catch (Exception ex) { SetStatus("Could not open the feedback folder. " + ex.Message, true); }
        }

        bool ConfirmFeedbackFolderAccess()
        {
            var content = new StackPanel { Margin = new Thickness(20) };
            var prompt = CreatePrompt(OpenFeedbackFolderLabel, content);
            content.Children.Add(Text(FeedbackNotice));

            var password = new PasswordBox {
                Height = 32, Padding = new Thickness(7, 0, 7, 0), VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(password, "Password");
            var plain = new TextBox {
                Height = password.Height, Padding = password.Padding, VerticalContentAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed, IsUndoEnabled = false
            };
            AutomationProperties.SetName(plain, "Password");
            var label = new Label { Content = "Password", Target = password, Padding = new Thickness(0, 10, 0, 4) };
            content.Children.Add(label);

            const string eye = "M1,9 Q10,-3 19,9 Q10,21 1,9 Z M13,9 A3,3 0 1 1 7,9 A3,3 0 1 1 13,9 Z";
            var showIcon = Geometry.Parse(eye);
            var hideIcon = Geometry.Parse(eye + " M3,2 L17,16");
            var icon = new ShapePath {
                Data = showIcon, Width = 20, Height = 18, Stroke = Accent, StrokeThickness = 1.6,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
            };
            var toggle = RevitButtonLayout.Center(new Button {
                Content = icon, Width = 34, Height = 32, Padding = new Thickness(0),
                Margin = new Thickness(6, 0, 0, 0), ToolTip = "Show password"
            });
            AutomationProperties.SetName(toggle, "Show password");
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(password);
            row.Children.Add(plain);
            Grid.SetColumn(toggle, 1);
            row.Children.Add(toggle);
            content.Children.Add(row);

            Action<bool> reveal = show => {
                if (show)
                {
                    plain.Text = password.Password;
                    password.Clear();
                    plain.CaretIndex = plain.Text.Length;
                }
                else
                {
                    password.Password = plain.Text;
                    plain.Clear();
                }
                password.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
                plain.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                label.Target = show ? (Control)plain : password;
                icon.Data = show ? hideIcon : showIcon;
                var hint = show ? "Hide password" : "Show password";
                toggle.ToolTip = hint;
                AutomationProperties.SetName(toggle, hint);
                label.Target.Focus();
                if (!show && EditingCommands.MoveToDocumentEnd.CanExecute(null, password))
                    EditingCommands.MoveToDocumentEnd.Execute(null, password);
            };
            toggle.Click += (sender, args) => reveal(plain.Visibility != Visibility.Visible);
            prompt.Closed += (sender, args) => { plain.Clear(); password.Clear(); };

            var error = Text("Incorrect password. Try again.");
            error.Foreground = Brushes.Firebrick;
            error.Margin = new Thickness(0, 6, 0, 0);
            error.Visibility = Visibility.Collapsed;
            content.Children.Add(error);
            password.PasswordChanged += (sender, args) => error.Visibility = Visibility.Collapsed;
            plain.TextChanged += (sender, args) => error.Visibility = Visibility.Collapsed;

            var confirm = ActionButton("OK");
            confirm.IsDefault = true;
            confirm.Click += (sender, args) => {
                if (plain.Visibility == Visibility.Visible) reveal(false);
                bool valid;
                using (var sha = System.Security.Cryptography.SHA256.Create())
                    valid = Convert.ToBase64String(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(password.Password))) == FeedbackAccessDigest;
                password.Clear();
                if (valid) prompt.DialogResult = true;
                else
                {
                    error.Visibility = Visibility.Visible;
                    password.Focus();
                }
            };
            var cancel = ActionButton("Cancel");
            cancel.IsCancel = true;
            cancel.Margin = new Thickness(0);
            var actions = new StackPanel {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };
            actions.Children.Add(confirm);
            actions.Children.Add(cancel);
            content.Children.Add(actions);
            prompt.Loaded += (sender, args) => password.Focus();
            return prompt.ShowDialog() == true;
        }

        Window CreatePrompt(string buttonName, StackPanel content)
        {
            return new Window {
                Title = "bimTD - " + buttonName, Owner = this, Width = 400,
                SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                FontFamily = FontFamily, FontSize = FontSize, Background = Background, Content = content
            };
        }

        void SetStatus(string message, bool error)
        {
            feedbackStatus.Text = message;
            feedbackStatus.Foreground = error ? Brushes.Firebrick : Brushes.DarkGreen;
            feedbackStatus.Visibility = Visibility.Visible;
            feedbackStatus.BringIntoView();
        }

        static TextBox Editor(string name, double height)
        {
            var editor = new TextBox { Height = height, Padding = new Thickness(7, 4, 7, 4),
                AcceptsReturn = height > 32, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            AutomationProperties.SetName(editor, name);
            return editor;
        }

        static TextBlock Text(string value) { return new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap }; }

        static Button ActionButton(string label)
        {
            return RevitButtonLayout.Center(new Button { Content = label, MinWidth = 92, Height = 34,
                Padding = new Thickness(13, 0, 13, 0), Margin = new Thickness(0, 0, 8, 0) });
        }
    }
}
