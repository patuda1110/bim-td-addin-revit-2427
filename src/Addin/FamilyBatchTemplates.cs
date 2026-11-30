using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class FamilyBatchCategory
    {
        public ElementId Id { get; set; }
        public string Name { get; set; }
    }

    internal static class FamilyBatchTemplates
    {
        internal sealed class Selection
        {
            internal string Path;
            internal FamilyPlacementType Placement;
            internal int Host;
            internal bool EnableWorkPlane;
        }

        sealed class Mode
        {
            internal readonly string Name;
            internal readonly FamilyPlacementType Placement;
            internal readonly int Host;
            internal readonly string GenericTemplate;

            internal Mode(string name, FamilyPlacementType placement, int host, string genericTemplate)
            {
                Name = name;
                Placement = placement;
                Host = host;
                GenericTemplate = genericTemplate;
            }
        }

        internal const string UnhostedName = "Unhosted";
        static readonly Mode unhosted = new Mode(UnhostedName, FamilyPlacementType.OneLevelBased, 0, "Generic Model");
        static readonly Mode workPlane = new Mode("Work Plane Based", FamilyPlacementType.WorkPlaneBased, 0, "Generic Model");
        static readonly Mode face = new Mode("Face Based", FamilyPlacementType.WorkPlaneBased, 5, "Generic Model face based");
        static readonly Mode line = new Mode("Line Based", FamilyPlacementType.CurveBased, 0, "Generic Model line based");
        static readonly Mode wall = new Mode("Wall Based", FamilyPlacementType.OneLevelBasedHosted, 1, "Generic Model wall based");
        static readonly Mode ceiling = new Mode("Ceiling Based", FamilyPlacementType.OneLevelBasedHosted, 3, "Generic Model ceiling based");
        static readonly Mode floor = new Mode("Floor Based", FamilyPlacementType.OneLevelBasedHosted, 2, "Generic Model floor based");
        static readonly Mode roof = new Mode("Roof Based", FamilyPlacementType.OneLevelBasedHosted, 4, "Generic Model roof based");
        static readonly Mode twoLevels = new Mode("Two Level Based", FamilyPlacementType.TwoLevelsBased, 0, "Generic Model two level based");
        static readonly Mode curtain = new Mode("Curtain Wall", FamilyPlacementType.OneLevelBased, 0, null);
        static readonly Mode framing = new Mode("Structural Line Based", FamilyPlacementType.CurveDrivenStructural, 0, null);
        static readonly Mode[] modes = { unhosted, workPlane, face, line, wall, ceiling, floor, roof, twoLevels, curtain, framing };

        static readonly IDictionary<BuiltInCategory, string> standalone = new Dictionary<BuiltInCategory, string>
        {
            { BuiltInCategory.OST_Casework, "Casework" },
            { BuiltInCategory.OST_DataDevices, "Data Device" },
            { BuiltInCategory.OST_ElectricalEquipment, "Electrical Equipment" },
            { BuiltInCategory.OST_ElectricalFixtures, "Electrical Fixture" },
            { BuiltInCategory.OST_Entourage, "Entourage" },
            { BuiltInCategory.OST_FireAlarmDevices, "Fire Alarm Device" },
            { BuiltInCategory.OST_Furniture, "Furniture" },
            { BuiltInCategory.OST_FurnitureSystems, "Furniture System" },
            { BuiltInCategory.OST_GenericModel, "Generic Model" },
            { BuiltInCategory.OST_LightingFixtures, "Lighting Fixture" },
            { BuiltInCategory.OST_MechanicalEquipment, "Mechanical Equipment" },
            { BuiltInCategory.OST_Parking, "Parking" },
            { BuiltInCategory.OST_Planting, "Planting" },
            { BuiltInCategory.OST_PlumbingFixtures, "Plumbing Fixture" },
            { BuiltInCategory.OST_Site, "Site" },
            { BuiltInCategory.OST_SpecialityEquipment, "Specialty Equipment" },
            { BuiltInCategory.OST_StructuralFoundation, "Structural Foundation" },
            { BuiltInCategory.OST_TelephoneDevices, "Telephone Device" },
            { BuiltInCategory.OST_DuctTerminal, null },
            { BuiltInCategory.OST_CommunicationDevices, null },
            { BuiltInCategory.OST_DuctAccessory, null },
            { BuiltInCategory.OST_DuctFitting, null },
            { BuiltInCategory.OST_LightingDevices, null },
            { BuiltInCategory.OST_NurseCallDevices, null },
            { BuiltInCategory.OST_PipeAccessory, null },
            { BuiltInCategory.OST_PipeFitting, null },
            { BuiltInCategory.OST_SecurityDevices, null },
            { BuiltInCategory.OST_Sprinklers, null }
        };

        static readonly IDictionary<Mode, IDictionary<BuiltInCategory, string>> categoryTemplates =
            new Dictionary<Mode, IDictionary<BuiltInCategory, string>>
            {
                { face, new Dictionary<BuiltInCategory, string>
                    {
                        { BuiltInCategory.OST_DataDevices, "Data Device Hosted" },
                        { BuiltInCategory.OST_FireAlarmDevices, "Fire Alarm Device Hosted" },
                        { BuiltInCategory.OST_TelephoneDevices, "Telephone Device Hosted" }
                    } },
                { wall, new Dictionary<BuiltInCategory, string>
                    {
                        { BuiltInCategory.OST_Casework, "Casework wall based" },
                        { BuiltInCategory.OST_Doors, "Door" },
                        { BuiltInCategory.OST_ElectricalFixtures, "Electrical Fixture wall based" },
                        { BuiltInCategory.OST_LightingFixtures, "Lighting Fixture wall based" },
                        { BuiltInCategory.OST_MechanicalEquipment, "Mechanical Equipment wall based" },
                        { BuiltInCategory.OST_PlumbingFixtures, "Plumbing Fixture wall based" },
                        { BuiltInCategory.OST_SpecialityEquipment, "Specialty Equipment wall based" },
                        { BuiltInCategory.OST_Windows, "Window" }
                    } },
                { ceiling, new Dictionary<BuiltInCategory, string>
                    {
                        { BuiltInCategory.OST_ElectricalFixtures, "Electrical Fixture ceiling based" },
                        { BuiltInCategory.OST_LightingFixtures, "Lighting Fixture ceiling based" },
                        { BuiltInCategory.OST_MechanicalEquipment, "Mechanical Equipment ceiling based" }
                    } },
                { twoLevels, new Dictionary<BuiltInCategory, string>
                    {
                        { BuiltInCategory.OST_Columns, "Column" },
                        { BuiltInCategory.OST_StructuralColumns, "Structural Column" }
                    } },
                { curtain, new Dictionary<BuiltInCategory, string>
                    {
                        { BuiltInCategory.OST_CurtainWallPanels, "Curtain Wall Panel" },
                        { BuiltInCategory.OST_Doors, "Door - Curtain Wall" },
                        { BuiltInCategory.OST_Windows, "Window - Curtain Wall" }
                    } },
                { framing, new Dictionary<BuiltInCategory, string>
                    {
                        { BuiltInCategory.OST_StructuralFraming, "Structural Framing - Beams and Braces" }
                    } }
            };

        internal static IList<FamilyBatchCategory> Categories(Document document)
        {
            return standalone.Keys.Concat(categoryTemplates.Values.SelectMany(x => x.Keys)).Distinct()
                .Select(category => new FamilyBatchCategory
                {
                    Id = new ElementId(category),
                    Name = CategoryName(document, category)
                })
                .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        internal static IList<string> HostingOptions(Application application)
        {
            var directories = TemplateDirectories(application);
            return modes.Where(mode => mode != unhosted && HasTemplate(directories, mode))
                .Select(mode => mode.Name).ToList();
        }

        internal static Selection Resolve(Application application, ElementId categoryId, string hosting)
        {
            var mode = String.IsNullOrWhiteSpace(hosting) ? unhosted
                : modes.FirstOrDefault(x => String.Equals(x.Name, hosting.Trim(), StringComparison.OrdinalIgnoreCase));
            if (mode == null)
                throw new ArgumentException("Choose a supported hosting option.");

            var categories = standalone.Keys.Concat(categoryTemplates.Values.SelectMany(x => x.Keys));
            var category = categories.Where(x => new ElementId(x).Equals(categoryId))
                .DefaultIfEmpty(BuiltInCategory.INVALID).First();
            if (category == BuiltInCategory.INVALID)
                throw new ArgumentException("Choose a supported model family category.");

            string specialized = null;
            IDictionary<BuiltInCategory, string> specializedCategories;
            if (categoryTemplates.TryGetValue(mode, out specializedCategories))
                specializedCategories.TryGetValue(category, out specialized);

            string categoryTemplate;
            bool useGeneric = standalone.TryGetValue(category, out categoryTemplate);
            if (mode == unhosted || mode == workPlane)
                specialized = categoryTemplate;
            if (specialized == null && (!useGeneric || mode.GenericTemplate == null))
                throw new InvalidOperationException(LabelUtils.GetLabelFor(category) + " does not support " + mode.Name
                    + " in this tool. Choose a compatible hosting option.");

            var directories = TemplateDirectories(application);
            var path = FindTemplate(directories, specialized);
            if (path == null && useGeneric)
                path = FindTemplate(directories, mode.GenericTemplate);
            if (path == null)
                throw new FileNotFoundException("Revit could not find an installed " + mode.Name + " family template for "
                    + LabelUtils.GetLabelFor(category) + ". Check File Locations in Revit Options.");

            return new Selection { Path = path, Placement = mode.Placement, Host = mode.Host, EnableWorkPlane = mode == workPlane };
        }

        static string CategoryName(Document document, BuiltInCategory id)
        {
            var category = Category.GetCategory(document, id);
            return category == null ? LabelUtils.GetLabelFor(id) : category.Name;
        }

        static bool HasTemplate(IList<string> directories, Mode mode)
        {
            if (FindTemplate(directories, mode.GenericTemplate) != null) return true;
            IDictionary<BuiltInCategory, string> specialized;
            return categoryTemplates.TryGetValue(mode, out specialized) && specialized.Values.Any(name => FindTemplate(directories, name) != null);
        }

        static IList<string> TemplateDirectories(Application application)
        {
            var configured = application.FamilyTemplatePath;
            var roots = new List<string>();
            if (!String.IsNullOrWhiteSpace(configured))
            {
                roots.Add(configured);
                roots.Add(Path.Combine(configured, "English"));
                var parent = Path.GetDirectoryName(configured.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!String.IsNullOrWhiteSpace(parent))
                {
                    roots.Add(Path.Combine(parent, "English"));
                    roots.Add(parent);
                }
            }

            var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            foreach (var version in new[] { "RVT " + application.VersionNumber, "RVT " + application.VersionNumber + " Release" })
            {
                var root = Path.Combine(programData, "Autodesk", version, "Family Templates");
                roots.Add(Path.Combine(root, "English"));
                roots.Add(root);
            }
            return roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        static string FindTemplate(IEnumerable<string> directories, string name)
        {
            if (name == null) return null;
            foreach (var directory in directories)
            {
                var path = Path.Combine(directory, "Metric " + name + ".rft");
                if (File.Exists(path)) return path;
            }

            // Some installations ship the common templates at the root with a locale suffix.
            var fallback = name == "Generic Model" ? "Metric_Generic_Model-ENU.rft"
                : name == "Generic Model face based" ? "Metric_Generic_Model-Face_Based-ENU.rft" : null;
            return fallback == null ? null : directories.Select(dir => Path.Combine(dir, fallback)).FirstOrDefault(File.Exists);
        }
    }
}
