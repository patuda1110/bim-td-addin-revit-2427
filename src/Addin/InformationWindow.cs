using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BimTd.Revit
{
    internal sealed class InformationWindow : RevitToolWindow
    {
        readonly Func<CancellationToken, Version> publishedVersion;
        readonly Border notice;
        readonly TextBlock noticeHeading = new TextBlock { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        CancellationTokenSource request;

        internal InformationWindow(Version installed, Func<CancellationToken, Version> publishedVersion, string tabName = "bimTD")
        {
            this.publishedVersion = publishedVersion;
            Title = "bimTD - Information";
            Width = 410;
            MinWidth = 340;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            Background = SystemColors.WindowBrush;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;

            var body = new StackPanel { Margin = new Thickness(18) };
            body.Children.Add(new TextBlock { Text = "Version: " + DisplayVersion(installed), FontSize = 16, FontWeight = FontWeights.SemiBold });
            body.Children.Add(new TextBlock { Text = "Author: Tuan Dat Phan", Margin = new Thickness(0, 5, 0, 0) });

            var message = new StackPanel();
            System.Windows.Documents.TextElement.SetForeground(message, Brushes.Black);
            message.Children.Add(noticeHeading);
            message.Children.Add(new TextBlock {
                Text = "To install it, go to " + tabName + " → About → Update. You can keep using this version.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0)
            });
            notice = new Border {
                Child = message, Visibility = Visibility.Collapsed, Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 14, 0, 0), BorderThickness = new Thickness(3, 0, 0, 0),
                BorderBrush = new SolidColorBrush(Color.FromRgb(198, 90, 17)),
                Background = new SolidColorBrush(Color.FromRgb(255, 245, 235))
            };
            body.Children.Add(notice);
            body.Children.Add(RevitButtonLayout.Center(new Button {
                Content = "Close", IsCancel = true, MinWidth = 78, Height = 30,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0)
            }));
            Content = body;
            ContentRendered += Probe;
            Closed += (sender, args) => { if (request != null) request.Cancel(); };
        }

        static string DisplayVersion(Version version)
        {
            return version.Revision == 0 ? version.ToString(3) : version.ToString();
        }

        async void Probe(object sender, EventArgs args)
        {
            ContentRendered -= Probe;
            if (publishedVersion == null) return;
            using (var active = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
            {
                request = active;
                try
                {
                    var version = await Task.Run(() => publishedVersion(active.Token), active.Token);
                    if (version == null || active.IsCancellationRequested) return;
                    noticeHeading.Text = "bimTD " + DisplayVersion(version) + " is available.";
                    notice.Visibility = Visibility.Visible;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("bimTD release notice: " + ex.Message);
                }
                finally { request = null; }
            }
        }
    }
}
