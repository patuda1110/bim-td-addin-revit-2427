using System;
using BimTd.Revit;
class DialogTitleTests
{
    static void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); }
    static void Main()
    {
        Check(LegacyDialogTitles.Normalize("BIM TD - BIM TD — Reload") == "bimTD - Reload", "legacy Reload duplicate removed");
        Check(LegacyDialogTitles.Normalize("BIM TD - BIM TD — Information") == "bimTD - Information", "legacy Information duplicate removed");
        Check(LegacyDialogTitles.Normalize("BIM TD - BIM TD - Export") == "BIM TD - BIM TD - Export", "compatibility is restricted to known legacy buttons");
        Check(LegacyDialogTitles.Normalize("BIM TD - Reload") == "bimTD - Reload", "legacy caption renamed");
        Check(LegacyDialogTitles.Normalize("Other Addin - Reload") == "Other Addin - Reload", "other add-ins untouched");
        Check(LegacyDialogTitles.Normalize("bimTD - Update") == "bimTD - Update", "current update caption preserved");
        Check(LegacyDialogTitles.Normalize("BIM TD - Update") == "bimTD - Update", "legacy update caption renamed");
        Check(LegacyDialogTitles.Normalize(null) == null, "missing caption handled");
    }
}
