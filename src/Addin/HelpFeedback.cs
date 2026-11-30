using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace BimTd.Revit
{
    internal static class HelpFeedback
    {
        internal static string Folder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BIM TD", "Feedback"); }
        }

        internal static string Save(string folder, string author, string question, string description, string revitVersion)
        {
            if (String.IsNullOrWhiteSpace(description)) throw new ArgumentException("Describe the requested workflow.");
            var now = DateTimeOffset.Now;
            var filename = "Feedback-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N") + ".txt";
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, filename);
            var staging = path + ".tmp";
            var text = new StringBuilder("BIM TD Feedback").AppendLine().AppendLine()
                .Append("Requester: ").AppendLine((author ?? "").Trim())
                .Append("Created: ").AppendLine(now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture))
                .Append("Revit: ").AppendLine(revitVersion).AppendLine()
                .AppendLine("Original question").AppendLine((question ?? "").Trim()).AppendLine()
                .AppendLine("Requested workflow").AppendLine(description.Trim());
            bool ownsStaging = false;
            try
            {
                using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownsStaging = true;
                    using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) writer.Write(text.ToString());
                }
                File.Move(staging, path);
            }
            finally
            {
                if (ownsStaging && File.Exists(staging)) File.Delete(staging);
            }
            return path;
        }
    }
}
