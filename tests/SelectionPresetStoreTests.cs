using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BimTd.Revit;

internal static class SelectionPresetStoreTests
{
    private static int passed;
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Throws<T>(Action action) where T : Exception
    {
        try { action(); } catch (T e) { Check(!string.IsNullOrWhiteSpace(e.Message), "Clear exception message required"); return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
    private static SelectionPreset Preset(string name, string context)
    {
        return new SelectionPreset { Name = name, ContextId = context, CurrentViewOnly = true,
            Rules = new List<SelectionPresetRule> {
                new SelectionPresetRule { FieldKey = "length", FieldLabel = "Length", ValueLabel = "123.46 mm", Comparison = 7, Number = 0.12345678901234566, Text = "formatted value" },
                new SelectionPresetRule { FieldKey = "type", Comparison = 0, ChoiceKey = "type:123" },
                new SelectionPresetRule { FieldKey = "notes", Comparison = 10 }
            } };
    }
    private static void Run(string name, Action<string, SelectionPresetStore> test)
    {
        string folder = Path.Combine(Path.GetTempPath(), "btd-preset-" + Guid.NewGuid().ToString("N"));
        try { test(folder, new SelectionPresetStore(folder)); passed++; Console.WriteLine("PASS " + name); }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
    private static void Rewrite(string path, SelectionPreset preset)
    {
        using (var stream = File.Create(path)) new DataContractJsonSerializer(typeof(SelectionPreset)).WriteObject(stream, preset);
    }
    private static string Hash(string text)
    {
        using (var algorithm = SHA256.Create()) return BitConverter.ToString(algorithm.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
    }
    private static void Main()
    {
        Run("roundtrip preserves ordered rules, scope and raw number", delegate(string folder, SelectionPresetStore store) {
            var original = Preset("  Walls  ", "model A"); store.Save(original);
            var loaded = new SelectionPresetStore(folder).Load("model A");
            Check(loaded.Count == 1 && loaded[0].Name == "Walls" && loaded[0].ToString() == "Walls", "Normalized name");
            Check(loaded[0].ContextId == "model A" && loaded[0].CurrentViewOnly, "Scope/context");
            Check(loaded[0].Rules.Count == 3 && loaded[0].Rules[1].ChoiceKey == "type:123" && loaded[0].Rules[2].Comparison == 10, "Ordered rules");
            Check(loaded[0].Rules[0].Number == original.Rules[0].Number && loaded[0].Rules[0].Text == "formatted value", "Raw numeric precision/text");
            Check(loaded[0].Rules[0].FieldLabel == "Length" && loaded[0].Rules[0].ValueLabel == "123.46 mm", "Optional display labels preserved");
            Check(loaded[0].Rules[1].FieldLabel == null && loaded[0].Rules[1].ValueLabel == null, "Missing optional labels remain readable");
            Check(loaded[0].Rules[2].Number == null && loaded[0].Rules[2].ChoiceKey == null, "Empty predicate");
            Check(Directory.GetFiles(folder).Length == 1, "No temporary files");
        });
        Run("model isolation", delegate(string folder, SelectionPresetStore store) {
            store.Save(Preset("Same", "A")); store.Save(Preset("Same", "B"));
            Check(store.Load("A").Single().ContextId == "A" && store.Load("B").Single().ContextId == "B", "Isolation");
            Check(store.Load("C").Count == 0, "Unknown context");
        });
        Run("update replaces only the existing named filter in its model", delegate(string folder, SelectionPresetStore store) {
            store.Save(Preset("Walls", "A"));
            store.Save(Preset("Walls", "B"));
            store.Save(Preset("Other", "A"));
            var changed = Preset(" wALLS ", "A");
            changed.CurrentViewOnly = false;
            changed.Rules.RemoveAt(1);
            store.Update(changed);
            var edited = store.Load("A").Single(preset => preset.Name == "Walls");
            Check(!edited.CurrentViewOnly && edited.Rules.Count == 2, "Update did not store the revised scope and rules.");
            Check(store.Load("B").Single().CurrentViewOnly && store.Load("A").Single(preset => preset.Name == "Other").Rules.Count == 3, "Update changed an unrelated filter.");
            Throws<FileNotFoundException>(delegate { store.Update(Preset("Missing", "A")); });
            Check(Directory.GetFiles(folder).Length == 3, "Update created a new file or left temporary data.");
            string target = Path.Combine(folder, Hash("A") + "-" + Hash("WALLS") + ".json");
            using (var stream = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read))
                Throws<IOException>(delegate { store.Update(Preset("Walls", "A")); });
            Check(store.Load("A").Single(preset => preset.Name == "Walls").Rules.Count == 2 && Directory.GetFiles(folder).Length == 3, "Failed update left changed or temporary data.");
        });
        Run("delete removes only the selected model preset", delegate(string folder, SelectionPresetStore store) {
            store.Save(Preset("Same", "A")); store.Save(Preset("Same", "B")); store.Save(Preset("Keep", "A"));
            var before = Directory.GetFiles(folder).ToDictionary(path => path, File.ReadAllText);
            string nested = Path.Combine(folder, "nested"); Directory.CreateDirectory(nested);
            string nestedFile = Path.Combine(nested, "keep.json"); File.WriteAllText(nestedFile, "untouched");
            store.Delete("A", "Same");
            Check(store.Load("A").Single().Name == "Keep", "Other current-model preset retained");
            Check(store.Load("B").Single().Name == "Same", "Same name in another model retained");
            Check(Directory.GetFiles(folder).Length == 2, "Exactly one preset removed");
            foreach (string path in Directory.GetFiles(folder)) Check(File.ReadAllText(path) == before[path], "Remaining data unchanged");
            Check(File.ReadAllText(nestedFile) == "untouched", "Nested files untouched");
        });
        Run("delete normalizes case and surrounding spaces", delegate(string folder, SelectionPresetStore store) {
            store.Save(Preset(" Walls ", "A")); store.Delete("A", " wALLS ");
            Check(store.Load("A").Count == 0 && Directory.GetFiles(folder).Length == 0, "Normalized match deleted");
            store.Save(Preset("Walls", "A")); Check(store.Load("A").Single().Name == "Walls", "Deleted name can be reused");
        });
        Run("missing or invalid delete leaves existing data unchanged", delegate(string folder, SelectionPresetStore store) {
            Throws<IOException>(delegate { store.Delete("A", "Absent"); });
            Check(!Directory.Exists(folder), "Missing deletion does not create storage");
            store.Save(Preset("Keep", "A")); var path = Directory.GetFiles(folder).Single(); string content = File.ReadAllText(path);
            Throws<IOException>(delegate { store.Delete("A", "Absent"); });
            Throws<IOException>(delegate { store.Delete("B", "Keep"); });
            foreach (string name in new [] { null, "", "  ", "bad\nname", "\nKeep", new string('x', 81) })
                Throws<ArgumentException>(delegate { store.Delete("A", name); });
            foreach (string context in new [] { null, "", "  " })
                Throws<ArgumentException>(delegate { store.Delete(context, "Keep"); });
            Check(Directory.GetFiles(folder).Length == 1 && File.ReadAllText(path) == content, "Validation and missing-name errors preserve data");
        });
        Run("corrupt current model blocks delete before any data changes", delegate(string folder, SelectionPresetStore store) {
            store.Save(Preset("Keep", "A")); store.Save(Preset("Broken", "A")); store.Save(Preset("Keep", "B"));
            string broken = Path.Combine(folder, Hash("A") + "-" + Hash("BROKEN") + ".json"); File.WriteAllText(broken, "{oops");
            var before = Directory.GetFiles(folder).ToDictionary(path => path, File.ReadAllText);
            Throws<InvalidDataException>(delegate { store.Delete("A", "Keep"); });
            Throws<InvalidDataException>(delegate { store.Delete("A", "Broken"); });
            Check(Directory.GetFiles(folder).Length == before.Count, "Corruption blocks every deletion in this model");
            foreach (string path in Directory.GetFiles(folder)) Check(File.ReadAllText(path) == before[path], "Corruption failure preserves all bytes");
            store.Delete("B", "Keep"); Check(store.Load("B").Count == 0, "Other model corruption does not block deletion");
        });
        Run("locked delete reports failure and retains preset", delegate(string folder, SelectionPresetStore store) {
            store.Save(Preset("Keep", "A")); string path = Directory.GetFiles(folder).Single(); string content = File.ReadAllText(path);
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                Throws<IOException>(delegate { store.Delete("A", "Keep"); });
            Check(File.ReadAllText(path) == content && store.Load("A").Count == 1, "Failed deletion retains data");
        });
        Run("duplicates ignore case and surrounding spaces", delegate(string folder, SelectionPresetStore store) {
            store.Save(Preset(" Walls ", "A"));
            Throws<IOException>(delegate { store.Save(Preset("wALLS", "A")); });
            Check(store.Load("A").Count == 1 && Directory.GetFiles(folder).Length == 1, "No overwrite or temp leftovers");
        });
        Run("path names are hashed", delegate(string folder, SelectionPresetStore store) {
            store.Save(Preset("../../nested\\walls:*?", "A"));
            var file = Directory.GetFiles(folder).Single();
            Check(Path.GetFileName(file).Length == 134 && Directory.GetDirectories(folder).Length == 0, "Hash-only filenames");
            Check(store.Load("A").Count == 1, "Path-like display name preserved");
        });
        Run("corrupt current model blocks load and save", delegate(string folder, SelectionPresetStore store) {
            store.Save(Preset("One", "A")); var file = Directory.GetFiles(folder).Single(); File.WriteAllText(file, "{oops");
            Throws<InvalidDataException>(delegate { store.Load("A"); });
            Throws<InvalidDataException>(delegate { store.Save(Preset("Two", "A")); });
            store.Save(Preset("Two", "B")); Check(store.Load("B").Count == 1, "Other model unaffected");
        });
        Run("payload context and version checked", delegate(string folder, SelectionPresetStore store) {
            store.Save(Preset("One", "A")); var file = Directory.GetFiles(folder).Single();
            Rewrite(file, Preset("One", "B")); Throws<InvalidDataException>(delegate { store.Load("A"); });
            var invalid = Preset("One", "A"); invalid.FormatVersion = 2; Rewrite(file, invalid);
            Throws<InvalidDataException>(delegate { store.Load("A"); });
            File.WriteAllText(file, "{}"); Throws<InvalidDataException>(delegate { store.Load("A"); });
        });
        Run("invalid inputs rejected", delegate(string folder, SelectionPresetStore store) {
            foreach (string name in new [] { "", "  ", "bad\nname", new string('x', 81) })
                Throws<ArgumentException>(delegate { store.Save(Preset(name, "A")); });
            Throws<ArgumentException>(delegate { store.Save(Preset("ok", " ")); });
            Throws<ArgumentException>(delegate { store.Load(" "); });
            var bad = Preset("ok", "A"); bad.Rules.Clear(); Throws<ArgumentException>(delegate { store.Save(bad); });
            bad = Preset("ok", "A"); bad.Rules[0].Comparison = 12; Throws<ArgumentException>(delegate { store.Save(bad); });
            bad = Preset("ok", "A"); bad.Rules[0].FieldKey = " "; Throws<ArgumentException>(delegate { store.Save(bad); });
            foreach (double value in new [] { double.NaN, double.PositiveInfinity, double.NegativeInfinity }) {
                bad = Preset("ok", "A"); bad.Rules[0].Number = value; Throws<ArgumentException>(delegate { store.Save(bad); });
            }
            bad = Preset("ok", "A"); bad.Rules = Enumerable.Repeat(bad.Rules[0], 101).ToList(); Throws<ArgumentException>(delegate { store.Save(bad); });
            Check(!Directory.Exists(folder) || Directory.GetFiles(folder).Length == 0, "Validation before writes");
        });
        Run("oversized files rejected", delegate(string folder, SelectionPresetStore store) {
            store.Save(Preset("One", "A")); var file = Directory.GetFiles(folder).Single(); File.WriteAllText(file, new string(' ', 1024 * 1024 + 1));
            Throws<InvalidDataException>(delegate { store.Load("A"); });
            Throws<InvalidDataException>(delegate { store.Delete("A", "One"); });
            Check(new FileInfo(file).Length == 1024 * 1024 + 1, "Oversized data retained after failed deletion");
        });
        Run("oversized serialized preset leaves no temp files", delegate(string folder, SelectionPresetStore store) {
            var preset = Preset("One", "A"); preset.Rules[0].Text = new string('x', 1024 * 1024);
            Throws<ArgumentException>(delegate { store.Save(preset); });
            Check(!Directory.Exists(folder) || Directory.GetFiles(folder).Length == 0, "No temporary files after failure");
        });
        Run("concurrent duplicate saves publish exactly one file", delegate(string folder, SelectionPresetStore store) {
            var start = new ManualResetEventSlim(false);
            int successes = 0, duplicates = 0;
            var workers = Enumerable.Range(0, 8).Select(delegate(int index) {
                return Task.Factory.StartNew(delegate {
                    start.Wait();
                    try { new SelectionPresetStore(folder).Save(Preset(index % 2 == 0 ? "Walls" : " WALLS ", "A")); Interlocked.Increment(ref successes); }
                    catch (IOException) { Interlocked.Increment(ref duplicates); }
                });
            }).ToArray();
            start.Set(); Task.WaitAll(workers); start.Dispose();
            Check(successes == 1 && duplicates == 7 && store.Load("A").Count == 1, "One atomic winner");
            Check(Directory.GetFiles(folder).Length == 1, "No race temporary files");
        });
        Run("preset list bound reports error without truncation", delegate(string folder, SelectionPresetStore store) {
            Directory.CreateDirectory(folder);
            for (int index = 0; index < 1000; index++) {
                var preset = Preset("Preset" + index, "A");
                Rewrite(Path.Combine(folder, Hash("A") + "-" + Hash(preset.Name.ToUpperInvariant()) + ".json"), preset);
            }
            Check(store.Load("A").Count == 1000, "Exact limit loads fully");
            Throws<IOException>(delegate { store.Save(Preset("Extra", "A")); });
            var extra = Preset("Extra", "A");
            Rewrite(Path.Combine(folder, Hash("A") + "-" + Hash(extra.Name.ToUpperInvariant()) + ".json"), extra);
            Throws<InvalidDataException>(delegate { store.Load("A"); });
            Throws<InvalidDataException>(delegate { store.Delete("A", "Preset0"); });
            Check(Directory.GetFiles(folder).Length == 1001, "Overflow does not delete data");
        });
        Console.WriteLine("Passed " + passed + " preset store tests.");
    }
}
