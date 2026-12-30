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

        // Modeless tools ask before raising an external event, outside the Revit API context.
        internal static bool Confirm(System.Windows.Window owner, string question)
        {
            return System.Windows.MessageBox.Show(owner, question, owner.Title,
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question,
                System.Windows.MessageBoxResult.No) == System.Windows.MessageBoxResult.Yes;
        }

        internal static TaskDialog Create(string buttonName)
        {
            return new TaskDialog("bimTD - " + buttonName) { TitleAutoPrefix = false };
        }
    }
}
