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
        [System.Runtime.Serialization.DataContract]
        internal sealed class LibrarySettings
        {
            [System.Runtime.Serialization.DataMember] internal List<string> Roots = new List<string>();
            [System.Runtime.Serialization.DataMember] internal bool Group = true;
            [System.Runtime.Serialization.DataMember] internal bool DeleteBackups;
            [System.Runtime.Serialization.DataMember] internal bool Links;
            [System.Runtime.Serialization.DataMember] internal int Depth = 1, Maximum = 10;
            internal static readonly string File = IO.Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData), "bimTD", "FamilyLibrary.json");
            internal static LibrarySettings Read()
            {
                if (IO.File.Exists(File))
                    try
                    {
                        var value = BimTd.Core.JsonCodec.Read<LibrarySettings>(IO.File.ReadAllText(File));
                        if (value.Roots != null && value.Depth >= 0 && value.Depth <= 5 && value.Maximum > 0 && value.Maximum <= 999)
                            return value;
                    }
                    catch (Exception) { }
                return new LibrarySettings();
            }
            internal void Save()
            {
                IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(File));
                IO.File.WriteAllText(File, BimTd.Core.JsonCodec.Write(this));
            }
        }

        readonly LibrarySettings settings = LibrarySettings.Read();

        static string Browse()
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = "Family repository" })
                return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dialog.SelectedPath : null;
        }

        bool Preferences()
        {
            var dialog = new Window { Owner = this };
            Setup(dialog, 750, 395, 705, 300);
            var panel = new DockPanel { Margin = new Thickness(14) };
            dialog.Content = panel;
            var list = new ListBox { SelectionMode = SelectionMode.Extended };
            foreach (var path in settings.Roots) list.Items.Add(path);
            var add = RevitButtonLayout.IconAction(RevitButtonLayout.AddGlyph, "Repository", "Add Repository", "Choose a family folder.");
            var remove = RevitButtonLayout.IconAction(RevitButtonLayout.DeleteGlyph, "Repository", "Remove Repository", "Forget selected paths.");
            var groupBy = new CheckBox { Content = "Group export by category", IsChecked = settings.Group };
            var delete = new CheckBox { Content = "Delete backup families", IsChecked = settings.DeleteBackups };
            var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            foreach (var item in new FrameworkElement[] { add, remove, delete, groupBy })
            {
                item.VerticalAlignment = VerticalAlignment.Center;
                item.Margin = new Thickness(0, 0, 10, 0);
                header.Children.Add(item);
            }
            DockPanel.SetDock(header, Dock.Top);
            panel.Children.Add(header);
            var save = Button("Save");
            SetPrimary(save);
            var depth = Input(46, "Subfolder depth");
            var max = Input(46, "Maximum backups");
            depth.Text = settings.Depth.ToString();
            max.Text = settings.Maximum.ToString();
            var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            bottom.Children.Add(Label("Maximum backups"));
            bottom.Children.Add(max);
            bottom.Children.Add(Label("Subfolder depth"));
            bottom.Children.Add(depth);
            save.HorizontalAlignment = HorizontalAlignment.Right;
            bottom.Children.Add(save);
            DockPanel.SetDock(bottom, Dock.Bottom);
            panel.Children.Add(bottom);
            panel.Children.Add(list);
            add.Click += (s, e) =>
            {
                string path = Browse();
                if (path != null && !list.Items.Cast<string>().Contains(path, StringComparer.OrdinalIgnoreCase)) list.Items.Add(path);
            };
            remove.Click += (s, e) =>
            {
                if (list.SelectedItems.Count > 0 && MessageBox.Show(dialog, "Remove these folders from the list? Files will stay on disk.",
                    Caption, MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    foreach (var path in list.SelectedItems.Cast<string>().ToArray()) list.Items.Remove(path);
            };
            save.Click += (s, e) =>
            {
                int n, m;
                if (!int.TryParse(depth.Text, out n) || n < 0 || n > 5 || !int.TryParse(max.Text, out m) || m < 1 || m > 999)
                {
                    MessageBox.Show(dialog, "Use a depth of 0–5 and 1–999 backups.", Caption);
                    return;
                }
                settings.Roots = list.Items.Cast<string>().ToList();
                settings.Group = groupBy.IsChecked == true;
                settings.DeleteBackups = delete.IsChecked == true;
                settings.Maximum = m;
                settings.Depth = n;
                try { settings.Save(); dialog.DialogResult = true; }
                catch (Exception ex) { MessageBox.Show(dialog, ex.Message, Caption); }
            };
            return dialog.ShowDialog() == true;
        }

        internal sealed class LibraryRow : System.ComponentModel.INotifyPropertyChanged
        {
            internal string Id, Link, Category, File;
            public bool TooLong { get { return Folder != null && Name != null && IO.Path.Combine(Folder, Name + ".rfa").Length > 259; } }
            internal string[] Types;
            internal bool Listed;
            internal Action Updated;
            bool included = true;
            string repository;
            public string Name { get; set; }
            public string Model { get; set; }
            public string Version { get; set; }
            public string Folder { get; set; }
            public string Repository
            {
                get { return repository; }
                set { if (value != null && repository != value) { repository = value; Notify("Repository"); if (Updated != null) Updated(); } }
            }
            public bool Included
            {
                get { return included; }
                set { if (included != value) { included = value; Notify("Included"); if (Updated != null) Updated(); } }
            }
            public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
            internal void Notify(string key)
            {
                if (PropertyChanged != null) PropertyChanged(this, new System.ComponentModel.PropertyChangedEventArgs(key));
            }
        }

        FrameworkElement LibraryPanel(bool import)
        {
            DockPanel top, bottom;
            var layout = Page(out top, out bottom);
            var grid = Table(false);
            RevitTableLayout.EnableClickAwaySelection(this, grid);
            var tree = new TreeView { BorderThickness = new Thickness(0) };
            var left = new DockPanel { Width = 310, Margin = new Thickness(0, 0, 9, 0) };
            var controls = new StackPanel();
            var check = new CheckBox { Content = import ? "Include Repository" : "Select Family Category", Margin = new Thickness(4, 6, 4, 6) };
            var hide = new CheckBox { Content = import ? "Hide unchecked repositories" : "Hide unchecked categories", Margin = new Thickness(4, 6, 4, 6) };
            var mode = Choices("By Categories", "By Family Name", "By Type Name");
            var models = new NameFilter("Models");
            var links = new CheckBox { Content = "Families in linked models", IsChecked = settings.Links,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            var keyword = Input(175, "Search files");
            var searchTree = Input(double.NaN, "Search tree");
            var prefs = Button("Preferences");
            var refresh = Button("↻");
            refresh.MinWidth = 30;
            var project = Area("All Families");
            var selection = Area("Selected Families");
            project.IsChecked = true;
            Right(top, Field(keyword, "Search"));
            Right(top, prefs);
            Right(top, refresh);
            if (!import)
            {
                top.Children.Add(project);
                top.Children.Add(selection);
                top.Children.Add(links);
            }
            else top.Children.Add(Label("Family repositories"));
            controls.Children.Add(check);
            if (!import) { controls.Children.Add(mode); controls.Children.Add(models); }
            controls.Children.Add(Field(searchTree, "Search"));
            DockPanel.SetDock(controls, Dock.Top);
            left.Children.Add(controls);
            DockPanel.SetDock(hide, Dock.Bottom);
            left.Children.Add(hide);
            left.Children.Add(tree);
            layout.Children.Add(left);
            layout.Children.Add(grid);
            var action = Button(import ? "Import" : "Export");
            var summary = Label("");
            SetPrimary(action);
            Right(bottom, action);
            bottom.Children.Add(summary);
            var all = new CheckBox { ToolTip = "Include all visible rows" };
            var box = new FrameworkElementFactory(typeof(SheetSelectionUi.RowCheckBox));
            box.SetValue(TagProperty, "Included");
            box.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            box.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            box.SetBinding(CheckBox.IsCheckedProperty, new Binding("Included") { Mode = BindingMode.OneWay });
            grid.Columns.Add(new DataGridTemplateColumn { Header = all, Width = 44, IsReadOnly = true, CanUserSort = false,
                CellTemplate = new DataTemplate { VisualTree = box } });
            SheetSelectionUi.EnableCheckbox(grid, "Included", r => true, r => ((LibraryRow)r).Included, (r, v) => ((LibraryRow)r).Included = v);
            grid.Columns.Add(Column(import ? "File Name" : "Family Name", "Name", 190, true));
            var repo = new DataGridComboBoxColumn { Header = "Repository Name", Width = 165, SortMemberPath = "Repository",
                SelectedItemBinding = new Binding("Repository") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged } };
            var model = Column("Linked file name", "Model", 140, true);
            models.Visibility = model.Visibility = settings.Links ? Visibility.Visible : Visibility.Collapsed;
            if (import)
            {
                grid.Columns.Add(Column("Version", "Version", 85, true));
                grid.Columns.Add(Column("Repository Name", "Repository", 150, true));
            }
            else
            {
                grid.Columns.Add(model);
                grid.Columns.Add(repo);
                grid.PreparingCellForEdit += (s, e) => ((ComboBox)e.EditingElement).IsDropDownOpen = true;
                grid.PreviewMouseLeftButtonDown += (s, e) =>
                {
                    var cell = RevitTableLayout.FindCell(e.OriginalSource as DependencyObject);
                    if (cell == null || cell.Column != repo || cell.IsEditing) return;
                    grid.CurrentCell = new DataGridCellInfo(cell.DataContext, repo);
                    grid.BeginEdit();
                    e.Handled = true;
                };
            }
            var location = Column("Location", "Folder", 230, true);
            grid.Columns.Add(location);
            Prepare(grid);
            if (!import)
            {
                var style = new Style(typeof(DataGridCell), grid.CellStyle);
                var tooLong = new DataTrigger { Binding = new Binding("TooLong"), Value = true };
                tooLong.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.Firebrick));
                style.Triggers.Add(tooLong);
                style.Setters.Add(new Setter(ToolTipProperty, new Binding("Folder")));
                location.CellStyle = style;
            }
            var items = new List<LibraryRow>();
            var repositories = new Dictionary<string, string>();
            bool updatingAll = false;
            Func<LibraryRow[]> chosen = () => grid.Items.Cast<LibraryRow>().Where(r => r.Included).ToArray();
            Action counts = () =>
            {
                var rows = chosen();
                action.IsEnabled = rows.Length > 0;
                all.IsChecked = rows.Length > 0 && grid.Items.Count == rows.Length;
                summary.Text = grid.Items.Count + " found   |   " + rows.Length + " selected";
                if (settings.Roots.Count == 0) summary.Text += "     Choose Preferences to add a repository.";
            };
            Action filter = () =>
            {
                if (grid.ItemsSource == null) return;
                grid.CommitEdit(DataGridEditingUnit.Row, true);
                var view = CollectionViewSource.GetDefaultView(grid.ItemsSource);
                view.Filter = item =>
                {
                    var row = (LibraryRow)item;
                    return row.Listed && (import || models.Includes(row.Model)) &&
                        (row.Name + " " + row.Repository + " " + row.Folder).IndexOf(keyword.Text, StringComparison.OrdinalIgnoreCase) >= 0;
                };
                view.Refresh();
                counts();
            };
            Action rebuild = () =>
            {
                tree.Items.Clear();
                var shown = items.Where(r => (import || models.Includes(r.Model)) && (hide.IsChecked != true || r.Listed) &&
                    (r.Name + " " + r.Category + " " + string.Join(" ", r.Types)).IndexOf(searchTree.Text, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
                BuildTree(tree, shown, import, mode.SelectedIndex, () =>
                {
                    check.IsChecked = items.Count > 0 && items.All(r => r.Listed);
                    filter();
                });
                filter();
            };
            string preferences = null;
            Action load = () => InRevit(ui =>
            {
                var folders = settings.Roots;
                links.IsChecked = settings.Links;
                preferences = BimTd.Core.JsonCodec.Write(settings);
                repositories = folders.GroupBy(p => new IO.DirectoryInfo(p).Name, StringComparer.OrdinalIgnoreCase)
                    .SelectMany(g => g.Select((path, i) => new { name = i == 0 ? g.Key : path, path }))
                    .ToDictionary(v => v.name, v => v.path);
                repo.ItemsSource = repositories.Keys.ToArray();
                var list = import ? ReadRepository(folders, settings.Depth) : Exportable(ui, selection.IsChecked == true, settings.Links);
                items = list;
                models.Reset(items.Select(r => r.Model));
                models.Visibility = model.Visibility = settings.Links ? Visibility.Visible : Visibility.Collapsed;
                foreach (var row in items)
                {
                    if (!import) row.Repository = repositories.Keys.FirstOrDefault();
                    row.Updated = () =>
                    {
                        if (!import && row.Repository != null)
                        {
                            row.Folder = Destination(repositories[row.Repository], row, settings.Group);
                            row.Notify("Folder");
                            row.Notify("TooLong");
                        }
                        if (!updatingAll) counts();
                    };
                    if (!import && row.Repository != null) row.Folder = Destination(repositories[row.Repository], row, settings.Group);
                }
                grid.ItemsSource = items;
                check.IsChecked = false;
                rebuild();
                RevitTableLayout.RefreshWidths(grid);
            });
            ((TabItem)tabs.SelectedItem).Tag = new Action(() =>
            {
                if (preferences != BimTd.Core.JsonCodec.Write(settings)) load();
            });
            models.Changed = rebuild;
            check.Click += (s, e) => { foreach (var r in items) r.Listed = check.IsChecked == true; rebuild(); };
            all.Click += (s, e) =>
            {
                bool value = all.IsChecked == true;
                updatingAll = true;
                try { foreach (var r in grid.Items.Cast<LibraryRow>().ToList()) r.Included = value; }
                finally { updatingAll = false; counts(); }
            };
            hide.Click += (s, e) => rebuild();
            mode.SelectionChanged += (s, e) => rebuild();
            searchTree.TextChanged += (s, e) => rebuild();
            keyword.TextChanged += (s, e) => filter();
            prefs.Click += (s, e) => { if (Preferences()) load(); };
            links.Click += (s, e) =>
            {
                settings.Links = links.IsChecked == true;
                try { settings.Save(); } catch (Exception ex) { Alert(ex.Message); }
                load();
            };
            selection.Checked += (s, e) => load();
            project.Checked += (s, e) => load();
            refresh.Click += (s, e) => load();
            var folder = new MenuItem { Header = import ? "Open folder" : "Choose folder..." };
            grid.ContextMenu = new ContextMenu();
            grid.PreviewMouseRightButtonDown += (s, e) =>
            {
                var cell = RevitTableLayout.FindCell(e.OriginalSource as DependencyObject);
                if (cell != null && !grid.SelectedItems.Contains(cell.DataContext)) grid.SelectedItem = cell.DataContext;
            };
            grid.ContextMenu.Items.Add(folder);
            folder.Click += (s, e) =>
            {
                var row = grid.SelectedItem as LibraryRow;
                if (row == null) return;
                try
                {
                    if (import && IO.Directory.Exists(row.Folder)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(row.Folder) { UseShellExecute = true });
                    else if (!import)
                    {
                        var path = Browse();
                        if (path == null) return;
                        repositories[path] = path;
                        repo.ItemsSource = repositories.Keys.ToArray();
                        foreach (var r in grid.SelectedItems.Cast<LibraryRow>()) r.Repository = path;
                    }
                }
                catch (Exception ex) { Alert(ex.Message); }
            };
            action.Click += (s, e) =>
            {
                grid.CommitEdit(DataGridEditingUnit.Row, true);
                var chosenRows = chosen();
                if (!import && chosenRows.Any(r => string.IsNullOrWhiteSpace(r.Folder)))
                {
                    Alert("Choose a repository in Preferences or right-click a row to choose a folder.");
                    return;
                }
                try { Transfer(chosenRows, import, summary); }
                catch (Exception ex) { Alert(ex.Message); }
            };
            counts();
            load();
            return layout;
        }

        internal static void BuildTree(TreeView tree, LibraryRow[] rows, bool import, int mode, Action changed)
        {
            var nodes = new Dictionary<CheckBox, LibraryRow[]>();
            Action sync = () =>
            {
                foreach (var pair in nodes)
                    pair.Key.IsChecked = pair.Value.All(r => r.Listed) ? true : pair.Value.Any(r => r.Listed) ? (bool?)null : false;
                changed();
            };
            Func<ItemsControl, string, LibraryRow[], TreeViewItem> add = (parent, name, entries) =>
            {
                var box = new CheckBox { Content = name, Margin = new Thickness(1, 3, 0, 3) };
                var node = new TreeViewItem { Header = box };
                nodes.Add(box, entries);
                box.Click += (s, e) =>
                {
                    bool value = box.IsChecked == true || entries.Any(r => !r.Listed);
                    foreach (var r in entries) r.Listed = value;
                    sync();
                };
                parent.Items.Add(node);
                return node;
            };
            if (import)
            {
                var branches = new Dictionary<string, TreeViewItem>(StringComparer.OrdinalIgnoreCase);
                foreach (var folder in rows.GroupBy(r => r.Folder).OrderBy(g => g.Key.Length))
                {
                    var parent = IO.Directory.GetParent(folder.Key);
                    TreeViewItem branch;
                    var root = parent != null && branches.TryGetValue(parent.FullName, out branch) ? (ItemsControl)branch : tree;
                    var contents = rows.Where(r => r.Folder == folder.Key || r.Folder.StartsWith(folder.Key + IO.Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase)).ToArray();
                    branches.Add(folder.Key, add(root, new IO.DirectoryInfo(folder.Key).Name, contents));
                }
            }
            else if (mode == 2)
            {
                foreach (var g in rows.SelectMany(r => r.Types.Select(t => new { Row = r, Type = t })).GroupBy(x => x.Type).OrderBy(g => g.Key))
                    add(tree, g.Key, g.Select(x => x.Row).Distinct().ToArray());
            }
            else
            {
                foreach (var group in rows.GroupBy(r => mode == 0 ? r.Category : "").OrderBy(g => g.Key))
                {
                    var parent = mode == 0 ? (ItemsControl)add(tree, group.Key, group.ToArray()) : tree;
                    foreach (var r in group.OrderBy(r => r.Name))
                    {
                        var leaf = add(parent, r.Name, new[] { r });
                        foreach (var type in r.Types) add(leaf, type, new[] { r }).ToolTip = "RFA files include the entire family.";
                    }
                }
            }
            sync();
        }

        static List<LibraryRow> Exportable(UIDocument ui, bool selected, bool linked)
        {
            var project = ui.Document;
            var list = new List<LibraryRow>();
            var scope = ModifyFamilyScope.Read(ui, FamilyTarget.LoadableType, selected ? FamilyScope.Selection : FamilyScope.Project);
            Action<DB.Document, DB.RevitLinkInstance> collect = (doc, link) =>
            {
                if (doc == null) return;
                using (var elements = new DB.FilteredElementCollector(doc).OfClass(typeof(DB.Family)))
                    foreach (DB.Family family in elements)
                    {
                        if (!family.IsEditable || family.IsInPlace || !family.IsUserCreated) continue;
                        var types = family.GetFamilySymbolIds();
                        if (selected && link == null && !types.Any(scope.Includes)) continue;
                        list.Add(new LibraryRow { Name = family.Name, Id = family.UniqueId, Link = link == null ? null : link.UniqueId,
                            Model = link == null ? "Current Model" : doc.Title, Category = family.FamilyCategory == null ?
                            "Uncategorized" : family.FamilyCategory.Name, Types = types.Select(id => doc.GetElement(id).Name).OrderBy(t => t).ToArray() });
                    }
            };
            collect(project, null);
            if (linked)
            {
                var seen = new HashSet<DB.Document>();
                using (var links = new DB.FilteredElementCollector(project).OfClass(typeof(DB.RevitLinkInstance)))
                    foreach (DB.RevitLinkInstance link in links)
                    {
                        if (selected && !ui.Selection.GetElementIds().Contains(link.Id)) continue;
                        var doc = link.GetLinkDocument();
                        if (doc != null && seen.Add(doc)) collect(doc, link);
                    }
            }
            return list.OrderBy(r => r.Name).ToList();
        }

        static string SafeName(string text)
        {
            var invalid = IO.Path.GetInvalidFileNameChars();
            var name = new string(text.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
            return name == "" ? "_" : name;
        }

        static string Destination(string folder, LibraryRow row, bool group)
        {
            if (row.Link != null) folder = IO.Path.Combine(folder, SafeName(row.Model));
            return group ? IO.Path.Combine(folder, SafeName(row.Category)) : folder;
        }

        static string VersionOf(string path)
        {
            using (var info = DB.BasicFileInfo.Extract(path)) return info.Format;
        }

        internal static List<LibraryRow> ReadRepository(IEnumerable<string> roots, int depth)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var rows = new List<LibraryRow>();
            Action<string, int> scan = null;
            scan = (folder, level) =>
            {
                if (!seen.Add(folder) || !IO.Directory.Exists(folder)) return;
                foreach (var file in IO.Directory.EnumerateFiles(folder, "*.rfa"))
                {
                    if (System.Text.RegularExpressions.Regex.IsMatch(file, @"\.\d{4,}\.rfa$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;
                    string version;
                    try { version = VersionOf(file); } catch (Exception) { version = "Unknown"; }
                    rows.Add(new LibraryRow { Folder = folder, Name = IO.Path.GetFileName(file), File = file, Version = version,
                        Types = new string[0], Category = folder, Repository = new IO.DirectoryInfo(folder).Name });
                }
                if (level >= depth) return;
                foreach (var child in new IO.DirectoryInfo(folder).EnumerateDirectories())
                    if (!string.Equals(child.Name, "zBackup", StringComparison.OrdinalIgnoreCase) &&
                        (child.Attributes & IO.FileAttributes.ReparsePoint) == 0) scan(child.FullName, level + 1);
            };
            foreach (var root in roots) scan(root, 0);
            return rows;
        }

        void Transfer(LibraryRow[] selected, bool import, TextBlock summary)
        {
            if (selected.Length == 0 || (!import && !CheckVersion())) return;
            if (import && selected.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
                throw new InvalidOperationException("Choose only one file for each family name.");
            int overwritten = 0, renamed = 0;
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!import)
                foreach (var item in selected)
                {
                    string name = SafeName(item.Name);
                    string path = IO.Path.Combine(item.Folder, name + ".rfa");
                    int index = 1;
                    while (!used.Add(path))
                        path = IO.Path.Combine(item.Folder, name + " (" + ++index + ").rfa");
                    if (index > 1) renamed++;
                    if (IO.File.Exists(path)) overwritten++;
                    item.File = path;
                }
            if (!Confirm(import ? "Load " + selected.Length + " families? Existing definitions will be updated. Project type values will be kept." :
                "Export " + selected.Length + " families? Up to " + overwritten + " existing files will be replaced. " +
                renamed + " duplicate paths will receive separate names." + (settings.DeleteBackups ?
                    "\nBackup deletion is enabled for overwritten families." : "\nKeep up to " + settings.Maximum + " backups per family in zBackup."))) return;
            var errors = new List<string>();
            var copies = new List<string>();
            int completed = 0;
            BeginBatch(selected, (ui, item) =>
            {
                try
                {
                    if (import)
                    {
                        ModifyFamiliesService.Modify(ui.Document, "Import " + item.Name, () =>
                        {
                            LoadLibraryFile(ui.Document, item.File);
                        });
                    }
                    else
                    {
                        string planned = item.File;
                        SaveFamily(ui.Document, item);
                        if (planned != item.File) copies.Add(item.File);
                    }
                    completed++;
                }
                catch (Exception ex) { errors.Add(item.Name + " — " + ex.Message); }
            }, (count, stopped) =>
            {
                summary.Text = completed + (import ? " imported" : " exported") + "   |   " + errors.Count + " skipped";
                if (copies.Count > 0) errors.Add("Newer files preserved. Keep .bimtd-name beside each versioned copy.");
                if (errors.Count > 0) Alert(summary.Text + Environment.NewLine + string.Join(Environment.NewLine, errors.Concat(copies).Take(15)));
            });
        }

        // A version-specific copy should still load under the original family name.
        static void LoadLibraryFile(DB.Document doc, string path)
        {
            string alias = path + ".bimtd-name";
            string folder = null, copy = null;
            try
            {
                if (IO.File.Exists(alias))
                {
                    string name = IO.File.ReadAllText(alias);
                    if (name != SafeName(name) || name != IO.Path.GetFileName(name) || name.Length > 240)
                        throw new IO.InvalidDataException("Invalid original family name.");
                    folder = IO.Directory.CreateDirectory(IO.Path.Combine(IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
                    copy = IO.Path.Combine(folder, name + ".rfa");
                    IO.File.Copy(path, copy);
                    path = copy;
                }
                DB.Family family;
                if (!doc.LoadFamily(path, new ModifyFamiliesService.PreserveTypeValues(IO.Path.GetFileNameWithoutExtension(path)), out family))
                    throw new InvalidOperationException("Unchanged or could not load.");
            }
            finally
            {
                if (copy != null && IO.File.Exists(copy)) IO.File.Delete(copy);
                if (folder != null && !IO.Directory.EnumerateFileSystemEntries(folder).Any()) IO.Directory.Delete(folder);
            }
        }

        void SaveFamily(DB.Document doc, LibraryRow row)
        {
            if (row.Link != null)
            {
                var link = doc.GetElement(row.Link) as DB.RevitLinkInstance;
                if (link == null || (doc = link.GetLinkDocument()) == null) throw new InvalidOperationException("Link is no longer loaded.");
            }
            var family = doc.GetElement(row.Id) as DB.Family;
            if (family == null || family.Name != row.Name) throw new InvalidOperationException("Refresh the family list.");
            var path = row.File;
            if (IO.File.Exists(path))
            {
                int stored, year;
                if (!int.TryParse(VersionOf(path), out stored) || !int.TryParse(doc.Application.VersionNumber, out year))
                    throw new InvalidOperationException("Unable to verify the existing file version.");
                if (stored > year)
                {
                    path = IO.Path.Combine(row.Folder, IO.Path.GetFileNameWithoutExtension(path) + " (Revit " + year + ").rfa");
                    if (IO.File.Exists(path)) throw new InvalidOperationException("A copy already exists at " + path);
                }
            }
            if (IO.File.Exists(path + ".bimtd-name") && IO.File.ReadAllText(path + ".bimtd-name") != row.Name)
                throw new InvalidOperationException("The destination is a versioned copy of another family.");
            if (path.Length > 259) throw new IO.PathTooLongException("Choose a shorter folder.");
            IO.Directory.CreateDirectory(row.Folder);
            string staging = IO.Path.Combine(row.Folder, "." + Guid.NewGuid().ToString("N") + ".rfa");
            try
            {
                var editor = doc.EditFamily(family);
                try { editor.SaveAs(staging); }
                finally { editor.Close(false); }
                if (!IO.File.Exists(path)) IO.File.Move(staging, path);
                else ReplaceLibraryFile(staging, path, settings);
                if (path != row.File)
                {
                    IO.File.WriteAllText(path + ".bimtd-name", row.Name);
                    row.File = path;
                }
            }
            finally { if (IO.File.Exists(staging)) IO.File.Delete(staging); }
        }

        internal static void ReplaceLibraryFile(string staging, string path, LibrarySettings settings)
        {
            var folder = IO.Path.GetDirectoryName(path);
            var archive = IO.Path.Combine(folder, "zBackup");
            string stem = IO.Path.GetFileNameWithoutExtension(path);
            string prefix = stem + ".";
            if (IO.Directory.Exists(archive) && (IO.File.GetAttributes(archive) & IO.FileAttributes.ReparsePoint) != 0)
                throw new IO.IOException("Select a folder with a local zBackup directory.");
            string backup = null;
            if (!settings.DeleteBackups)
            {
                IO.Directory.CreateDirectory(archive);
                backup = IO.Path.Combine(archive, prefix + DateTime.UtcNow.ToString("yyyyMMddHHmmssfffffff") + ".rfa");
            }
            IO.File.Replace(staging, path, backup);
            var pattern = new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(prefix) +
                @"(?:\d{4}|\d{21})\.rfa$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            foreach (var file in new IO.DirectoryInfo(folder).GetFiles("*.rfa").Where(f => pattern.IsMatch(f.Name)))
            {
                if (settings.DeleteBackups) file.Delete();
                else if (!IO.File.Exists(IO.Path.Combine(archive, file.Name))) file.MoveTo(IO.Path.Combine(archive, file.Name));
            }
            if (IO.Directory.Exists(archive))
                foreach (var file in new IO.DirectoryInfo(archive).GetFiles("*.rfa").Where(f => pattern.IsMatch(f.Name))
                    .OrderByDescending(f => f.LastWriteTimeUtc).Skip(settings.DeleteBackups ? 0 : settings.Maximum))
                    file.Delete();
        }
    }
}
