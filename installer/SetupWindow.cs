using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class SetupWindow : Form
{
    static readonly Color Accent = Color.FromArgb(198, 90, 17);
    readonly CheckBox[] versions;
    readonly TextBox folder = new TextBox();
    // Visible acknowledgement for the interactive installer, not a secret or an update credential.
    const string InstallationCode = "hellotuandat";
    readonly TextBox password = new TextBox { UseSystemPasswordChar = true, AccessibleName = "Mật khẩu cài đặt",
        Anchor = AnchorStyles.Left | AnchorStyles.Right };
    readonly Button reveal = new Button { Size = new Size(36, 26), AccessibleName = "Hiện mật khẩu" };
    readonly ToolTip revealTip = new ToolTip();
    readonly Label passwordHint = new Label { AutoSize = true, ForeColor = Accent, Margin = new Padding(3, 0, 3, 12) };
    readonly Button install = new Button { Text = "Install", AutoSize = true, MinimumSize = new Size(100, 30),
        FlatStyle = FlatStyle.Flat, BackColor = Accent, ForeColor = Color.White, UseVisualStyleBackColor = false };
    readonly Button cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, MinimumSize = new Size(83, 30) };
    readonly Button browse = new Button { Text = "Browse…", MinimumSize = new Size(83, 26) };
    readonly LinkLabel all = new LinkLabel { Text = "Chọn tất cả", LinkColor = Accent, AutoSize = true,
        Anchor = AnchorStyles.Right, LinkBehavior = LinkBehavior.HoverUnderline };
    readonly Label status = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Color.DimGray };
    bool busy;

    internal SetupWindow(BtdSetup[] installed)
    {
        Text = "bimTD - Setup";
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Font;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        BackColor = Color.FromArgb(246, 247, 249);

        var layout = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(18, 14, 18, 13), ColumnCount = 2, RowCount = 10 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var heading = new Label { Text = "Cài bimTD", Font = new Font(Font.FontFamily, 15f, FontStyle.Bold),
            ForeColor = Accent, AutoSize = true, Margin = new Padding(0, 0, 0, 10) };
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(new Label { Text = typeof(BtdSetup).Assembly.GetName().Version.ToString(3),
            Anchor = AnchorStyles.Right, AutoSize = true, ForeColor = Color.DimGray }, 1, 0);

        layout.Controls.Add(new Label { Text = "Chọn phiên bản Revit", AutoSize = true,
            Font = new Font(Font, FontStyle.Bold), Anchor = AnchorStyles.Left }, 0, 1);
        layout.Controls.Add(all, 1, 1);
        all.Visible = installed.Length > 1;
        var list = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2,
            BackColor = Color.White, Padding = new Padding(8, 4, 8, 4), Margin = new Padding(3, 5, 3, 10) };
        list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        list.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        versions = new CheckBox[installed.Length];
        for (int i = 0; i < installed.Length; i++)
        {
            var package = installed[i];
            var choice = new CheckBox { Text = package.ToString(), Tag = package, AutoSize = true,
                Checked = installed.Length == 1, Dock = DockStyle.Fill, Margin = new Padding(3, 5, 3, 5) };
            versions[i] = choice;
            list.Controls.Add(choice, 0, i);
            var previous = OldPackages.RegisteredYearFolder(package.Year);
            var state = new Label { Text = previous == null ? "Cài mới" : "Cài đè", AutoSize = true,
                ForeColor = previous == null ? Color.DimGray : Accent, Anchor = AnchorStyles.Right };
            choice.AccessibleDescription = state.Text;
            list.Controls.Add(state, 1, i);
            choice.CheckedChanged += delegate { RefreshSelection(); };
        }
        layout.Controls.Add(list, 0, 2);
        layout.SetColumnSpan(list, 2);
        all.LinkClicked += delegate {
            bool check = versions.Any(item => !item.Checked);
            foreach (var item in versions) item.Checked = check;
        };

        var folderLabel = new Label { Text = "Thư mục gốc", Font = new Font(Font, FontStyle.Bold), AutoSize = true };
        layout.Controls.Add(folderLabel, 0, 3);
        var localData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (String.IsNullOrWhiteSpace(localData) || !Path.IsPathRooted(localData))
            localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        folder.Text = String.IsNullOrWhiteSpace(localData) ? String.Empty : Path.Combine(localData, "bimTD", "Packages");
        folder.MinimumSize = new Size(404, 0);
        folder.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        folder.AccessibleName = folderLabel.Text;
        layout.Controls.Add(folder, 0, 4);
        layout.Controls.Add(browse, 1, 4);
        var hint = new Label { Text = "Bộ cài tự tạo thư mục riêng cho từng năm. Chỉ các phiên bản đã chọn được cập nhật.",
            AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 0, 3, 12) };
        layout.Controls.Add(hint, 0, 5);
        layout.SetColumnSpan(hint, 2);

        layout.Controls.Add(new Label { Text = "Mật khẩu cài đặt", Font = new Font(Font, FontStyle.Bold), AutoSize = true }, 0, 6);
        var entry = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = Padding.Empty, Dock = DockStyle.Fill };
        entry.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        entry.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        entry.Controls.Add(password, 0, 0);
        entry.Controls.Add(reveal, 1, 0);
        layout.Controls.Add(entry, 0, 7);
        layout.SetColumnSpan(entry, 2);
        reveal.Paint += DrawEye;
        revealTip.SetToolTip(reveal, reveal.AccessibleName);
        Disposed += delegate { revealTip.Dispose(); };
        layout.Controls.Add(passwordHint, 0, 8);
        layout.SetColumnSpan(passwordHint, 2);
        ShowHint(false);
        password.TextChanged += delegate { ShowHint(false); };
        reveal.Click += delegate {
            int start = password.SelectionStart, length = password.SelectionLength;
            password.UseSystemPasswordChar = !password.UseSystemPasswordChar;
            reveal.AccessibleName = password.UseSystemPasswordChar ? "Hiện mật khẩu" : "Ẩn mật khẩu";
            revealTip.SetToolTip(reveal, reveal.AccessibleName);
            reveal.Invalidate();
            password.Focus();
            password.Select(start, length);
        };

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true, Margin = Padding.Empty };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(status, 0, 0);
        footer.Controls.Add(install, 1, 0);
        footer.Controls.Add(cancel, 2, 0);
        layout.Controls.Add(footer, 0, 9);
        layout.SetColumnSpan(footer, 2);
        Controls.Add(layout);
        AcceptButton = install;
        CancelButton = cancel;
        browse.Click += ChooseFolder;
        install.Click += Install;
        FormClosing += (s, e) => { if (busy) e.Cancel = true; };
        RefreshSelection();
    }

    BtdSetup[] Selection()
    {
        return versions.Where(item => item.Checked).Select(item => (BtdSetup)item.Tag).ToArray();
    }

    void RefreshSelection()
    {
        int count = versions.Count(item => item.Checked);
        all.Text = count == versions.Length ? "Bỏ chọn tất cả" : "Chọn tất cả";
        install.Enabled = count > 0 && !busy;
        install.BackColor = install.Enabled ? Accent : Color.Gainsboro;
        status.Text = "Đã chọn " + count + "/" + versions.Length + " phiên bản";
    }

    void ChooseFolder(object sender, EventArgs args)
    {
        using (var picker = new FolderBrowserDialog { Description = "Chọn thư mục gốc cho các phiên bản Revit",
            SelectedPath = Directory.Exists(folder.Text) ? folder.Text : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) })
            if (picker.ShowDialog(this) == DialogResult.OK) folder.Text = picker.SelectedPath;
    }

    void DrawEye(object sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        var state = g.Save();
        try
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float scale = Math.Min(reveal.ClientSize.Width / 30f, reveal.ClientSize.Height / 26f);
            g.TranslateTransform(reveal.ClientSize.Width / 2f, reveal.ClientSize.Height / 2f);
            g.ScaleTransform(scale, scale);
            var color = reveal.Enabled ? Accent : SystemColors.GrayText;
            using (var outline = new Pen(color, 1.6f))
            using (var pupil = new SolidBrush(color))
            {
                outline.StartCap = outline.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                g.DrawBezier(outline, -9, 0, -4, -7, 4, -7, 9, 0);
                g.DrawBezier(outline, -9, 0, -4, 7, 4, 7, 9, 0);
                g.FillEllipse(pupil, -2.6f, -2.6f, 5.2f, 5.2f);
                if (!password.UseSystemPasswordChar)
                {
                    using (var gap = new Pen(reveal.BackColor, 3.6f)) g.DrawLine(gap, -7, -7, 7, 7);
                    g.DrawLine(outline, -7, -7, 7, 7);
                }
            }
        }
        finally { g.Restore(state); }
    }

    void ShowHint(bool invalid)
    {
        passwordHint.Text = (invalid ? "Mật khẩu chưa đúng. Nhập lại   " : "Mật khẩu   ") + InstallationCode;
        passwordHint.ForeColor = invalid ? Color.Firebrick : Accent;
    }

    bool ValidatePassword()
    {
        if (String.Equals(password.Text, InstallationCode, StringComparison.Ordinal)) return true;
        ShowHint(true);
        password.Focus();
        password.SelectAll();
        return false;
    }

    async void Install(object sender, EventArgs args)
    {
        var packages = Selection();
        if (busy || packages.Length == 0 || !ValidatePassword()) return;
        var path = Environment.ExpandEnvironmentVariables(folder.Text.Trim());
        if (path.Length < 3 || !Char.IsLetter(path[0]) || path[1] != ':' || (path[2] != '\\' && path[2] != '/'))
        {
            MessageBox.Show(this, "Hãy chọn một thư mục trên ổ đĩa của máy này.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        busy = true;
        foreach (var item in versions) item.Enabled = false;
        password.Enabled = reveal.Enabled = all.Enabled = folder.Enabled = browse.Enabled = cancel.Enabled = install.Enabled = false;
        UseWaitCursor = true;
        BtdSetup.InstallResult[] results;
        try
        {
            results = await Task.Run(() => BtdSetup.InstallSelected(packages, path, BtdSetup.DetectRuntime, year =>
                Invoke(new Action(() => status.Text = "Đang cài cho Revit " + year + "…"))));
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        finally
        {
            busy = false;
            UseWaitCursor = false;
            foreach (var item in versions) item.Enabled = true;
            password.Enabled = reveal.Enabled = all.Enabled = folder.Enabled = browse.Enabled = cancel.Enabled = true;
            RefreshSelection();
        }

        int done = results.Count(r => r.Destination != null);
        var message = "Đã cài bimTD cho " + done + "/" + results.Length + " phiên bản.\r\n\r\n" +
            String.Join("\r\n", results.Select(r => r.Package + "  —  " + (r.Destination ?? ("Chưa cài được. " + r.Error))));
        var warnings = results.Where(r => r.Destination != null).Select(r => r.Package.CleanupWarning)
            .Where(w => !String.IsNullOrWhiteSpace(w)).Distinct().ToArray();
        if (warnings.Length > 0) message += "\r\n\r\n" + String.Join("\r\n", warnings);
        if (done > 0) message += "\r\n\r\nMở lại Revit và ứng dụng AI. Trong Revit, chọn bimTD → About → MCP Server.";
        if (done < results.Length)
        {
            foreach (var item in versions) item.Checked = results.Any(r => r.Package == item.Tag && r.Destination == null);
            message += "\r\n\r\nCác phiên bản chưa cài được vẫn được chọn để bạn thử lại.";
        }
        MessageBox.Show(this, message, Text, MessageBoxButtons.OK, done == results.Length && warnings.Length == 0
            ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        if (done == results.Length) Close();
    }
}
