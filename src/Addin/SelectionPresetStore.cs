using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
namespace BimTd.Revit
{
    [DataContract] internal sealed class SelectionPreset
    {
        [DataMember(IsRequired = true)] public int FormatVersion = 1;
        [DataMember(IsRequired = true)] public string Name;
        [DataMember(IsRequired = true)] public string ContextId;
        [DataMember(IsRequired = true)] public bool CurrentViewOnly;
        [DataMember(IsRequired = true)] public List<SelectionPresetRule> Rules;
        public override string ToString() { return Name; }
    }
    [DataContract] internal sealed class SelectionPresetRule
    {
        [DataMember(IsRequired = true)] public string FieldKey;
        [DataMember(EmitDefaultValue = false)] public string FieldLabel;
        [DataMember(EmitDefaultValue = false)] public string ValueLabel;
        [DataMember] public string ChoiceKey;
        [DataMember] public string Text;
        [DataMember(IsRequired = true)] public int Comparison;
        [DataMember] public double? Number;
    }
    internal sealed class SelectionPresetStore
    {
        private const int MaximumBytes = 1024 * 1024;
        private const int MaximumPresets = 1000;
        private readonly string folder;

        internal SelectionPresetStore(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) throw new ArgumentException("Choose a folder for saved filters.", "folder");
            this.folder = Path.GetFullPath(folder);
        }

