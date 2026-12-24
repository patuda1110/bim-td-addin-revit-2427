using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

internal sealed class SetupWindow : Form
{
    readonly ComboBox versions = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly TextBox folder = new TextBox();
    readonly Button install = new Button { Text = "Install" };
    readonly Button cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
    readonly Button browse = new Button { Text = "Browse…" };

    internal SetupWindow(BtdSetup[] installed)
    {
        Text = "bimTD - Setup";
        Font = new Font("Segoe UI", 9f);
        ClientSize = new Size(592, 216);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.Font;
        BackColor = Color.FromArgb(246, 247, 249);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 12, 18, 12),
            ColumnCount = 2, RowCount = 6 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int index = 0; index < 5; index++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var heading = new Label { Text = "Cài bimTD", Font = new Font(Font.FontFamily, 15f, FontStyle.Bold),
            ForeColor = Color.FromArgb(198, 90, 17), AutoSize = true, Margin = new Padding(3, 0, 3, 10) };
        layout.Controls.Add(heading, 0, 0);
        layout.SetColumnSpan(heading, 2);

        var versionLabel = new Label { Text = "Phiên bản Revit", AutoSize = true };
        layout.Controls.Add(versionLabel, 0, 1);
        versions.Dock = DockStyle.Fill;
        versions.Items.AddRange(installed);
        versions.SelectedIndex = 0;
        versions.AccessibleName = versionLabel.Text;
        layout.Controls.Add(versions, 0, 2);

        var folderLabel = new Label { Text = "Thư mục lưu bimTD trên máy này", AutoSize = true, Margin = new Padding(3, 8, 3, 0) };
        layout.Controls.Add(folderLabel, 0, 3);
        var localData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (String.IsNullOrWhiteSpace(localData) || !Path.IsPathRooted(localData))
            localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        folder.Text = String.IsNullOrWhiteSpace(localData) ? String.Empty : Path.Combine(localData, "bimTD", "Packages");
        folder.Dock = DockStyle.Fill;
        folder.Margin = new Padding(3, 5, 3, 0);
        folder.AccessibleName = folderLabel.Text;
        layout.Controls.Add(folder, 0, 4);
        layout.Controls.Add(browse, 1, 4);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom,
            WrapContents = false, AutoSize = true, Margin = new Padding(0, 8, 0, 0) };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(install);
        layout.Controls.Add(buttons, 0, 5);
        layout.SetColumnSpan(buttons, 2);
        Controls.Add(layout);
        AcceptButton = install;
        CancelButton = cancel;
        browse.Click += ChooseFolder;
        install.Click += Install;
    }

    void ChooseFolder(object sender, EventArgs args)
    {
        using (var picker = new FolderBrowserDialog { Description = "Chọn thư mục lưu bimTD",
            SelectedPath = Directory.Exists(folder.Text) ? folder.Text : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) })
            if (picker.ShowDialog(this) == DialogResult.OK) folder.Text = picker.SelectedPath;
    }

    void Install(object sender, EventArgs args)
    {
        var package = (BtdSetup)versions.SelectedItem;
        var path = Environment.ExpandEnvironmentVariables(folder.Text.Trim());
        if (path.Length < 3 || !Char.IsLetter(path[0]) || path[1] != ':' || (path[2] != '\\' && path[2] != '/'))
        {
            MessageBox.Show(this, "Hãy chọn một thư mục trên ổ đĩa của máy này.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        UseWaitCursor = true;
        try
        {
            if (BtdSetup.DetectRuntime(package.Year) != package.Runtime)
                throw new InvalidOperationException("Phiên bản Revit đã đổi. Mở lại bộ cài để kiểm tra lại.");
            var directory = package.Install(path);
            UseWaitCursor = false;
            var message = "Đã cài bimTD cho Revit " + package.Year + ".\r\n" + directory +
                "\r\n\r\nMở lại Revit, chọn bimTD > About > MCP Server > Start Server.";
            if (String.IsNullOrWhiteSpace(package.CleanupWarning)) message += " Thoát hẳn và mở lại Claude Desktop.";
            if (!String.IsNullOrWhiteSpace(package.CleanupWarning)) message += "\r\n\r\n" + package.CleanupWarning;
            MessageBox.Show(this, message, Text, MessageBoxButtons.OK,
                String.IsNullOrWhiteSpace(package.CleanupWarning) ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            Close();
        }
        catch (Exception error)
        {
            UseWaitCursor = false;
            MessageBox.Show(this, error.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
