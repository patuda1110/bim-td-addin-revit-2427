using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace BimTd.Revit
{
    // Public AdWindows presentation properties are optional and discovered per host version.
    internal sealed class RibbonColumnAlignment : IDisposable
    {
        readonly string tabName;
        internal RibbonColumnAlignment(string tabName = "bimTD") { this.tabName = tabName; }

        const double PanelGap = 8;
        readonly List<Action> restore = new List<Action>();
        readonly List<object> targets = new List<object>();
        readonly HashSet<Control> aligned = new HashSet<Control>();
        readonly HashSet<object> matchedTargets = new HashSet<object>();
        readonly HashSet<FrameworkElement> adjustedElements = new HashSet<FrameworkElement>();
        readonly Dictionary<object, Thickness> panelMargins = new Dictionary<object, Thickness>();
        readonly HashSet<object> matchedPanels = new HashSet<object>();
        FrameworkElement root;
        DateTime lastAttempt;
        bool orderPending = true;
        static bool IsAboutPanel(object source)
        {
            var title=Read(source, "Title");
            return Equals(title,"About") || Equals(title,"MCP");
        }

        internal void OrderMcpButtons()
        {
            if (!orderPending || root == null) return;
            orderPending = false;
            foreach (var tab in Items(Read(root, "Tabs")).Where(t => Equals(Read(t, "Title"), tabName)))
            foreach (var panel in Items(Read(tab, "Panels")))
            {
                var source = Read(panel, "Source");
                if (!IsAboutPanel(source)) continue;
                foreach (var row in Items(Read(source, "Items")))
                {
                    var items = Read(row, "Items") as IList;
                    if (items == null || items.Count != 5 || !Convert.ToString(Read(items[2], "Id")).EndsWith("BimTd.Status", StringComparison.Ordinal)
                        || !Convert.ToString(Read(items[4], "Id")).EndsWith("BimTd.Reload", StringComparison.Ordinal)) continue;
                    SwapRows(items);
                    restore.Add(() => SwapRows(items));
                }
            }
        }
        internal static void SwapRows(IList items)
        {
            var middle = items[2]; var bottom = items[4];
            items.RemoveAt(4); items.RemoveAt(2);
            items.Insert(2, bottom); items.Insert(4, middle);
        }
        internal void Apply()
        {
            var manager = AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Autodesk.Windows.ComponentManager",false)).FirstOrDefault(t=>t!=null);
            var ribbon = manager == null ? null : manager.GetProperty("Ribbon",BindingFlags.Public|BindingFlags.Static).GetValue(null,null);
            if (ribbon != null) Apply(ribbon);
        }
        internal void Apply(object ribbon)
        {
            foreach(var tab in Items(Read(ribbon,"Tabs")).Where(t=>Equals(Read(t,"Title"),tabName)))
            {
            OrderToolPanels(tab);
            TrackPanelSpacing(tab);
            foreach(var panel in Items(Read(tab,"Panels")))
            {
                var source = Read(panel, "Source");
                var items = Read(source, "Items");
                if (Equals(Read(source, "Title"), "Annotation")) OrderToolButtons(items as IList, "BimTd.EmptyTags", "BimTd.AnnotationOverlaps", "BimTd.AutoTagElevation");
                if (Equals(Read(source, "Title"), "Sheet")) OrderToolButtons(items as IList, "BimTd.ModifySheets", "BimTd.CreateSheets", "BimTd.CreateViewsFromSheets");
                var visible=Items(items).Where(i=>!Equals(Read(i,"IsVisible"),false)).ToArray();
                foreach(var item in visible)
                {
                var itemId = Convert.ToString(Read(item, "Id"));
                bool captionedTool = IsCaptionedTool(itemId);
                if(visible.Length!=1 && !captionedTool)continue;
                if(!IsRibbonButton(item)||Convert.ToString(Read(item,"Size"))!="Large")continue;
                var showText=item.GetType().GetProperty("ShowText");var orientation=item.GetType().GetProperty("Orientation");
                if(showText==null||!showText.CanWrite||orientation==null||!orientation.CanWrite||!orientation.PropertyType.IsEnum)continue;
                var layoutDirection = captionedTool ? "Vertical" : "Horizontal";
                if(!Enum.GetNames(orientation.PropertyType).Contains(layoutDirection))continue;
                SaveAndSet(item,showText,captionedTool);
                SaveAndSet(item,orientation,Enum.Parse(orientation.PropertyType,layoutDirection));
                if (!targets.Contains(item)) targets.Add(item);
                }
            }
            }
            root=ribbon as FrameworkElement;
            if (root != null && (targets.Count > 0 || panelMargins.Count > 0))
            {
                WatchLayout();
                AlignRealizedControls();
            }
        }
        static bool IsCaptionedTool(string id)
        {
            return id.EndsWith("BimTd.SelectElements", StringComparison.Ordinal)
                || id.EndsWith("BimTd.PatternDefinitions", StringComparison.Ordinal)
                || id.EndsWith("BimTd.ModelClash", StringComparison.Ordinal)
                || IsCompactTool(id);
        }

        static bool IsCompactTool(string id)
        {
            return id.EndsWith("BimTd.ConvertInPlace", StringComparison.Ordinal)
                || id.EndsWith("BimTd.CreateFamilies", StringComparison.Ordinal)
                || id.EndsWith("BimTd.ModifyFamilies", StringComparison.Ordinal)
                || id.EndsWith("BimTd.EmptyTags", StringComparison.Ordinal)
                || id.EndsWith("BimTd.AutoTagElevation", StringComparison.Ordinal)
                || id.EndsWith("BimTd.AnnotationOverlaps", StringComparison.Ordinal)
                || id.EndsWith("BimTd.CreateSheets", StringComparison.Ordinal)
                || id.EndsWith("BimTd.TDSheet", StringComparison.Ordinal)
                || id.EndsWith("BimTd.ModifySheets", StringComparison.Ordinal)
                || id.EndsWith("BimTd.CreateViewsFromSheets", StringComparison.Ordinal)
                || id.EndsWith("BimTd.Chatbot", StringComparison.Ordinal);
        }

        void OrderToolButtons(IList items, string firstId, string secondId, string thirdId)
        {
            if (items == null || items.IsReadOnly || items.IsFixedSize) return;

            Func<string, object> find = id => Items(items).FirstOrDefault(item =>
                Convert.ToString(Read(item, "Id")).EndsWith(id, StringComparison.Ordinal));
            var first = find(firstId);
            var second = find(secondId);
            var third = find(thirdId);
            if (first == null || second == null || third == null) return;

            MoveBefore(items, second, third);
            MoveBefore(items, first, second);
        }

        void OrderToolPanels(object tab)
        {
            var panels = Read(tab, "Panels") as IList;
            if (panels == null || panels.IsReadOnly || panels.IsFixedSize) return;
            var sheet = Items(panels).FirstOrDefault(panel => Equals(Read(Read(panel, "Source"), "Title"), "Sheet"));
            if (sheet != null && panels.IndexOf(sheet) > 0) MoveBefore(panels, sheet, panels[0]);
            var annotation = Items(panels).FirstOrDefault(panel => Equals(Read(Read(panel, "Source"), "Title"), "Annotation"));
            int annotationIndex = sheet == null ? 0 : 1;
            if (annotation != null && panels.IndexOf(annotation) != annotationIndex)
                MoveBefore(panels, annotation, panels[annotationIndex]);
            var family = Items(panels).FirstOrDefault(panel => Equals(Read(Read(panel, "Source"), "Title"), "Family"));
            var selection = Items(panels).FirstOrDefault(panel => Equals(Read(Read(panel, "Source"), "Title"), "Selection"));
            var detection = Items(panels).FirstOrDefault(panel => Equals(Read(Read(panel, "Source"), "Title"), "Detection"));
            var help = Items(panels).FirstOrDefault(panel => Equals(Read(Read(panel, "Source"), "Title"), "Help"));
            var mcp = Items(panels).FirstOrDefault(panel => IsAboutPanel(Read(panel, "Source")));
            if (help != null && mcp != null) MoveBefore(panels, help, mcp);
            if (selection == null) return;
            if (mcp != null)
            {
                var afterDetection = help ?? mcp;
                if (detection != null) MoveBefore(panels, detection, afterDetection);
                MoveBefore(panels, selection, detection ?? afterDetection);
            }
            if (family != null) MoveBefore(panels, family, selection);
        }

        void MoveBefore(IList panels, object panel, object anchor)
        {
            int originalIndex = panels.IndexOf(panel);
            if (originalIndex + 1 == panels.IndexOf(anchor)) return;
            panels.Remove(panel);
            try { panels.Insert(panels.IndexOf(anchor), panel); }
            catch { panels.Insert(Math.Min(originalIndex, panels.Count), panel); throw; }
            restore.Add(() => {
                if (!panels.Contains(panel)) return;
                panels.Remove(panel);
                panels.Insert(Math.Min(originalIndex, panels.Count), panel);
            });
        }
        void TrackPanelSpacing(object tab)
        {
            if (panelMargins.Count > 0) return;
            var panels = Items(Read(tab, "Panels"))
                .Where(panel => !Equals(Read(panel, "IsVisible"), false) && !Equals(Read(panel, "IsFloating"), true)
                    && !String.IsNullOrEmpty(Convert.ToString(Read(Read(panel, "Source"), "Title"))))
                .ToArray();
            if (panels.Length < 2) return;

            for (int index = 0; index < panels.Length; index++)
                panelMargins.Add(panels[index], new Thickness(index == 0 ? 0 : PanelGap / 2, 0,
                    index == panels.Length - 1 ? 0 : PanelGap / 2, 0));

            var activated = tab.GetType().GetEvent("Activated");
            if (activated != null && activated.EventHandlerType == typeof(EventHandler))
            {
                EventHandler handler = (sender, args) =>
                {
                    if (root == null) return;
                    matchedPanels.Clear();
                    lastAttempt = DateTime.MinValue;
                    WatchLayout();
                };
                activated.AddEventHandler(tab, handler);
                restore.Add(() => activated.RemoveEventHandler(tab, handler));
            }
        }
        void WatchLayout()
        {
            root.LayoutUpdated -= OnLayout;
            root.LayoutUpdated += OnLayout;
        }
        void OnLayout(object sender,EventArgs args)
        {
            if((DateTime.UtcNow-lastAttempt).TotalMilliseconds<250)return;
            try { AlignRealizedControls(); }
            catch(Exception ex) { root.LayoutUpdated-=OnLayout;System.Diagnostics.Debug.WriteLine("bimTD icon alignment could not be applied: "+ex.Message); }
        }
        void AlignRealizedControls()
        {
            lastAttempt=DateTime.UtcNow;
            var activeTab=Read(root,"ActiveTab");
            if(activeTab!=null&&!Equals(Read(activeTab,"Title"),tabName))return;
            var pending=new Stack<DependencyObject>();pending.Push(root);int budget=12000;
            while(pending.Count>0&&budget-->0)
            {
                var node=pending.Pop();var control=node as ContentControl;
                var element = node as FrameworkElement;
                if (element != null && element.GetType().Name == "RibbonPanelControl")
                {
                    var panel = Read(element, "Panel");
                    Thickness inset;
                    if (panel != null && panelMargins.TryGetValue(panel, out inset))
                    {
                        if (adjustedElements.Add(element))
                        {
                            var margin = element.Margin;
                            SaveAndSet(element, typeof(FrameworkElement).GetProperty("Margin"),
                                new Thickness(margin.Left + inset.Left, margin.Top, margin.Right + inset.Right, margin.Bottom));
                        }
                        matchedPanels.Add(panel);
                    }
                }
                var target=control==null?null:targets.FirstOrDefault(t=>ReferenceEquals(t,control.Content)||ReferenceEquals(t,control.DataContext));
                if(target!=null&&control.GetType().FullName=="Autodesk.Windows.RibbonItemControl"&&aligned.Add(control))
                {
                    SaveAndSet(control,typeof(Control).GetProperty("VerticalContentAlignment"),VerticalAlignment.Center);
                    SaveAndSet(control,typeof(Control).GetProperty("HorizontalContentAlignment"),HorizontalAlignment.Center);
                    SaveAndSet(control,typeof(FrameworkElement).GetProperty("VerticalAlignment"),VerticalAlignment.Stretch);
                    CenterPanelView(control);
                    var id = Convert.ToString(Read(target,"Id"));
                    if(id.Contains("BimTd.Information") || IsCaptionedTool(id))
                        SizeToolImages(control, IsCompactTool(id) ? 32.0 : 40.0);
                    matchedTargets.Add(target);
                }
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)pending.Push(VisualTreeHelper.GetChild(node,i));
            }
            if(matchedTargets.Count>=targets.Count && matchedPanels.Count>=panelMargins.Count)root.LayoutUpdated-=OnLayout;
        }
        static bool IsRibbonButton(object item)
        {for(var type=item.GetType();type!=null;type=type.BaseType)if(type.FullName=="Autodesk.Windows.RibbonButton")return true;return false;}
        void CenterPanelView(DependencyObject control)
        {
            var ancestor=VisualTreeHelper.GetParent(control);
            for(int i=0;i<10&&ancestor!=null;i++)
            {
                var items=ancestor as ItemsControl;
                if(items!=null&&items.Name=="mRibbonPanelView")
                {
                    if(adjustedElements.Add(items))SaveAndSet(items,typeof(FrameworkElement).GetProperty("VerticalAlignment"),VerticalAlignment.Center);
                    break;
                }
                ancestor=VisualTreeHelper.GetParent(ancestor);
            }
        }
        void SizeToolImages(DependencyObject control, double size)
        {
            var nodes=new Stack<DependencyObject>();nodes.Push(control);int budget=1000;
            while(nodes.Count>0&&budget-->0)
            {
                var node=nodes.Pop();var image=node as Image;
                if(image!=null&&adjustedElements.Add(image))
                {
                    foreach(var name in new[]{"MaxWidth","MaxHeight","MinWidth","MinHeight","Width","Height"})SaveAndSet(image,typeof(FrameworkElement).GetProperty(name),size);
                    SaveAndSet(image,typeof(Image).GetProperty("Stretch"),Stretch.Uniform);
                }
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)nodes.Push(VisualTreeHelper.GetChild(node,i));
            }
        }
        void SaveAndSet(object instance,PropertyInfo property,object value)
        {
            var dependencyObject=instance as DependencyObject;
            var field=property.DeclaringType.GetField(property.Name+"Property",BindingFlags.Public|BindingFlags.Static|BindingFlags.FlattenHierarchy);
            var dependencyProperty=field==null?null:field.GetValue(null) as DependencyProperty;
            if(dependencyObject!=null&&dependencyProperty!=null)
            {
                var previous=dependencyObject.ReadLocalValue(dependencyProperty);
                var binding=BindingOperations.GetBindingBase(dependencyObject,dependencyProperty);
                restore.Add(()=>{if(binding!=null)BindingOperations.SetBinding(dependencyObject,dependencyProperty,binding);else if(previous==DependencyProperty.UnsetValue)dependencyObject.ClearValue(dependencyProperty);else dependencyObject.SetValue(dependencyProperty,previous);});
            }
            else {var previous=property.GetValue(instance,null);restore.Add(()=>property.SetValue(instance,previous,null));}
            property.SetValue(instance,value,null);
        }
        static object Read(object instance,string property){if(instance==null)return null;var p=instance.GetType().GetProperty(property);return p==null?null:p.GetValue(instance,null);}
        static IEnumerable<object> Items(object value){return value is IEnumerable?((IEnumerable)value).Cast<object>():Enumerable.Empty<object>();}
        public void Dispose()
        {
            if(root!=null)root.LayoutUpdated-=OnLayout;
            var errors=new List<Exception>();
            for(int i=restore.Count-1;i>=0;i--){try{restore[i]();}catch(Exception ex){errors.Add(ex);}}
            if(errors.Count>0)throw new AggregateException("Unable to restore bimTD icon alignment.",errors);
            restore.Clear();targets.Clear();aligned.Clear();matchedTargets.Clear();adjustedElements.Clear();
            panelMargins.Clear();matchedPanels.Clear();root=null;
        }
    }
}
