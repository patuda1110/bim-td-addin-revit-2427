using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class AutoElevationViewRow : INotifyPropertyChanged
    {
        internal const string FloorAndCeiling = "Floor and Ceiling";
        internal const string FloorOnly = "Floor Only";
        internal const string CeilingOnly = "Ceiling Only";
        internal const string CannotTag = "Cannot Tag";
        internal const string Checking = "Checking";

        bool isChecked;

        internal AutoElevationViewRow(ElementId id, string name, string kind, int scale, string sheet, bool isOnSheet)
        {
            Id = id;
            Name = name;
            Kind = kind;
            ScaleDenominator = scale;
            Sheet = sheet;
            IsOnSheet = isOnSheet;
            TagGroup = Checking;
            ApplyHint = "Revit is checking visible surfaces in this view.";
        }

        public ElementId Id { get; private set; }
        public string Name { get; private set; }
        public string Kind { get; private set; }
        public int ScaleDenominator { get; private set; }
        public string Scale { get { return "1:" + ScaleDenominator.ToString(CultureInfo.InvariantCulture); } }
        public string Sheet { get; private set; }
        public bool IsOnSheet { get; private set; }
        public string TagGroup { get; private set; }
        public bool CanTag { get { return TagGroup != Checking && TagGroup != CannotTag; } }
        public bool AvailabilityChecked { get { return TagGroup != Checking; } }
        public string ApplyHint { get; private set; }

        internal void SetAvailability(AutoElevationResult result)
        {
            if (result.FloorsAvailable && result.CeilingsAvailable) TagGroup = FloorAndCeiling;
            else if (result.FloorsAvailable) TagGroup = FloorOnly;
            else if (result.CeilingsAvailable) TagGroup = CeilingOnly;
            else TagGroup = CannotTag;

            ApplyHint = CanTag ? "Check or uncheck the eligible selected views."
                : result.Errors.Count > 0 ? result.Errors[0]
                : result.VisibilityNotice ?? "No usable spot elevation references were found.";
            var changed = PropertyChanged;
            if (changed == null) return;
            foreach (var property in new[] { "TagGroup", "CanTag", "AvailabilityChecked", "ApplyHint" })
                changed(this, new PropertyChangedEventArgs(property));
        }

        public bool IsChecked
        {
            get { return isChecked; }
            set
            {
                value = value && CanTag;
                if (isChecked == value) return;
                isChecked = value;
                var changed = PropertyChanged;
                if (changed != null) changed(this, new PropertyChangedEventArgs("IsChecked"));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    internal sealed class AutoElevationTypeOption
    {
        internal AutoElevationTypeOption(ElementId id, string name)
        {
            Id = id;
            Name = name;
        }

        public ElementId Id { get; private set; }
        public string Name { get; private set; }
    }

    internal sealed class AutoElevationSettings
    {
        internal ElementId FloorTypeId;
        internal ElementId CeilingTypeId;
        internal bool AlignLeft;
        internal double OffsetMillimeters;
    }

    internal sealed class AutoElevationPreview
    {
        internal AutoElevationPreview(ImageSource image, AutoElevationResult placement)
        {
            Image = image;
            Placement = placement;
        }

        internal readonly ImageSource Image;
        internal readonly AutoElevationResult Placement;
    }

    internal sealed class AutoElevationResult
    {
        internal int Created;
        internal int Existing;
        internal int Failed;
        internal int Targets;
        internal bool VisibilityChecked;
        internal bool FloorsAvailable;
        internal bool CeilingsAvailable;
        internal readonly IList<string> Errors = new List<string>();
        internal readonly IList<string> ViewNotices = new List<string>();

        internal string VisibilityNotice
        {
            get
            {
                if (!VisibilityChecked || (FloorsAvailable && CeilingsAvailable)) return null;
                if (!FloorsAvailable && !CeilingsAvailable) return "No visible floor tops or ceiling undersides to tag.";
                return FloorsAvailable ? "No visible ceiling undersides. Floor spot elevations only."
                    : "No visible floor tops. Ceiling spot elevations only.";
            }
        }
    }
}
