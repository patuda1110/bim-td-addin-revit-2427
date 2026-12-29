using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;

namespace BimTd.Revit
{
    internal sealed partial class TDSheetWindow
    {
        static readonly Brush Rule = new SolidColorBrush(Color.FromRgb(212,218,225));
        static readonly Brush Surface = new SolidColorBrush(Color.FromRgb(245,247,249));
        static readonly Brush Highlight = new SolidColorBrush(Color.FromRgb(255,243,231));

        static FrameworkElement Drawing(string path,double width,double height,Brush color)
        {
            return new System.Windows.Shapes.Path { Data=Geometry.Parse(path), Stroke=color, StrokeThickness=1.55,
                Width=width, Height=height, Stretch=Stretch.Uniform, StrokeLineJoin=PenLineJoin.Round,
                StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round,
                VerticalAlignment=VerticalAlignment.Center, HorizontalAlignment=HorizontalAlignment.Center };
        }

        // The same compact button opens and closes its inline options without losing edits.
        static Button Disclosure(string name,FrameworkElement content,params FrameworkElement[] others)
        {
            content.Visibility=Visibility.Collapsed;
            var button=ActionButton(name,delegate
            {
                bool show=content.Visibility!=Visibility.Visible;
                foreach (var other in others) other.Visibility=Visibility.Collapsed;
                content.Visibility=show ? Visibility.Visible : Visibility.Collapsed;
            });
            button.Padding=new Thickness(9,0,9,0);
            var line=new StackPanel { Orientation=Orientation.Horizontal };
            var label=Label(name);
            label.Margin=new Thickness(0,0,8,0);
            line.Children.Add(label);
            var arrow=Drawing("M0,0 L4,4 L8,0",9,6,Muted);
            arrow.RenderTransformOrigin=new Point(.5,.5);
            line.Children.Add(arrow);
            button.Content=line;
            AutomationProperties.SetName(button,name);
            content.IsVisibleChanged+=delegate
            {
                arrow.RenderTransform=new RotateTransform(content.IsVisible ? 180 : 0);
                button.Background=content.IsVisible ? Highlight : Brushes.White;
            };
            button.Background=Brushes.White;
            button.BorderBrush=Rule;
            return button;
        }

        static Border OptionsStrip(FrameworkElement body)
        {
            return new Border { Child=body, Background=Surface, Padding=new Thickness(10,8,2,1),
                Margin=new Thickness(0,1,0,8), BorderBrush=Rule, BorderThickness=new Thickness(1) };
        }

        static StackPanel Field(string name,FrameworkElement control)
        {
            var row=new StackPanel { Orientation=Orientation.Horizontal };
            var label=Label(name);
            label.Margin=new Thickness(0,0,6,0);
            row.Children.Add(label);
            row.Children.Add(control);
            AutomationProperties.SetName(control,name);
            return row;
        }

        static void SearchBox(TextBox text,string label)
        {
            text.Height=28;
            text.Padding=new Thickness(8,0,26,0);
            text.BorderBrush=Rule;
            text.ToolTip=label;
            AutomationProperties.SetName(text,label);
        }
        static Grid SearchField(TextBox text,string hint)
        {
            SearchBox(text,hint);
            var container=new Grid { VerticalAlignment=VerticalAlignment.Top };
            container.Children.Add(text);
            var label=Label("Search...");
            label.Margin=new Thickness(9,0,0,0); label.Foreground=Muted;
            label.IsHitTestVisible=false;
            container.Children.Add(label);
            var icon=Drawing("M9,9 L14,14 M10,5 A5,5 0 1 1 0,5 A5,5 0 1 1 10,5",14,14,Muted);
            icon.IsHitTestVisible=false;
            icon.HorizontalAlignment=HorizontalAlignment.Right;
            icon.Margin=new Thickness(0,0,9,0);
            container.Children.Add(icon);
            var clear=ActionButton("",()=> { text.Clear(); text.Focus(); });
            clear.Width=25; clear.Height=25; clear.MinWidth=0; clear.Padding=new Thickness(0);
            clear.Margin=new Thickness(0,0,1,0);
            clear.HorizontalAlignment=HorizontalAlignment.Right;
            clear.Background=Brushes.Transparent;
            clear.BorderThickness=new Thickness(0);
            clear.ToolTip="Clear search";
            AutomationProperties.SetName(clear,"Clear search");
            clear.Content=Drawing("M0,0 L10,10 M10,0 L0,10",11,11,Muted);
            container.Children.Add(clear);
            Action refresh=delegate
            {
                bool blank=text.Text.Length==0;
                label.Visibility=blank && !text.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
                icon.Visibility=blank ? Visibility.Visible : Visibility.Collapsed;
                clear.Visibility=blank ? Visibility.Collapsed : Visibility.Visible;
            };
            text.TextChanged+=delegate { refresh(); };
            text.IsKeyboardFocusedChanged+=delegate { refresh(); };
            refresh();
            return container;
        }

