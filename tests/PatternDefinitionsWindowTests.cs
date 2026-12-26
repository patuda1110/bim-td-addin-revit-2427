using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BimTd.Revit;

class PatternDefinitionsWindowTests
{
    static int failures, tests;
    static object Member(object value, string field) { return value.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(value); }
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static void Test(string name, Action action) { tests++; try { action(); Console.WriteLine("PASS " + name); } catch (Exception ex) { failures++; Console.WriteLine("FAIL " + name + ": " + ex.GetBaseException().ToString()); } }
    static PatternDefinition Item(string id, string name, string key, bool system)
    { return new PatternDefinition { Id = id, Name = name, ClassKey = key, Group = key == "fill" ? "Drafting" : key == "style" ? "Line Styles" : "Line", InUse = id=="3102", Details = key == "fill" ? "1 grid" : key == "style" ? "Weight: 1 | Pattern: Solid" : "3 segments", Protected = system, ProtectedReason = system ? "Protected system definition" : "" }; }
    static IList<PatternDefinition> Records()
    { return new List<PatternDefinition> { Item("1101", "Solid fill", "fill", true), Item("1102", "Diagonal 45", "fill", false), Item("1103", "Crosshatch", "fill", false), Item("2101", "Dashed", "line", false),
        Item("-2000051", "<Thin Lines>", "style", true), Item("3102", "Detail Blue", "style", false), Item("3103", "Detail Red", "style", false) }; }
    static PatternDefinitionsWindow Window(IList<PatternDefinition> data, bool editable, Action<string> read, Action changed)
    {
        var window = new PatternDefinitionsWindow(key => { read(key); return data.Where(item => item.ClassKey == key).ToList(); },
            requests => { changed(); foreach (var request in requests) data.Single(item => item.Id == request.Id).Name = request.NewName; return new PatternActionResult { Success = true, Changed = requests.Count, Message = "Renamed" }; },
            selected => { changed(); foreach (var item in selected) data.Remove(data.Single(current => current.Id == item.Id)); return new PatternActionResult { Success = true, Changed = selected.Count, Message = "Deleted" }; }, editable);
        ((ComboBox)Member(window, "classes")).SelectedIndex = 2;
        return window;
    }
    static IList<PatternDefinition> Selected(DataGrid table)
    { return table.SelectedItems.Cast<object>().Select(item => (PatternDefinition)item.GetType().GetProperty("Definition").GetValue(item, null)).ToList(); }
    static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    { if (parent is T) yield return (T)parent; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(parent, i))) yield return child; }

    [STAThread]
    static int Main(string[] args)
    {
        Test("opening only lists one whitelisted Class and makes no edits", delegate {
            int edits = 0; var reads = new List<string>(); var data = Records();
            var window = new PatternDefinitionsWindow(key => { reads.Add(key); return data.Where(item => item.ClassKey == key).ToList(); },
                requests => { edits++; return new PatternActionResult(); }, selected => { edits++; return new PatternActionResult(); }, true);
            Check(reads.SequenceEqual(new[] { "style" }) && edits == 0, "Opening mutated or enumerated unrelated groups");
            var table = (DataGrid)Member(window, "table"); Check(table.Items.Count == 3, "Line Styles missing");
            Check(table.Columns.Last().CanUserResize, "Element ID must have an adjustable outer edge.");
            Check(!((TextBlock)Member(window, "selectedCount")).Text.Contains("Ctrl"), "Ctrl/Shift hint is still shown.");
            ((ComboBox)Member(window, "classes")).SelectedIndex = 1;
            Check(reads.SequenceEqual(new[] { "style", "line" }) && table.Items.Count == 1 && edits == 0, "Group switch did not scope definitions");
            Check(((ComboBox)Member(window, "classes")).Items.Cast<object>().Select(item => item.ToString()).SequenceEqual(new[] { "Line Styles", "Line Patterns", "Fill Patterns" }), "Native Additional Settings groups are incomplete");
        });
        Test("keyword typing retains caret and intentional text selection", delegate {
            var window = Window(Records(), true, key => { }, () => { }); var input = (TextBox)Member(window, "keyword");
            var baseline = new TextBox { Text = "DIA" }; baseline.Select(1, 0); baseline.SelectedText = "g";
            input.Text = "DIA"; input.Select(1, 0); input.SelectedText = "g";
            Check(input.Text == baseline.Text && input.SelectionLength == baseline.SelectionLength && input.CaretIndex == baseline.CaretIndex, "Search update changed ordinary textbox editing behavior");
            input.Text = "diagonal"; input.Select(2, 3);
            typeof(PatternDefinitionsWindow).GetMethod("ApplySearch", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(window, null);
            Check(input.SelectedText == "ago" && ((DataGrid)Member(window, "table")).Items.Count == 1, "Search lost manual selection or substring matching");
        });
        Test("Materials includes all definitions and supports an Identity Data editor", delegate {
            var materials = new[] {
                new PatternDefinition { Id = "411", ClassKey = PatternDefinitionPolicy.MaterialKey, Name = "Aluminium", Group = "Metal", Details = "Finish" },
                new PatternDefinition { Id = "412", ClassKey = PatternDefinitionPolicy.MaterialKey, Name = "Unused Trial", Group = "Wood" }
            };
            var reads = new List<string>();
            var window = new PatternDefinitionsWindow(key => {
                reads.Add(key);
                return key == PatternDefinitionPolicy.MaterialKey ? materials : Records().Where(item => item.ClassKey == key).ToArray();
            }, requests => new PatternActionResult(), selected => new PatternActionResult(), true,
                loadIdentity: material => new List<MaterialIdentityField>());
            var combo = (ComboBox)Member(window, "classes");
            combo.SelectedIndex = combo.Items.Count - 1;
            var table = (DataGrid)Member(window, "table");
            var identity = (Button)Member(window, "identityButton");
            Check(reads.SequenceEqual(new[] { "style", PatternDefinitionPolicy.MaterialKey }) && table.Items.Count == 2,
                "Materials should load on request and retain unused definitions");
            Check(table.Columns[2].Header.ToString() == "Class" && table.Columns[3].Header.ToString() == "Description",
                "Materials should display class and description");
            Check(!identity.IsEnabled, "Identity Data requires one selected material");
            table.SelectedIndex = 1;
            Check(identity.IsEnabled && ((Button)Member(window, "deleteButton")).Visibility == Visibility.Collapsed,
                "Selecting a material must enable Identity Data");
            ((TextBox)Member(window, "keyword")).Text = "metal";
            Check(table.Items.Count == 1, "Keyword should search the material class");

            var fields = new[] {
                new MaterialIdentityField("class", "Class", "Wood", true),
                new MaterialIdentityField("cost", "Cost", "0.00", true),
                new MaterialIdentityField("fixed", "Design Option", "Main Model", false)
            };
            IList<MaterialIdentityField> requested = null;
            var dialog = new MaterialIdentityWindow("Unused Trial", fields, edited => {
                requested = edited; return new PatternActionResult { Success = false, Message = "Mock apply." };
            });
            dialog.Show();
            dialog.UpdateLayout();
            var editors = Descendants<TextBox>((DependencyObject)dialog.Content).ToArray();
            var apply = Descendants<Button>((DependencyObject)dialog.Content).Single(item => Equals(item.Content, "Apply"));
            Check(!apply.IsEnabled && editors[2].IsReadOnly, "Unchanged values and read-only metadata are protected");
            editors[1].Text = "12.50";
            Check(apply.IsEnabled, "Editing a material field enables Apply");
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(requested != null && requested[1].Value == "12.50", "The Identity Data form sends the edited value");
            dialog.Close();
            window.Close();
        });
        Test("Pattern footer uses compact labeled icons for Delete, Undo and Close", delegate {
            var window = Window(Records(), true, key => { }, () => { });
            var rename = (Button)Member(window, "renameButton");
            Check(Equals(rename.Content, "Rename"), "Rename must retain its label.");
            var buttons = Descendants<Button>((Grid)window.Content).ToArray();
            var icons = new[] { "Delete", "Undo", "Close" }.Select(name => buttons.Single(button =>
                System.Windows.Automation.AutomationProperties.GetName(button) == name)).ToArray();
            Check(icons.All(button => button.Content is Image && button.Width == 40 && button.Height == 34
                && ToolTipService.GetShowOnDisabled(button) && !string.IsNullOrWhiteSpace(button.ToolTip as string)
                && button.VerticalContentAlignment == VerticalAlignment.Center
                && button.HorizontalContentAlignment == HorizontalAlignment.Center), "An icon is missing its tooltip or alignment.");
            Check(icons[1].ToolTip.ToString().Contains("Ctrl+Z") && icons[2].IsCancel, "Shortcut hints or Escape closing were lost.");
            window.Close();
        });
        Test("system definitions disable Rename and Delete", delegate {
            var window = Window(Records(), true, key => { }, () => { }); var table = (DataGrid)Member(window, "table");
            table.SelectedItems.Add(table.Items[0]);
            Check(!((Button)Member(window, "renameButton")).IsEnabled && !((Button)Member(window, "deleteButton")).IsEnabled, "Protected definition can be edited");
            table.SelectedItems.Clear(); table.SelectedItems.Add(table.Items[1]);
            Check(((Button)Member(window, "renameButton")).IsEnabled && ((Button)Member(window, "deleteButton")).IsEnabled && Selected(table)[0].Id == "1102", "Editable definition selection failed");
        });
        Test("Rename and Delete callbacks refresh only after successful explicit action", delegate {
            var data = Records(); int edits = 0; var window = Window(data, true, key => { }, () => edits++);
            var result = window.ApplyRename(new[] { new PatternRename { Id = "1102", ExpectedName = "Diagonal 45", NewName = "Diagonal A", ClassKey = "fill", Group = "Drafting" } });
            Check(result.Success && edits == 1 && data.Single(item => item.Id == "1102").Name == "Diagonal A", "Rename did not apply explicit mapping");
            result = window.ApplyDelete(new[] { data.Single(item => item.Id == "1103") });
            Check(result.Success && edits == 2 && ((DataGrid)Member(window, "table")).Items.Count == 2, "Delete did not refresh list");
            Check(((TextBlock)Member(window, "status")).Text == "", "Successful Delete left a generic status line.");
        });
        Test("Delete confirmation lists exact names and IDs with Cancel as default", delegate {
            var selected = new[] { Item("1102", "Diagonal 45", "fill", false), Item("1103", "Crosshatch", "fill", false) };
            var dialog = new PatternDefinitionsWindow.DeleteDialog(selected);
            var content = (Grid)dialog.Content; var buttons = Descendants<Button>(content).ToList();
            Check(buttons.Single(button => object.Equals(button.Content, "Cancel")).IsDefault && !buttons.Single(button => object.Equals(button.Content, "Delete")).IsDefault, "Enter can confirm destructive delete by default");
            Check(!dialog.Confirmed && Descendants<DataGrid>(content).Single().Items.Count == 2, "Confirmation started selected or omitted definitions");
            var confirm = buttons.Single(button => object.Equals(button.Content, "Delete"));
            var orange = confirm.Background as SolidColorBrush;
            Check(orange != null && orange.Color == Color.FromRgb(242,184,141) && ((SolidColorBrush)confirm.Foreground).Color == Colors.Black, "Delete confirmation requires a soft orange background and black text.");
            dialog.Close();
        });
        Test("read-only document disables all mutation callbacks", delegate {
            int edits = 0; var data = Records(); var window = Window(data, false, key => { }, () => edits++);
            var table = (DataGrid)Member(window, "table"); table.SelectedItems.Add(table.Items[1]);
            Check(!((Button)Member(window, "renameButton")).IsEnabled && !((Button)Member(window, "deleteButton")).IsEnabled, "Read-only buttons enabled");
            Check(!window.ApplyRename(new PatternRename[0]).Success && !window.ApplyDelete(new[] { data[1] }).Success && edits == 0, "Read-only callback executed");
        });
        Test("Delete result is compact with only the count and OK", delegate {
            var dialog = new PatternDefinitionsWindow.DeleteResultDialog(2, "style");
            Check(dialog.Width <= 400 && dialog.Height <= 200, "Success notification is too large.");
            Render(dialog, Path.Combine(Path.GetDirectoryName(args[0]), "pattern-delete-result-preview.png"), 360, 180);
            Check(!Descendants<DataGrid>((Grid)dialog.Content).Any(), "Success notification repeats the deleted-name table.");
            Check(Descendants<TextBlock>((Grid)dialog.Content).Any(text => text.Text == "Successfully deleted 2 line styles."), "Notification does not show deleted count and class.");
            Check(Descendants<Button>((Grid)dialog.Content).Single().Content.ToString() == "OK", "Notification must have just OK.");
            dialog.Close();
        });
        Test("Undo button and Ctrl Z restore deletion while text fields keep text Undo", delegate {
            var data = Records(); var undo = new Stack<Action>(); int calls = 0;
            var window = new PatternDefinitionsWindow(key => data.Where(item => item.ClassKey == key).ToList(),
                requests => new PatternActionResult(), selected => {
                    var removed = selected.ToList(); foreach (var item in removed) data.Remove(item);
                    undo.Push(() => { foreach (var item in removed) data.Add(item); });
                    return new PatternActionResult { Success = true, Changed = removed.Count, Message = "Deleted" };
                }, true, () => { calls++; undo.Pop()(); return new PatternActionResult { Success = true, Changed = 2, Message = "Undone" }; }, () => undo.Count > 0);
            ((ComboBox)Member(window, "classes")).SelectedIndex = 2;
            Check(!((Button)Member(window, "undoButton")).IsEnabled, "Undo starts enabled with no history.");
            var result = window.ApplyDelete(data.Where(item => item.ClassKey == "fill" && !item.Protected).ToList());
            Check(result.Success && ((DataGrid)Member(window, "table")).Items.Count == 1 && ((Button)Member(window, "undoButton")).IsEnabled, "Successful delete did not enable Undo.");
            Check(!window.HandleUndoShortcut(System.Windows.Input.Key.Z, System.Windows.Input.ModifierKeys.Control, true) && calls == 0, "Ctrl Z in a text field undoes model changes.");
            Check(window.HandleUndoShortcut(System.Windows.Input.Key.Z, System.Windows.Input.ModifierKeys.Control, false) && calls == 1, "Ctrl Z did not invoke Undo outside text fields.");
            Check(((DataGrid)Member(window, "table")).Items.Count == 3 && !((Button)Member(window, "undoButton")).IsEnabled, "Undo did not refresh restored definitions.");
            Check(((TextBlock)Member(window, "status")).Text == "", "Successful Undo left a status line.");
            Check(!Descendants<TextBlock>((Grid)window.Content).Any(text => text.Text.StartsWith("Definitions are project settings", StringComparison.Ordinal)), "Bottom project-settings note remains.");
            window.ApplyDelete(data.Where(item => item.ClassKey == "fill" && !item.Protected).ToList());
            ((Button)Member(window, "undoButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(calls == 2 && ((DataGrid)Member(window, "table")).Items.Count == 3, "Undo button failed to restore the next deletion.");
            window.Close();
        });
        Test("delete notice names each class with singular and plural counts", delegate {
            foreach (var key in new[] { "style", "line", "fill" })
                foreach (var amount in new[] { 1, 4 })
                {
                    var dialog = new PatternDefinitionsWindow.DeleteResultDialog(amount, key);
                    var noun = key == "style" ? "line style" : key == "line" ? "line pattern" : "fill pattern";
                    var expected = "Successfully deleted " + amount + " " + noun + (amount == 1 ? "." : "s.");
                    Check(Descendants<TextBlock>((Grid)dialog.Content).Any(text => text.Text == expected), "Wrong class or plural in " + expected);
                    dialog.Close();
                }
        });
        Test("all Pattern grids fill after manual column resizing and window layout", delegate {
            var data = Records().Where(item => item.ClassKey == "fill" && !item.Protected).ToList();
            var windows = new Window[] { Window(Records(), true, key => { }, () => { }),
                new PatternDefinitionsWindow.DeleteDialog(data),
                new PatternDefinitionsWindow.RenameDialog(data, requests => new PatternActionResult()) };
            foreach (var window in windows)
            {
                var content = (Grid)window.Content;
                content.Width = 1010; content.Height = 610;
                content.Measure(new Size(1010, 610)); content.Arrange(new Rect(0, 0, 1010, 610)); content.UpdateLayout();
                var grid = Descendants<DataGrid>(content).Single(); var id = grid.Columns.Last();
                Check(id.Header.ToString() == "Element ID" && id.CanUserResize, "The final Element ID column must support resizing.");
                // A header drag changes a resizable star column to a pixel width.
                foreach (var column in grid.Columns.Where(column => column.CanUserResize)) column.Width = new DataGridLength(column.Header.ToString() == "No." ? 48 : 140);
                foreach (var width in new[] { 1010, 1230, 840 })
                {
                    content.Width = width;
                    content.Measure(new Size(width, 610)); content.Arrange(new Rect(0, 0, width, 610)); content.UpdateLayout();
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(delegate { })); content.UpdateLayout();
                    Check(id.Width.IsAbsolute, "Manual resize converted the final ID column to a fixed width.");
                    Check(grid.ActualWidth - grid.Columns.Sum(column => column.ActualWidth) <= SystemParameters.VerticalScrollBarWidth + 3, "Trailing filler reappeared after manual resize and window layout.");
                }
                window.Close();
            }
        });
        Test("real header drags keep the last data column filling the viewport", delegate {
            var data=Records().Where(item=>item.ClassKey=="fill" && !item.Protected).ToList();
            foreach(var window in new Window[]{Window(Records(),true,key=>{},()=>{}),new PatternDefinitionsWindow.DeleteDialog(data),new PatternDefinitionsWindow.RenameDialog(data,requests=>new PatternActionResult())}) {
            var content = (Grid)window.Content;
            window.Show(); window.UpdateLayout();
            content.Width=1010; content.Height=610;
            content.Measure(new Size(1010,610)); content.Arrange(new Rect(0,0,1010,610)); content.UpdateLayout();
            var grid=Descendants<DataGrid>(content).Single();
            foreach(var resized in grid.Columns.Take(grid.Columns.Count-1)) foreach(var delta in new[]{-1000.0, 80.0, -120.0}) {
                var header=Descendants<System.Windows.Controls.Primitives.DataGridColumnHeader>(grid).First(h=>h.Column==resized);
                var grip=(System.Windows.Controls.Primitives.Thumb)header.Template.FindName("PART_RightHeaderGripper",header);
                Check(grip!=null,"No native resize grip found");
                grip.RaiseEvent(new System.Windows.Controls.Primitives.DragStartedEventArgs(0,0){RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragStartedEvent});
                grip.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(delta,0){RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragDeltaEvent});
                grip.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(delta,0,false){RoutedEvent=System.Windows.Controls.Primitives.Thumb.DragCompletedEvent});
                content.UpdateLayout();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ContextIdle,new Action(delegate{}));content.UpdateLayout();
                Check(grid.Columns.Last().Width.IsAbsolute,"Native header drag removed the final star width");
                var viewer=Descendants<ScrollViewer>(grid).First();
                Check(viewer.ViewportWidth-grid.Columns.Sum(c=>c.ActualWidth)<=1,"Native header drag exposed trailing filler");
            }
            foreach(var column in grid.Columns) {
                var text = new TextBlock { Text = column.Header.ToString(), FontFamily = grid.FontFamily, FontSize = grid.FontSize,
                    FontWeight = FontWeights.SemiBold, FontStyle = grid.FontStyle, FontStretch = grid.FontStretch };
                text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Check(Math.Abs(column.MinWidth - (Math.Ceiling(text.DesiredSize.Width) + 20)) <= 1,
                    "The minimum must be the header plus padding: " + column.Header);
            }
            var id = grid.Columns.Last();
            var idHeader = Descendants<System.Windows.Controls.Primitives.DataGridColumnHeader>(grid).First(h => h.Column == id);
            var idGrip = (System.Windows.Controls.Primitives.Thumb)idHeader.Template.FindName("PART_RightHeaderGripper", idHeader);
            double fittedId = id.ActualWidth;
            Action<double> dragLast = delta =>
            {
                idGrip.RaiseEvent(new System.Windows.Controls.Primitives.DragStartedEventArgs(0, 0) { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragStartedEvent });
                idGrip.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(delta, 0) { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
                idGrip.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(delta, 0, false) { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragCompletedEvent });
                content.UpdateLayout();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(delegate { }));
                content.UpdateLayout();
            };
            dragLast(90);
            Check(id.ActualWidth > fittedId + 70, "The last column must grow after a right drag.");
            dragLast(-1000);
            var finalViewer = Descendants<ScrollViewer>(grid).First();
            Check(id.ActualWidth <= fittedId + 1 &&
                finalViewer.ViewportWidth - grid.Columns.Sum(c => c.ActualWidth) <= 1,
                "The last column must shrink again and fill the remaining viewport.");
            window.Close();
            }
        });
        Test("offscreen names leave the header minimum unchanged and empty tables still fill", delegate {
            var records=Enumerable.Range(1,80).Select(i=>new PatternDefinition{Id=i.ToString(),Name=i==80?new string('W',100):"Pattern "+i,ClassKey="fill",Group="Model",Details="Grid"}).ToList();
            var window=Window(records,true,key=>{},()=>{}); window.Show(); window.UpdateLayout();
            var grid=(DataGrid)Member(window,"table");
            double nameMinimum = grid.Columns[1].MinWidth;
            Check(nameMinimum < 100, "An offscreen name must not make the column wider than the header minimum.");
            var keyword=(TextBox)Member(window,"keyword"); keyword.Text="No matching pattern";window.UpdateLayout();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ContextIdle,new Action(delegate{}));window.UpdateLayout();
            var viewer=Descendants<ScrollViewer>(grid).First();
            Check(grid.Items.Count==0 && viewer.ViewportWidth-grid.Columns.Sum(c=>c.ActualWidth)<=1,"Empty filtered table has trailing filler");
            keyword.Text=""; window.UpdateLayout();
            Check(grid.Columns[1].MinWidth == nameMinimum, "Showing long names again must preserve the header minimum.");
            window.Close();
        });
        Test("Fill Patterns rendered column edges fill with header-only minima", delegate {
            var records=Records();
            foreach(var item in records.Where(item=>item.ClassKey=="fill")) item.Details="This fill pattern has a longer description than the initial column width";
            var window=Window(records,true,key=>{},()=>{});
            var root=(Grid)window.Content;root.Measure(new Size(1010,610));root.Arrange(new Rect(0,0,1010,610));root.UpdateLayout();
            var grid=(DataGrid)Member(window,"table");var viewer=Descendants<ScrollViewer>(grid).First();
            var headers=Descendants<System.Windows.Controls.Primitives.DataGridColumnHeader>(grid).Where(h=>h.Column!=null).ToList();
            var details=headers.Single(h=>h.Column==grid.Columns[3]);
            Check(details.ActualWidth>=grid.Columns[3].MinWidth-1,"Rendered Details is narrower than its header minimum");
            var last=headers.Single(h=>h.Column==grid.Columns.Last());
            Check(viewer.ViewportWidth-(last.TranslatePoint(new Point(),grid).X+last.ActualWidth)<=1,"Fill Patterns has a visible blank strip after Element ID despite the numeric column sum");
            window.Close();
        });
        Test("Pattern selection actions respect filters and block mixed in-use deletions",delegate {
            var data=Records();
            data[1].InUse=true;
            int writes=0;
            var window=Window(data,true,key=>{},()=>writes++);
            var grid=(DataGrid)Member(window,"table");
            Check(grid.Columns.Any(c=>Equals(c.Header,"Status")),"Usage column");
            ((Button)Member(window,"selectAll")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(grid.SelectedItems.Count==3,"Select all");
            Check(!window.ApplyDelete(Selected(grid)).Success && writes==0,"In-use deletion reached callback");
            ((Button)Member(window,"clearAll")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(grid.SelectedItems.Count==0,"Clear selection");
            ((TextBox)Member(window,"keyword")).Text="Diagonal";
            ((Button)Member(window,"selectAll")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(grid.SelectedItems.Count==1,"Select filtered results");
            window.Close();
        });
        Test("Undo errors stay visible", delegate {
            var window = new PatternDefinitionsWindow(key => Records().Where(item => item.ClassKey == key).ToList(), requests => new PatternActionResult(), selected => new PatternActionResult(), true,
                () => new PatternActionResult { Success = false, Message = "Undo failed" }, () => true);
            window.ApplyUndo();
            Check(((TextBlock)Member(window, "status")).Text == "Undo failed", "Undo failure was hidden.");
            window.Close();
        });
        Test("read-only Pattern never invokes Undo", delegate {
            int calls = 0;
            var window = new PatternDefinitionsWindow(key => Records().Where(item => item.ClassKey == key).ToList(), requests => new PatternActionResult(), selected => new PatternActionResult(), false,
                () => { calls++; return new PatternActionResult { Success = true }; }, () => true);
            window.HandleUndoShortcut(System.Windows.Input.Key.Z, System.Windows.Input.ModifierKeys.Control, false);
            Check(!((Button)Member(window, "undoButton")).IsEnabled && calls == 0, "Read-only window invoked Undo.");
            window.Close();
        });
        Test("failed mutation retains list and shows the returned error", delegate {
            var data = Records(); var window = new PatternDefinitionsWindow(key => data.Where(item => item.ClassKey == key).ToList(),
                requests => new PatternActionResult { Success = false, Message = "Duplicate name" }, selected => new PatternActionResult { Success = false, Message = "Extra IDs rejected" }, true);
            var failed = window.ApplyDelete(new[] { data[1] });
            Check(!failed.Success && ((DataGrid)Member(window, "table")).Items.Count == 3 && ((TextBlock)Member(window, "status")).Text == "Extra IDs rejected", "Failed action lost list or error");
        });
        Test("bulk rename preview uses literal replacement and never accumulates prefixes", delegate {
            Check(PatternBulkRename.Preview("OLD.001", "old.", "$&", "P_", "_S") == "P_$&001_S", "Literal case-insensitive replacement changed special characters");
            var selected = Records().Where(item => item.ClassKey == "style" && !item.Protected).ToList();
            int applied = 0; IList<PatternRename> sent = null;
            var dialog = new PatternDefinitionsWindow.RenameDialog(selected, requests => { applied++; sent = requests; return new PatternActionResult { Success = false, Message = "Mock only" }; });
            var content = (Grid)dialog.Content;
            var inputs = Descendants<TextBox>(content).Where(input => input.Tag != null).ToList();
            var preview = Descendants<Button>(content).Single(button => object.Equals(button.Content, "Preview"));
            var find = inputs.Single(input => Equals(input.Tag, "Find"));
            var replace = inputs.Single(input => Equals(input.Tag, "Replace"));
            var prefix = inputs.Single(input => Equals(input.Tag, "Add Prefix"));
            var suffix = inputs.Single(input => Equals(input.Tag, "Add Suffix"));
            Check(!preview.IsEnabled, "Preview should start disabled");
            replace.Text = "New";
            Check(!preview.IsEnabled, "Replace alone has no search term");
            replace.Clear();
            find.Text = "Detail";
            Check(preview.IsEnabled, "Find with an empty replacement can remove text");
            find.Clear();
            Check(!preview.IsEnabled, "Clearing bulk inputs should disable Preview again");
            prefix.Text = "BTD_";
            suffix.Text = "_01";
            Check(preview.IsEnabled, "Affixes can also preview independently of Find");
            preview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var grid = Descendants<DataGrid>(content).Single();
            Check(applied == 0 && grid.Items.Cast<PatternRename>().All(request => request.NewName == "BTD_" + request.ExpectedName + "_01"), "Preview mutated model or failed to update every row");
            Render(dialog, Path.Combine(Path.GetDirectoryName(args[0]), "pattern-bulk-rename-preview.png"), 1000, 500);
            preview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(grid.Items.Cast<PatternRename>().All(request => !request.NewName.StartsWith("BTD_BTD_", StringComparison.Ordinal)), "Preview compounded its own output");
            dialog.Show();
            dialog.UpdateLayout();
            var first = (PatternRename)grid.Items[0];
            var nameColumn = grid.Columns[1];
            var display = (TextBlock)nameColumn.GetCellContent(first);
            var parts = display.Inlines.OfType<System.Windows.Documents.Run>().ToArray();
            Check(parts.Length == 3 && parts[0].Text == "BTD_" && parts[2].Text == "_01"
                && ((SolidColorBrush)parts[0].Foreground).Color == Color.FromRgb(162, 70, 13)
                && ((SolidColorBrush)parts[2].Foreground).Color == Color.FromRgb(24, 91, 169),
                "Preview does not distinguish Prefix and Suffix visually");
            var cell = Descendants<DataGridCell>(grid).Single(item => item.Column == nameColumn && ReferenceEquals(item.DataContext, first));
            grid.CurrentCell = new DataGridCellInfo(first, nameColumn);
            cell.Focus();
            cell.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
                { RoutedEvent = System.Windows.Input.Mouse.MouseDownEvent, Source = cell });
            Check(!cell.IsEditing && ReferenceEquals(nameColumn.GetCellContent(first), display),
                "A single click must keep New Name in display mode");
            var mouseEdit = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left);
            Check(!grid.BeginEdit(mouseEdit), "A single click on the already selected cell must also stay in display mode");
            Check(grid.BeginEdit() && cell.IsEditing, "The explicit cell edit command must still work");
            Check(grid.CancelEdit() && !cell.IsEditing, "Cancel should return to display mode");
            typeof(System.Windows.Input.MouseButtonEventArgs).GetProperty("ClickCount").GetSetMethod(true)
                .Invoke(mouseEdit, new object[] { 2 });
            Check(grid.BeginEdit(mouseEdit) && cell.IsEditing, "A double-click must still start editing New Name");
            var editor = (TextBox)nameColumn.GetCellContent(first);
            editor.Text = "Individually edited";
            var apply = Descendants<Button>(content).Single(button => Equals(button.Content, "Apply"));
            Check(((SolidColorBrush)apply.Background).Color == Color.FromRgb(198, 90, 17)
                && apply.Foreground == Brushes.White, "Apply must use the orange primary button style.");
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(applied == 1 && sent.Count == 2 && sent.All(request => request.ClassKey == "style")
                && sent[0].NewName == "Individually edited" && sent[1].NewName == "BTD_" + sent[1].ExpectedName + "_01",
                "Batch rename did not preserve the manual edit alongside the other previewed name");
            dialog.Close();
        });
        Test("pattern definition preview renders", delegate {
            var window = Window(Records(), true, key => { }, () => { });
            ((ComboBox)Member(window, "classes")).SelectedIndex = 0;
            var content = (Grid)window.Content; content.Margin = new Thickness(0); content.Width = 1010; content.Height = 610;
            content.Measure(new Size(1010, 610)); content.Arrange(new Rect(0, 0, 1010, 610)); content.UpdateLayout();
            var table = (DataGrid)Member(window, "table"); table.SelectedItems.Add(table.Items[1]); table.SelectedItems.Add(table.Items[2]); content.UpdateLayout();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(delegate { })); content.UpdateLayout(); Check(table.Columns[1].ActualWidth > 200 && table.Columns[3].ActualWidth > 150, "Name or Details column is clipped in the rendered preview");
            Check(table.ActualWidth - table.Columns.Sum(column => column.ActualWidth) <= SystemParameters.VerticalScrollBarWidth + 3, "Trailing blank table space remains after layout.");
            var bitmap = new RenderTargetBitmap(1050, 650, 96, 96, PixelFormats.Pbgra32); var drawing = new DrawingVisual();
            using(var context = drawing.RenderOpen()) { context.DrawRectangle(window.Background, null, new Rect(0, 0, 1050, 650)); context.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(20, 20, 1010, 610)); }
            bitmap.Render(drawing); var output = args[0]; Directory.CreateDirectory(Path.GetDirectoryName(output));
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using(var file = File.Create(output)) encoder.Save(file);
            Check(new FileInfo(output).Length > 10000, "Preview is empty"); Console.WriteLine("Preview: " + output);
        });
        Console.WriteLine("Tests: " + tests + "; failed: " + failures); return failures == 0 ? 0 : 1;
    }

    static void Render(Window window, string output, int width, int height)
    {
        var content = (Grid)window.Content; content.Margin = new Thickness(0); content.Width = width - 40; content.Height = height - 40;
        content.Measure(new Size(width - 40, height - 40)); content.Arrange(new Rect(0, 0, width - 40, height - 40)); content.UpdateLayout();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(delegate { })); content.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen()) { context.DrawRectangle(Brushes.WhiteSmoke, null, new Rect(0, 0, width, height)); context.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(20, 20, width - 40, height - 40)); }
        bitmap.Render(drawing); Directory.CreateDirectory(Path.GetDirectoryName(output));
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using (var file = File.Create(output)) encoder.Save(file);
    }
}


