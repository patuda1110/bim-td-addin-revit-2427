using System;
using BimTd.Revit;
class DialogTitleTests
{
    static void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); }
    static void Main()
    {
        Check(LegacyDialogTitles.Normalize("BIM TD - BIM TD — Reload") == "BIM TD - Reload", "legacy Reload duplicate removed");
        Check(LegacyDialogTitles.Normalize("BIM TD - BIM TD — Information") == "BIM TD - Information", "legacy Information duplicate removed");
        Check(LegacyDialogTitles.Normalize("BIM TD - BIM TD - Export") == "BIM TD - BIM TD - Export", "compatibility is restricted to known legacy buttons");
        Check(LegacyDialogTitles.Normalize("BIM TD - Reload") == "BIM TD - Reload", "correct caption preserved");
        Check(LegacyDialogTitles.Normalize("Other Addin - Reload") == "Other Addin - Reload", "other add-ins untouched");
        Check(LegacyDialogTitles.Normalize(null) == null, "missing caption handled");
    }
}
