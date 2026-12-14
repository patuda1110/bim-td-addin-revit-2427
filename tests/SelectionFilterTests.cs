using System;
using System.Collections.Generic;
using System.Linq;
using BimTd.Revit;

internal static class SelectionFilterTests
{
    private static int failures;
    private static int count;
    private static SelectionField Field(SelectionFieldKind kind) { return new SelectionField { Key = "f", Label = "Field", Kind = kind }; }
    private static SelectionValue Value(string key, string text, double? number) { return new SelectionValue { Key = key, Text = text, Number = number, HasValue = true }; }
    private static SelectionRecord Record(string id, SelectionValue value) { return new SelectionRecord(id, id, delegate(string key) { return value; }); }
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    private static void Test(string name, Action action)
    {
        count++;
        try { action(); Console.WriteLine("PASS " + name); }
        catch (Exception ex) { failures++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
    }
    private static string Ids(IEnumerable<SelectionRecord> records) { return string.Join(",", records.Select(r => r.Id)); }
    private static void Matches(SelectionFieldKind kind, SelectionComparison comparison, string text, double? number, string expected, params SelectionRecord[] records)
    {
        Check(Ids(SelectionFilter.Apply(records, Field(kind), new SelectionRule { Comparison = comparison, Text = text, Number = number })) == expected, "Wrong matching records");
    }
    public static int Main()
    {
        Test("record caches both found and missing values", delegate {
            int calls = 0;
            var record = new SelectionRecord("1", "One", delegate(string key) { calls++; return key == "found" ? Value("k", "Text", null) : null; });
            Check(object.ReferenceEquals(record.Get("found"), record.Get("found")), "Found value not cached");
            Check(record.Get("missing") == null && record.Get("missing") == null && calls == 2, "Missing value not cached");
        });
        Test("choice identity distinguishes identical labels", delegate {
            var records = new[] { Record("1", Value("a", "Same", null)), Record("2", Value("b", "Same", null)) };
            Check(Ids(SelectionFilter.Apply(records, Field(SelectionFieldKind.Choice), new SelectionRule { ChoiceKey = "b" })) == "2", "Choice matched display text");
        });
        Test("choice values remain distinct and sorted after upstream filter", delegate {
            var records = new[] { Record("1", Value("z", "Zulu", null)), Record("2", Value("a", "Alpha", null)), Record("3", Value("b", "Alpha", null)), Record("4", Value("a", "Alpha", null)), Record("5", null) };
            Check(string.Join(",", SelectionFilter.Choices(records, Field(SelectionFieldKind.Choice)).Select(v => v.Key)) == "a,b,z", "Incorrect choices");
            var narrowed = SelectionFilter.Apply(records, Field(SelectionFieldKind.Choice), new SelectionRule { ChoiceKey = "z" });
            Check(string.Join(",", SelectionFilter.Choices(narrowed, Field(SelectionFieldKind.Choice)).Select(v => v.Key)) == "z", "Downstream choices ignored upstream result");
        });
        var textRecords = new[] { Record("missing", null), Record("empty", Value("empty", "", null)), Record("a", Value("a", "Alpha Beta", null)), Record("b", Value("b", "BETA", null)) };
        Test("text comparisons use case insensitive matching", delegate {
            Matches(SelectionFieldKind.Text, SelectionComparison.Equal, "beta", null, "b", textRecords);
            Matches(SelectionFieldKind.Text, SelectionComparison.NotEqual, "beta", null, "empty,a", textRecords);
            Matches(SelectionFieldKind.Text, SelectionComparison.Contains, "BETA", null, "a,b", textRecords);
            Matches(SelectionFieldKind.Text, SelectionComparison.DoesNotContain, "beta", null, "empty", textRecords);
            Matches(SelectionFieldKind.Text, SelectionComparison.StartsWith, "ALP", null, "a", textRecords);
            Matches(SelectionFieldKind.Text, SelectionComparison.EndsWith, "beta", null, "a,b", textRecords);
        });
        Test("empty predicates deliberately include missing", delegate {
            Matches(SelectionFieldKind.Text, SelectionComparison.IsEmpty, null, null, "missing,empty", textRecords);
            Matches(SelectionFieldKind.Text, SelectionComparison.HasValue, null, null, "a,b", textRecords);
            var absent = new[] { Record("unset", new SelectionValue { Text = "placeholder", HasValue = false }), Record("empty", Value("empty", "", null)) };
            Matches(SelectionFieldKind.Text, SelectionComparison.IsEmpty, null, null, "unset,empty", absent);
        });
        Test("numbers compare underlying values including absolute and relative tolerance", delegate {
            var numbers = new[] { Record("missing", null), Record("zero", Value("0", "0", 0)), Record("near", Value("n", "n", 5e-10)), Record("two", Value("2", "2", 2)), Record("large", Value("l", "l", 1e9 + 0.5)) };
            Matches(SelectionFieldKind.Number, SelectionComparison.Equal, null, 0, "zero,near", numbers);
            Matches(SelectionFieldKind.Number, SelectionComparison.Equal, null, 1e9, "large", numbers);
            Matches(SelectionFieldKind.Number, SelectionComparison.NotEqual, null, 0, "two,large", numbers);
            Matches(SelectionFieldKind.Number, SelectionComparison.Greater, null, 0, "two,large", numbers);
            Matches(SelectionFieldKind.Number, SelectionComparison.GreaterOrEqual, null, 2, "two,large", numbers);
            Matches(SelectionFieldKind.Number, SelectionComparison.Less, null, 2, "zero,near", numbers);
            Matches(SelectionFieldKind.Number, SelectionComparison.LessOrEqual, null, 0, "zero,near", numbers);
            Matches(SelectionFieldKind.Number, SelectionComparison.HasValue, null, null, "zero,near,two,large", numbers);
        });
        Test("adjacent large integer values compare exactly", delegate {
            var field = Field(SelectionFieldKind.Number);
            field.IsInteger = true;
            var numbers = new[] { Record("a", Value("a", "1000000000", 1000000000)), Record("b", Value("b", "1000000001", 1000000001)) };
            Check(Ids(SelectionFilter.Apply(numbers, field, new SelectionRule { Number = 1000000000, Comparison = SelectionComparison.Equal })) == "a", "Adjacent integer matched equality");
            Check(Ids(SelectionFilter.Apply(numbers, field, new SelectionRule { Number = 1000000000, Comparison = SelectionComparison.Greater })) == "b", "Adjacent larger integer excluded");
        });
        Test("stored integer filters reject fractions and overflow but text preserves numeric-looking values", delegate {
            var integer = Field(SelectionFieldKind.Number);
            integer.IsInteger = true;
            foreach (double value in new[] { 1.5, (double)Int32.MaxValue + 1, (double)Int32.MinValue - 1 })
                Check(SelectionFilter.Validate(integer, new SelectionRule { Number = value }) != null, "Invalid integer accepted");
            Check(SelectionFilter.Validate(integer, new SelectionRule { Number = Int32.MinValue }) == null, "Valid integer rejected");
            var text = Field(SelectionFieldKind.Text);
            Check(SelectionFilter.Validate(text, new SelectionRule { Text = "001" }) == null, "Numeric text rejected");
            text.Key = "element-id";
            Check(SelectionFilter.Validate(text, new SelectionRule { Text = "12x" }) != null, "Malformed element ID accepted");
            Check(SelectionFilter.Validate(text, new SelectionRule { Text = "4294967296" }) == null, "64-bit element ID rejected");
        });
        Test("invalid rules are pending and never silently match all", delegate {
            var invalid = new[] {
                new { Field = Field(SelectionFieldKind.Text), Rule = new SelectionRule { Text = " " } },
                new { Field = Field(SelectionFieldKind.Text), Rule = new SelectionRule { Comparison = SelectionComparison.Contains, Text = "" } },
                new { Field = Field(SelectionFieldKind.Text), Rule = new SelectionRule { Comparison = SelectionComparison.Greater, Text = "x" } },
                new { Field = Field(SelectionFieldKind.Number), Rule = new SelectionRule { Number = double.NaN } },
                new { Field = Field(SelectionFieldKind.Number), Rule = new SelectionRule { Number = double.PositiveInfinity } },
                new { Field = Field(SelectionFieldKind.Number), Rule = new SelectionRule() },
                new { Field = Field(SelectionFieldKind.Number), Rule = new SelectionRule { Comparison = SelectionComparison.Contains, Number = 1 } },
                new { Field = Field(SelectionFieldKind.Choice), Rule = new SelectionRule { ChoiceKey = "a", Comparison = SelectionComparison.NotEqual } },
                new { Field = Field(SelectionFieldKind.Choice), Rule = new SelectionRule() }
            };
            foreach (var item in invalid) {
                Check(!string.IsNullOrEmpty(SelectionFilter.Validate(item.Field, item.Rule)), "Invalid rule accepted");
                bool threw = false;
                try { SelectionFilter.Apply(new SelectionRecord[0], item.Field, item.Rule); } catch (ArgumentException) { threw = true; }
                Check(threw, "Invalid Apply did not throw");
            }
        });
        Console.WriteLine("Tests: " + count + "; failed: " + failures);
        return failures == 0 ? 0 : 1;
    }
}
