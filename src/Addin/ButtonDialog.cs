using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal static class ButtonDialog
    {
        internal static TaskDialogResult Show(string buttonName, string instruction)
        {
            var dialog = Create(buttonName);
            dialog.MainInstruction = instruction;
            dialog.CommonButtons = TaskDialogCommonButtons.Close;
            return dialog.Show();
        }

        internal static TaskDialog Create(string buttonName)
        {
            return new TaskDialog("BIM TD - " + buttonName) { TitleAutoPrefix = false };
        }
    }
}
