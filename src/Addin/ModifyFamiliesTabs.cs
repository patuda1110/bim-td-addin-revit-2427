using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using UIDocument = Autodesk.Revit.UI.UIDocument;
using DB = Autodesk.Revit.DB;
using IO = System.IO;

namespace BimTd.Revit
{
    internal sealed partial class ModifyFamiliesWindow
    {
        readonly TabControl tabs = new TabControl { Background = Brushes.Transparent, Padding = new Thickness(0) };
        readonly ProgressBar progress = new ProgressBar { Height = 20, Minimum = 0, Maximum = 100 };
        readonly TextBlock progressLabel = Label("");
        readonly Button cancel = Button("Cancel");
        Action<Action<UIDocument>> enqueue;
        Action<UIDocument> step;
        bool cancelling;
        internal bool Running { get { return step != null; } }

        void InitializeTabs(DockPanel editor, Action<Action<UIDocument>> queue)
        {
            enqueue = queue;
            editor.Margin = new Thickness(10);
            var layout = new Grid { Margin = new Thickness(10) };
            Content = layout;
            layout.Children.Add(tabs);
            foreach (var title in new[] { "Export", "Import", "Edit", "Worksets", "Health" })
                tabs.Items.Add(new TabItem { Header = title, Padding = new Thickness(17, 6, 17, 6) });
            ((TabItem)tabs.Items[2]).Content = editor;
            tabs.SelectedIndex = 2;
            var strip = new DockPanel { Width = 350, Height = 28, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top };
            cancel.MinHeight = 24;
            cancel.Margin = new Thickness(8, 0, 0, 0);
            cancel.Visibility = Visibility.Collapsed;
            cancel.Click += (s, e) => cancelling = true;
            DockPanel.SetDock(cancel, Dock.Right);
            strip.Children.Add(cancel);
            var track = new Grid();
            progressLabel.HorizontalAlignment = HorizontalAlignment.Center;
            progressLabel.Text = "Ready";
            track.Children.Add(progress);
            track.Children.Add(progressLabel);
            strip.Children.Add(track);
            layout.Children.Add(strip);
            tabs.SelectionChanged += (s, e) =>
            {
                if (e.OriginalSource != tabs) return;
                progress.Value = 0;
                progressLabel.Text = "Ready";
                var page = (TabItem)tabs.SelectedItem;
                if (page.Content != null)
                {
                    if (page.Tag is Action) ((Action)page.Tag)();
                    return;
                }
                if (tabs.SelectedIndex == 4) page.Content = HealthPanel();
                else if (tabs.SelectedIndex == 3) page.Content = WorksetsPanel();
                else page.Content = LibraryPanel(tabs.SelectedIndex == 1);
            };
        }

        void InRevit(Action<UIDocument> job)
        {
            if (enqueue == null || Running) return;
            enqueue(ui =>
            {
                try { job(ui); }
                catch (Exception ex) { Alert(ex.Message); }
            });
        }