        static Button IconButton(string name,string path,Action action=null)
        {
            var button=ActionButton("",action);
            button.ToolTip=name;
            AutomationProperties.SetName(button,name);
            button.Content=Drawing(path,15,15,Orange);
            button.Width=30;
            button.Padding=new Thickness(0);
            button.Margin=new Thickness(5,0,0,0);
            button.Background=Brushes.White;
            button.BorderBrush=Rule;
            return button;
        }

        void AddAction(ContextMenu menu,string label,Action action,string path=null)
        {
            var item=new MenuItem { Header=label };
            if (path!=null) item.Icon=Drawing(path,14,14,Orange);
            item.Click+=delegate
            {
                try { action(); }
                catch (Exception ex) { MessageBox.Show(this,ex.Message,Caption,MessageBoxButton.OK,MessageBoxImage.Warning); }
            };
            menu.Items.Add(item);
        }
        static void ShowMenu(Button button,ContextMenu menu)
        {
            menu.PlacementTarget=button;
            menu.Placement=PlacementMode.Bottom;
            menu.IsOpen=true;
        }
        void ProfileBar()
        {
            var brand=Drawing("M16,26 H2 V2 H17 L24,9 V14 M16,2 V10 H24 M7,14 H13 M10,21 H26 M21,16 L26,21 L21,26",26,26,Orange);
            var name=Label(TDExportLabels.Name);
            name.FontSize=20;
            name.FontWeight=FontWeights.SemiBold;
            name.Margin=new Thickness(8,0,0,0);
            DockIn(top,brand,Dock.Left);
            DockIn(top,name,Dock.Left);
            profiles.IsEditable=true;
            profiles.ToolTip="Select a profile and click Load, or enter a name and click Save.";
            RefreshProfiles();
            var actions=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right };
            actions.Children.Add(Field("Profile",profiles));
            var load=IconButton("Load profile","M0,11 V1 H6 L8,4 H15 V7 M0,14 L3,7 H17 L14,14 Z",LoadProfile);
            var save=IconButton("Save profile","M1,1 H12 L16,5 V16 H1 Z M5,1 V6 H11 V1 M5,16 V10 H12 V16",SaveProfile);
            var more=IconButton("Profile actions","M0,4 L5,9 L10,4");
            more.Content=Drawing("M0,2 L5,7 L10,2",11,7,Muted);
            more.Click+=delegate
            {
                var menu=new ContextMenu();
                AddAction(menu,"Import profile...",ImportProfile);
                AddAction(menu,"Export profile...",ExportProfile);
                ShowMenu(more,menu);
            };
            var addProfile=IconButton("New profile","M1,7 H13 M7,1 V13",delegate
            {
                profiles.SelectedIndex=-1;
                profiles.Text="";
                profiles.Focus();
                note.Text="Name this profile, then click Save to keep the current settings.";
            });
            var remove=IconButton("Delete profile","M1,4 H13 M4,4 V2 H10 V4 M2,4 L3,13 H11 L12,4 M5,6 V10 M9,6 V10",DeleteProfile);
            remove.IsEnabled=false;
            profiles.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler(delegate { remove.IsEnabled=profiles.Items.Contains(profiles.Text.Trim()); }));
            actions.Children.Add(addProfile);
            actions.Children.Add(load);
            actions.Children.Add(save);
            actions.Children.Add(remove);
            actions.Children.Add(more);
            top.Children.Add(actions);
            top.Margin=new Thickness(0,0,0,10);
        }
    }
}
