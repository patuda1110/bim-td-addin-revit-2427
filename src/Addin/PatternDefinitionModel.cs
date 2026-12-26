using System;
using System.Collections.Generic;
using System.Linq;

namespace BimTd.Revit
{
    internal sealed class PatternDefinition
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string ClassKey { get; set; }
        public string Group { get; set; }
        public string Details { get; set; }
        public bool InUse { get; set; }
        public bool Protected { get; set; }
        public string ProtectedReason { get; set; }
    }

    internal sealed class PatternRename
    {
        public string Id { get; set; }
        public string ExpectedName { get; set; }
        public string NewName { get; set; }
        public string ClassKey { get; set; }
        public string Group { get; set; }
    }

    internal sealed class PatternActionResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public int Changed { get; set; }
    }

    internal sealed class MaterialIdentityChoice
    {
        internal MaterialIdentityChoice(string value, string label) { Value = value; Label = label; }
        public string Value { get; private set; }
        public string Label { get; private set; }
    }

    internal sealed class MaterialIdentityField
    {
        internal MaterialIdentityField(string key, string label, string value, bool editable,
            IList<MaterialIdentityChoice> choices = null)
        {
            Key = key; Label = label; OriginalValue = Value = value;
            IsEditable = editable; Choices = choices;
        }

        internal string Key { get; private set; }
        internal string Label { get; private set; }
        internal string OriginalValue { get; private set; }
        internal string Value { get; set; }
        internal bool IsEditable { get; private set; }
        internal IList<MaterialIdentityChoice> Choices { get; private set; }
    }

    internal static class PatternDefinitionPolicy
    {
        internal const string MaterialKey = "material";
        private static readonly char[] InvalidNameCharacters = { '\\', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~' };

        public static bool IsClass(string key) { return key == "fill" || key == "line" || key == "style" || key == MaterialKey; }

        public static bool IsSystemLineStyle(string id, string name)
        {
            long value;
            return (Int64.TryParse(id, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value) && value < 0)
                || (!String.IsNullOrEmpty(name) && name.StartsWith("<", StringComparison.Ordinal) && name.EndsWith(">", StringComparison.Ordinal));
        }

        public static string ValidateRename(IList<PatternDefinition> current, IList<PatternRename> requests)
        {
            if (requests == null || requests.Count == 0) return "Select at least one definition to rename.";
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var request in requests)
            {
                if (request == null) return "The rename request is invalid. Refresh the list.";
                string error = ValidateSnapshot(current, request.Id, request.ExpectedName, request.ClassKey, request.Group);
                if (error != null) return error;
                if (names.ContainsKey(request.Id)) return "A definition was included more than once.";
                if (String.IsNullOrWhiteSpace(request.NewName)) return "Definition names cannot be empty.";
                if (request.NewName != request.NewName.Trim()) return "Remove leading or trailing spaces from definition names.";
                if (request.NewName.IndexOfAny(InvalidNameCharacters) >= 0 || request.NewName.Any(Char.IsControl) ||
                    (request.ClassKey != "fill" && request.NewName.IndexOf(':') >= 0))
                    return "The new name for \"" + request.ExpectedName + "\" (Element ID " + request.Id + ") contains invalid characters.";
                names.Add(request.Id, request.NewName);
            }
            foreach (var request in requests.Where(item => item.NewName != item.ExpectedName))
            {
                foreach (var definition in current)
                {
                    if (definition.Id == request.Id || definition.ClassKey != request.ClassKey ||
                        (request.ClassKey != MaterialKey && definition.Group != request.Group)) continue;
                    string finalName;
                    if (!names.TryGetValue(definition.Id, out finalName)) finalName = definition.Name;
                    if (String.Equals(finalName, request.NewName, StringComparison.OrdinalIgnoreCase))
                        return (request.ClassKey == MaterialKey ? "A material already uses this name: "
                            : "Definition names must be unique within their class and group: ") + request.NewName;
                }
            }
            return null;
        }

        public static string ValidateDelete(IList<PatternDefinition> current, IList<PatternDefinition> selected)
        {
            if (selected == null || selected.Count == 0) return "Select at least one definition to delete.";
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var definition in selected)
            {
                if (definition == null) return "The selection is invalid. Refresh the list.";
                if (definition.ClassKey == MaterialKey) return "Material deletion is not available in Pattern.";
                string error = ValidateSnapshot(current, definition.Id, definition.Name, definition.ClassKey, definition.Group);
                if (error != null) return error;
                if (current.Any(item => item.Id == definition.Id && item.InUse))
                    return definition.Name + " is in use. Nothing was deleted.";
                if (!ids.Add(definition.Id)) return "A definition was included more than once.";
            }
            return null;
        }

        private static string ValidateSnapshot(IList<PatternDefinition> current, string id, string name, string classKey, string group)
        {
            if (!IsClass(classKey) || String.IsNullOrEmpty(id)) return "The definition class or ID is invalid.";
            var live = current.FirstOrDefault(x => x.Id == id);
            if (live == null || live.Name != name || live.ClassKey != classKey || live.Group != group)
                return "The definition changed or is unavailable. Refresh the list and try again.";
            if (classKey == "style" && IsSystemLineStyle(live.Id, live.Name)) return "This system line style is protected.";
            if (live.Protected) return String.IsNullOrEmpty(live.ProtectedReason) ? "This system pattern is protected." : live.ProtectedReason;
            return null;
        }

        public static string ValidateDeletedIds(IEnumerable<string> requested, IEnumerable<string> actual)
        {
            return ValidateDeletedIds(requested, actual, new string[0]);
        }

        public static string ValidateDeletedIds(IEnumerable<string> requested, IEnumerable<string> actual, IEnumerable<string> ownedIds)
        {
            var required = new HashSet<string>(requested, StringComparer.Ordinal);
            var deleted = new HashSet<string>(actual, StringComparer.Ordinal);
            var permitted = new HashSet<string>(required, StringComparer.Ordinal);
            permitted.UnionWith(ownedIds);
            if (!required.IsSubsetOf(deleted) || !deleted.IsSubsetOf(permitted))
                return "Revit would delete additional elements or did not delete every selected definition. All changes were rolled back.";
            return null;
        }
    }
}