        internal static string DefaultFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BIM TD", "Selection Filters"); }
        }

        internal IList<SelectionPreset> Load(string contextId)
        {
            ValidateContext(contextId);
            var result = new List<SelectionPreset>();
            if (!Directory.Exists(folder)) return result;
            string prefix = Hash(contextId) + "-";
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in Directory.EnumerateFiles(folder, prefix + "*.json", SearchOption.TopDirectoryOnly))
            {
                if (result.Count >= MaximumPresets) throw new InvalidDataException("The model has more than the maximum of 1000 saved filters.");
                try
                {
                    SelectionPreset preset;
                    using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        if (stream.Length == 0 || stream.Length > MaximumBytes) throw new InvalidDataException("The saved filter file size is invalid.");
                        preset = (SelectionPreset)Serializer().ReadObject(stream);
                    }
                    string name = Validate(preset);
                    if (!string.Equals(preset.ContextId, contextId, StringComparison.Ordinal)) throw new InvalidDataException("The saved filter belongs to a different model.");
                    if (!string.Equals(Path.GetFileName(path), FileName(contextId, name), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The saved filter filename does not match its contents.");
                    if (!names.Add(name)) throw new InvalidDataException("The saved filter data contains duplicate names.");
                    preset.Name = name;
                    result.Add(preset);
                }
                catch (SerializationException e) { throw Corrupt(path, e); }
                catch (XmlException e) { throw Corrupt(path, e); }
                catch (ArgumentException e) { throw Corrupt(path, e); }
                catch (InvalidDataException e) { throw Corrupt(path, e); }
            }
            result.Sort(delegate(SelectionPreset a, SelectionPreset b) { return StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name); });
            return result;
        }

        internal void Save(SelectionPreset preset)
        {
            Write(preset, false);
        }

        internal void Update(SelectionPreset preset)
        {
            Write(preset, true);
        }

        private void Write(SelectionPreset preset, bool update)
        {
            string name = Validate(preset);
            IList<SelectionPreset> existing = Load(preset.ContextId);
            SelectionPreset match = null;
            foreach (SelectionPreset item in existing)
                if (string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)) { match = item; break; }
            if (update)
            {
                if (match == null) throw new FileNotFoundException("The saved filter no longer exists. Return to Elements and choose another filter.");
                name = match.Name;
            }
            else
            {
                if (match != null) throw new IOException("A filter with this name already exists. Choose a different name.");
                if (existing.Count >= MaximumPresets) throw new IOException("The model has reached the maximum of 1000 saved filters.");
            }
            // Normalize a copy so failed saves do not modify the caller's input.
            var normalized = new SelectionPreset { Name = name, ContextId = preset.ContextId, CurrentViewOnly = preset.CurrentViewOnly, Rules = preset.Rules };
            byte[] content;
            using (var buffer = new MemoryStream())
            {
                Serializer().WriteObject(buffer, normalized);
                if (buffer.Length > MaximumBytes) throw new ArgumentException("The filter exceeds the maximum size of 1 MB.", "preset");
                content = buffer.ToArray();
            }
            Directory.CreateDirectory(folder);
            string destination = Path.Combine(folder, FileName(preset.ContextId, name));
            string temporary = Path.Combine(folder, "." + Guid.NewGuid().ToString("N") + ".tmp");
            bool ownsTemporary = false;
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownsTemporary = true;
                    stream.Write(content, 0, content.Length);
                    stream.Flush(true);
                }
                if (update) File.Replace(temporary, destination, null);
                else
                {
                    try { File.Move(temporary, destination); }
                    catch (IOException e)
                    {
                        if (File.Exists(destination)) throw new IOException("A filter with this name already exists. Choose a different name.", e);
                        throw;
                    }
                }
            }
            finally { if (ownsTemporary && File.Exists(temporary)) File.Delete(temporary); }
        }

        internal SelectionPreset Delete(string contextId, string name)
        {
            ValidateContext(contextId);
            string normalizedName = ValidateName(name, "name");
            SelectionPreset selected = null;
            foreach (SelectionPreset preset in Load(contextId))
                if (string.Equals(preset.Name, normalizedName, StringComparison.OrdinalIgnoreCase)) selected = preset;
            if (selected == null) throw new FileNotFoundException("The saved filter no longer exists. Refresh the list and choose another filter.");
            string path = Path.Combine(folder, FileName(contextId, selected.Name));
            try
            {
                if (!File.Exists(path)) throw new FileNotFoundException("The saved filter no longer exists. Refresh the list and choose another filter.");
                File.Delete(path);
            }
            catch (UnauthorizedAccessException e) { throw new IOException("The saved filter could not be deleted. Check folder permissions and try again. " + e.Message, e); }
            catch (IOException e) { throw new IOException("The saved filter could not be deleted. Refresh the list and try again. " + e.Message, e); }
            return selected;
        }

        private static DataContractJsonSerializer Serializer()
        {
            return new DataContractJsonSerializer(typeof(SelectionPreset), new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = 10000 });
        }

        private static string Validate(SelectionPreset preset)
        {
            if (preset == null) throw new ArgumentNullException("preset");
            if (preset.FormatVersion != 1) throw new ArgumentException("This saved filter format version is not supported.", "preset");
            string name = ValidateName(preset.Name, "preset");
            ValidateContext(preset.ContextId);
            if (preset.Rules == null || preset.Rules.Count == 0 || preset.Rules.Count > 100) throw new ArgumentException("Filters must contain between 1 and 100 rules.", "preset");
            foreach (SelectionPresetRule rule in preset.Rules)
            {
                if (rule == null || string.IsNullOrWhiteSpace(rule.FieldKey)) throw new ArgumentException("Choose a property for each rule.", "preset");
                if (!Enum.IsDefined(typeof(SelectionComparison), rule.Comparison)) throw new ArgumentException("Choose a valid comparison.", "preset");
                if (rule.Number.HasValue && (double.IsNaN(rule.Number.Value) || double.IsInfinity(rule.Number.Value))) throw new ArgumentException("Numeric values must be finite.", "preset");
            }
            return name;
        }

        private static string ValidateName(string value, string parameterName)
        {
            string name = (value ?? string.Empty).Trim();
            if (name.Length == 0 || name.Length > 80) throw new ArgumentException("Filter names must contain between 1 and 80 characters.", parameterName);
            // Check the original too: control characters must not disappear during Trim.
            foreach (char character in value)
                if (char.IsControl(character)) throw new ArgumentException("Filter names cannot contain control characters.", parameterName);
            return name;
        }

        private static void ValidateContext(string contextId)
        {
            if (string.IsNullOrWhiteSpace(contextId)) throw new ArgumentException("The filter model context is missing.", "contextId");
        }

        private static string FileName(string contextId, string name) { return Hash(contextId) + "-" + Hash(name.ToUpperInvariant()) + ".json"; }

        private static string Hash(string value)
        {
            using (SHA256 algorithm = SHA256.Create())
            {
                byte[] bytes = algorithm.ComputeHash(Encoding.UTF8.GetBytes(value));
                var result = new StringBuilder(bytes.Length * 2);
                foreach (byte item in bytes) result.Append(item.ToString("x2"));
                return result.ToString();
            }
        }

        private static InvalidDataException Corrupt(string path, Exception cause)
        {
            return new InvalidDataException("The saved filter file is corrupt or invalid: " + Path.GetFileName(path) + ". " + cause.Message, cause);
        }
    }
}