        void Alert(string message)
        {
            MessageBox.Show(this, message, Caption, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        bool Confirm(string message)
        {
            return MessageBox.Show(this, message, Caption, MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        bool CheckVersion()
        {
#if REVIT2027
            return Confirm("Opening many families can destabilize Revit 2027. Save your project first. Continue?");
#else
            return true;
#endif
        }

        // One family per Idling callback. Never keep an open family document across callbacks.
        void BeginBatch<T>(IList<T> items, Action<UIDocument, T> job, Action<int, bool> done)
        {
            if (Running || items.Count == 0) return;
            int index = 0;
            progress.Value = 0;
            progressLabel.Text = "Starting...";
            cancelling = false;
            tabs.IsEnabled = false;
            cancel.Visibility = Visibility.Visible;
            step = ui =>
            {
                if (ui == null) cancelling = true;
                if (!cancelling)
                {
                    job(ui, items[index++]);
                    progress.Value = index * 100.0 / items.Count;
                    progressLabel.Text = index + " / " + items.Count;
                }
                if (!cancelling && index < items.Count) return;
                FinishBatch();
                done(index, cancelling);
            };
        }

        void FinishBatch()
        {
            step = null;
            tabs.IsEnabled = !busy;
            cancel.Visibility = Visibility.Collapsed;
            progressLabel.Text = cancelling ? "Cancelled" : "Completed";
        }

        internal void Advance(UIDocument ui)
        {
            try { if (step != null) step(ui); }
            catch (Exception ex) { cancelling = true; FinishBatch(); Alert(ex.Message); }
        }

        static DockPanel Page(out DockPanel top, out DockPanel bottom)
        {
            var layout = new DockPanel { Margin = new Thickness(10) };
            top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            layout.Children.Add(top);
            layout.Children.Add(bottom);
            return layout;
        }

        static void Right(DockPanel line, FrameworkElement control)
        {
            DockPanel.SetDock(control, Dock.Right);
            control.HorizontalAlignment = HorizontalAlignment.Right;
            line.Children.Add(control);
        }

        static void Prepare(DataGrid grid)
        {
            grid.IsSynchronizedWithCurrentItem = false;
            grid.RowHeight = 27;
            RevitTableLayout.Apply(grid, extraHeaderWidth: c => c.CanUserSort ? 24 : 0);
            var header = SortableHeader(grid.ColumnHeaderStyle);
            foreach (var col in grid.Columns.Where(c => c.CanUserSort)) col.HeaderStyle = header;
        }

        internal sealed class HealthRow : System.ComponentModel.INotifyPropertyChanged
        {
            internal string FamilyId;
            internal DB.ElementId TypeId;
            public string Family { get; set; }
            public string Type { get; set; }
            public string Size { get; set; }
            public string Status { get; set; }
            public string Messages { get; set; }
            public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
            internal void Refresh()
            {
                if (PropertyChanged != null) PropertyChanged(this, new System.ComponentModel.PropertyChangedEventArgs(""));
            }
        }

        FrameworkElement HealthPanel()
        {
            DockPanel top, bottom;
            var layout = Page(out top, out bottom);
            var grid = Table(true);
            RevitTableLayout.EnableClickAwaySelection(this, grid);
            var reload = Button("Refresh");
            var run = Button("Run Health Check");
            var export = Button("Export to Excel");
            var info = Label("");
            run.IsEnabled = export.IsEnabled = false;
            SetPrimary(run);
            Right(top, reload);
            top.Children.Add(Label("Editable loadable families"));
            Right(bottom, run);
            Right(bottom, export);
            bottom.Children.Add(info);
            layout.Children.Add(grid);
            grid.Columns.Add(Column("Family Name", "Family", 290, true));
            grid.Columns.Add(Column("Type Name", "Type", 290, true));
            grid.Columns.Add(Column("File Size (MB)", "Size", 135, true));
            grid.Columns.Add(Column("Status", "Status", 140, true));
            Prepare(grid);
            var style = new Style(typeof(DataGridCell), grid.CellStyle);
            foreach (string status in new[] { "Valid", "Warning", "Invalid" })
            {
                var mark = new DataTrigger { Binding = new Binding("Status"), Value = status };
                mark.Setters.Add(new Setter(Control.ForegroundProperty, status == "Valid" ? Brushes.ForestGreen :
                    status == "Invalid" ? Brushes.Firebrick : Brushes.Chocolate));
                style.Triggers.Add(mark);
            }
            style.Setters.Add(new Setter(ToolTipProperty, new Binding("Messages")));
            grid.Columns[3].CellStyle = style;
            grid.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var cell = RevitTableLayout.FindCell(e.OriginalSource as DependencyObject);
                var row = cell == null ? null : cell.DataContext as HealthRow;
                if (row != null && cell.Column == grid.Columns[3] && !string.IsNullOrEmpty(row.Messages)) Alert(row.Messages);
            };
            var select = new MenuItem { Header = "Select Highlighted Elements" };
            grid.ContextMenu = new ContextMenu();
            grid.ContextMenu.Items.Add(select);
            select.Click += (s, e) =>
            {
                var ids = grid.SelectedItems.Cast<HealthRow>().Select(r => r.TypeId).ToArray();
                if (ids.Length > 0) InRevit(ui => ui.Selection.SetElementIds(ids));
            };
            var data = new List<HealthRow>();
            Action refresh = () => InRevit(ui =>
            {
                var list = new ModifyFamiliesService(ui.Document, new ModifyFamilyScope(FamilyTarget.LoadableType, FamilyScope.Project)).List();
                data = list.Where(r => r.CanEditFamily).Select(r => new HealthRow {
                    FamilyId = r.Owner.UniqueId, TypeId = r.Id, Family = r.FamilyText, Type = r.TypeText }).ToList();
                grid.ItemsSource = data;
                info.Text = data.Count + " types";
                run.IsEnabled = export.IsEnabled = data.Count > 0;
                RevitTableLayout.RefreshWidths(grid);
            });
            reload.Click += (s, e) => refresh();
            run.Click += (s, e) =>
            {
                if (!CheckVersion()) return;
                foreach (var r in data) r.Status = r.Size = r.Messages = null;
                grid.Items.Refresh();
                var grouped = data.GroupBy(r => r.FamilyId).ToList();
                BeginBatch(grouped, (ui, family) =>
                {
                    CheckFamily(ui.Document, family);
                    foreach (var r in family) r.Refresh();
                }, (n, stopped) =>
                {
                    grid.Items.Refresh();
                    info.Text = n + " families checked   |   " + data.Count(r => r.Status == "Warning") +
                        " warnings   |   " + data.Count(r => r.Status == "Invalid") + " invalid types";
                });
            };
            export.Click += (s, e) =>
            {
                var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Excel workbook|*.xlsx", FileName = "Family health" };
                if (dialog.ShowDialog(this) != true) return;
                try
                {
                    var columns = new[] { "Family Name", "Type Name", "File Size (MB)", "Status", "Warnings" }
                        .Select((v, i) => new ModifySheetExportField { Id = i, Name = v }).ToArray();
                    var records = grid.Items.Cast<HealthRow>().Select((r, i) =>
                    {
                        var record = new ModifySheetExportRow { Number = (i + 1).ToString() };
                        var values = new[] { r.Family, r.Type, r.Size, r.Status, r.Messages };
                        for (int j = 0; j < values.Length; ++j) record.Values[j] = values[j] ?? "";
                        return record;
                    }).ToArray();
                    ModifySheetExportWorkbook.Write(dialog.FileName, records, columns, new ModifySheetExportField[0], "Health");
                }
                catch (Exception ex) { Alert(ex.Message); }
            };
            refresh();
            return layout;
        }

        static void CheckFamily(DB.Document project, IGrouping<string, HealthRow> group)
        {
            DB.Document editor = null;
            string temp = null;
            try
            {
                var family = project.GetElement(group.Key) as DB.Family;
                if (family == null || family.Name != group.First().Family) throw new InvalidOperationException("Family changed. Refresh first.");
                editor = project.EditFamily(family);
                var messages = editor.GetWarnings().Select(w => w.GetDescriptionText()).Distinct().ToList();
                string path = editor.PathName;
                if (string.IsNullOrEmpty(path))
                {
                    temp = path = IO.Path.Combine(IO.Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".rfa");
                    editor.SaveAs(path);
                }
                var size = (new IO.FileInfo(path).Length / 1048576.0).ToString("0.00");
                foreach (var r in group)
                {
                    var type = project.GetElement(r.TypeId) as DB.FamilySymbol;
                    var problems = new List<string>(messages);
                    bool invalid = type == null || type.Category == null || type.Family == null || type.Family.Id != family.Id;
                    if (invalid) problems.Add("Missing family, type or category.");
                    else
                    {
                        if (type.Parameters.Size == 0) problems.Add("No parameters.");
                        if (string.IsNullOrWhiteSpace(type.Name)) problems.Add("Missing type name.");
                    }
                    r.Status = invalid ? "Invalid" : problems.Count > 0 ? "Warning" : "Valid";
                    r.Messages = string.Join(Environment.NewLine, problems.Distinct());
                    r.Size = size;
                }
            }
            catch (Exception ex)
            {
                foreach (var r in group) { r.Status = "Invalid"; r.Messages = ex.Message; r.Size = ""; }
            }
            finally
            {
                try { if (editor != null) editor.Close(false); }
                finally { if (temp != null && IO.File.Exists(temp)) IO.File.Delete(temp); }
            }
        }
    }
}
