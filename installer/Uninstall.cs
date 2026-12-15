using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Xml;

[assembly: AssemblyProduct("bimTD")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("bimTD Uninstall")]

internal static class Uninstall
{
    const string Title = "bimTD - Uninstall";
    const string Id = "d5ddba02-6966-4e40-bc43-7d1bb8ba8a2c";

    static string Manifest(int year)
    {
        if (year < 2024 || year > 2027) throw new ArgumentOutOfRangeException("year");
        var appData = Environment.GetEnvironmentVariable("APPDATA");
        return Path.Combine(appData, "Autodesk", "Revit", "Addins", year.ToString(), "BIMTD.Revit.addin");
    }

    static string Loader(string manifest)
    {
        if (!File.Exists(manifest)) return null;
        var xml = new XmlDocument { XmlResolver = null };
        using (var reader = XmlReader.Create(manifest, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
            xml.Load(reader);
        var entries = xml.SelectNodes("/RevitAddIns/AddIn");
        if (entries.Count != 1) return null;
        var app = entries[0];
        Guid owner;
        if (app["AddInId"] == null || !Guid.TryParse(app["AddInId"].InnerText, out owner) || owner != new Guid(Id) ||
            app["FullClassName"] == null || app["FullClassName"].InnerText != "BimTd.Loader.App" || app["Assembly"] == null)
            return null;
        return app["Assembly"].InnerText.Trim();
    }

    static bool Linked(string path)
    {
        for (var p = path; p != null; p = Path.GetDirectoryName(p))
            if ((File.Exists(p) || Directory.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                return true;
        return false;
    }

    static void CleanPackage(string root)
    {
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in OldPackages.KnownFiles())
        {
            var file = Path.GetFullPath(Path.Combine(root, entry.Key));
            if (!file.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
            if (Linked(file)) continue;
            for (var dir = Path.GetDirectoryName(file); dir.Length > root.Length; dir = Path.GetDirectoryName(dir))
                dirs.Add(dir);
            if (!File.Exists(file)) continue;
            string actual;
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(file))
                actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            if (entry.Value.Contains(actual)) File.Delete(file);
        }
        foreach (var dir in dirs.OrderByDescending(path => path.Length).Concat(new[] {root}))
            if (!Linked(dir) && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
    }

    internal static string Remove(int year)
    {
        var manifest = Manifest(year);
        var loader = Loader(manifest);
        if (String.IsNullOrEmpty(loader) || Linked(manifest))
            throw new InvalidOperationException("Không tìm thấy đăng ký bimTD hợp lệ cho Revit " + year + ".");
        string warning = null;
        // Only the EXE's revision directory is eligible for removing known, unmodified files.
        var match = Regex.Match(loader, @"^(?<root>[A-Z]:\\.+\\Revit " + year +
            @"\\" + OldPackages.PackageName + @")\\bin\\" + year +
            @"\\(?:net48|net(?:8|10)\.0-windows)\\loader\\[0-9A-F]{64}\\BimTd\.Loader\.dll$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (match.Success)
        {
            var root = match.Groups["root"].Value;
            if (String.Equals(Path.GetFullPath(root), root, StringComparison.OrdinalIgnoreCase) && !Linked(root))
            {
                if (OldPackages.RegisteredPackage(year) != null)
                    warning = OldPackages.Clean(year, root, null);
                CleanPackage(root);
            }
        }
        if (Loader(manifest) != loader) throw new IOException("Bản cài vừa thay đổi. Hãy mở lại công cụ gỡ.");
        File.Delete(manifest);
        return warning;
    }

    [STAThread]
    static void Main()
    {
        AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
        AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
        Application.EnableVisualStyles();
        try
        {
            var years = Enumerable.Range(2024, 4).Where(y => !String.IsNullOrEmpty(Loader(Manifest(y)))).ToArray();
            if (years.Length == 0)
            {
                MessageBox.Show("Tài khoản Windows này chưa cài bimTD cho Revit 2024–2027.", Title);
                return;
            }
            using (var form = new Form { Text = Title, StartPosition = FormStartPosition.CenterScreen,
                ClientSize = new Size(390, 123), FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, AutoScaleMode = AutoScaleMode.Dpi })
            {
                var label = new Label { Text = "Chọn năm Revit cần gỡ bimTD", AutoSize = true, Location = new Point(14, 15) };
                var select = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList,
                    Location = new Point(14, 41), Width = 362, DataSource = years };
                var remove = new Button { Text = "Uninstall", Location = new Point(204, 82), Size = new Size(82, 27) };
                var cancel = new Button { Text = "Cancel", Location = new Point(294, 82), Size = new Size(82, 27), DialogResult = DialogResult.Cancel };
                form.Controls.AddRange(new Control[] { label, select, remove, cancel });
                form.CancelButton = cancel;
                remove.Click += delegate {
                    int year = (int)select.SelectedItem;
                    if (MessageBox.Show(form, "Gỡ bimTD khỏi Revit " + year + " trên máy này?", Title,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                    try
                    {
                        var warning = Remove(year);
                        MessageBox.Show(form, "Đã gỡ bimTD khỏi Revit " + year + ". Mở lại Revit để kiểm tra." + (String.IsNullOrEmpty(warning) ? "" : "\r\n\r\n" + warning), Title);
                        form.Close();
                    }
                    catch (Exception e) { MessageBox.Show(form, "Chưa gỡ xong bimTD.\r\n\r\n" + e.Message, Title); }
                };
                form.ShowDialog();
            }
        }
        catch (Exception e) { MessageBox.Show(e.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
}
