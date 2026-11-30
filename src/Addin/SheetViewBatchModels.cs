using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class SheetViewTemplateOption
    {
        public ElementId Id { get; set; }
        public string Name { get; set; }
        public string Kind { get; set; }
        public bool CanDuplicate { get; set; }
        public bool CanDuplicateWithDetailing { get; set; }
        public bool CanDuplicateAsDependent { get; set; }
    }

    internal sealed class SheetViewTargetOption
    {
        public ElementId Id { get; set; }
        public string Number { get; set; }
        public string Name { get; set; }
        public string Label { get; set; }
    }

    internal sealed class SheetViewRequest : ISheetViewParameterRow, INotifyPropertyChanged
    {
        ElementId sourceViewId = ElementId.InvalidElementId;
        ElementId sheetId = ElementId.InvalidElementId;
        string name = "";
        string prefix = "";
        string suffix = "";
        ViewDuplicateOption duplicateOption = ViewDuplicateOption.Duplicate;
        bool placeOnSheet;
        int rowNumber;
        readonly SheetViewParameterValues parameters = new SheetViewParameterValues();

        public ElementId SourceViewId { get { return sourceViewId; } set { Set(ref sourceViewId, value); } }
        public ElementId SheetId { get { return sheetId; } set { Set(ref sheetId, value); } }
        public string Name { get { return name; } set { Set(ref name, value); } }
        public string Prefix { get { return prefix; } internal set { Set(ref prefix, value); } }
        public string Suffix { get { return suffix; } internal set { Set(ref suffix, value); } }
        public ViewDuplicateOption DuplicateOption { get { return duplicateOption; } set { Set(ref duplicateOption, value); } }
        public bool PlaceOnSheet
        {
            get { return placeOnSheet; }
            set
            {
                if (!value) SheetId = ElementId.InvalidElementId;
                Set(ref placeOnSheet, value);
            }
        }
        public SheetViewParameterValues Parameters { get { return parameters; } }
        public int RowNumber { get { return rowNumber; } set { Set(ref rowNumber, value); } }

        public event PropertyChangedEventHandler PropertyChanged;

        void Set<T>(ref T field, T value, [CallerMemberName] string property = "")
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            var changed = PropertyChanged;
            if (changed != null) changed(this, new PropertyChangedEventArgs(property));
        }
    }

    internal sealed class SheetViewBatchResult
    {
        internal SheetViewBatchResult()
        {
            Created = new List<string>();
            Errors = new List<string>();
        }

        internal IList<string> Created { get; set; }
        internal IList<string> Errors { get; set; }
    }
}
