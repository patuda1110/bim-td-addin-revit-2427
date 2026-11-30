using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace BimTd.Revit
{
    internal sealed class ClashReviewScope
    {
        internal readonly ClashSectionBox Box;
        internal readonly string SourceId;

        internal ClashReviewScope(ClashSectionBox box, string sourceId)
        {
            Box = box;
            SourceId = sourceId;
        }
    }

    internal static class ClashReviewGraphics
    {
        internal const int DefaultColor = 0xDC2626;
        internal const int HighlightTransparency = 45;
        const string SavedViewPrefix = "BIMTD-3D Clash Review-";
        const string OwnerField = "OriginalViewUniqueId";
        const string FillField = "HighlightFillUniqueId";
        const string OriginalsField = "OriginalColors";
        const string ColorField = "HighlightColor";
        const string PairsField = "ActivePairKeys";
        static readonly Guid ViewSchemaId = new Guid("bb756d66-2cfd-4fa3-bba9-5933bfaab238");
        static readonly Guid SavedViewSchemaId = new Guid("30d12963-bf94-43d6-af22-88685ffc3740");
        static readonly Guid LegacyColorsSchemaId = new Guid("db1b01cf-8153-47b1-9352-aa4fe2850121");
        static readonly Guid ColorsSchemaId = new Guid("e8cfe6d8-cf20-4dd6-ba12-5c199161364d");
        static readonly Guid PairColorsSchemaId = new Guid("a7d6ec56-940c-4682-8966-b8eeb480b9ec");
        static readonly Guid ScopeSchemaId = new Guid("8dd08834-4034-429d-b820-565679bfc2e7");

        internal static View3D[] FindSavedViews(Document document)
        {
            if (Schema.Lookup(SavedViewSchemaId) == null && Schema.Lookup(ViewSchemaId) == null) return new View3D[0];
            using (var views = new FilteredElementCollector(document).OfClass(typeof(View3D)))
                return views.Cast<View3D>().Where(view => IsSavedView(view) && CanReview(view))
                    .OrderBy(view => view.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        internal static ClashReviewScope ReadScope(View3D view)
        {
            var schema = Schema.Lookup(ScopeSchemaId);
            if (schema == null) return null;
            var entity = view.GetEntity(schema);
            if (!entity.IsValid()) return null;
            return new ClashReviewScope(ClashSectionBox.Decode(entity.Get<string>("Bounds")), entity.Get<string>("Source"));
        }

        internal static void WriteScope(View3D view, ClashReviewScope scope)
        {
            var schema = Schema.Lookup(ScopeSchemaId);
            if (scope == null)
            {
                view.IsSectionBoxActive = false;
                if (schema != null) view.DeleteEntity(schema);
                return;
            }
            if (!ClashSectionBox.SameRegion(scope.Box, ClashSectionBox.Active(view))) scope.Box.Apply(view);
            if (schema == null)
            {
                var builder = NewSchema(ScopeSchemaId, "BimTdClashReviewScope");
                builder.AddSimpleField("Bounds", typeof(string));
                builder.AddSimpleField("Source", typeof(string));
                schema = builder.Finish();
            }
            var entity = new Entity(schema);
            entity.Set("Bounds", scope.Box.Encode());
            entity.Set("Source", scope.SourceId ?? "");
            view.SetEntity(entity);
        }

        internal static bool IsSavedView(View3D view)
        {
            return IsMarkedView(view, Schema.Lookup(SavedViewSchemaId)) || IsMarkedView(view, Schema.Lookup(ViewSchemaId));
        }

        internal static bool CanReview(View3D view)
        {
            return view != null && !view.IsTemplate && !view.IsPerspective && view.AreGraphicsOverridesAllowed();
        }

        static bool IsMarkedView(View3D view, Schema schema)
        {
            if (view == null || schema == null) return false;
            var owner = view.GetEntity(schema);
            return owner.IsValid() && owner.Get<string>(OwnerField) == view.UniqueId;
        }

        internal static string ReviewName(Document document, string scopeName, ElementId existingViewId)
        {
            var title = SavedViewPrefix + (scopeName ?? "Entire Project");
            if (!NamingUtils.IsValidName(title))
                throw new InvalidOperationException("The scope box name contains characters Revit does not allow in view names.");
            HashSet<string> names;
            using (var views = new FilteredElementCollector(document).OfClass(typeof(View)))
                names = new HashSet<string>(views.Cast<View>().Where(view => view.Id != existingViewId)
                    .Select(view => view.Name), StringComparer.OrdinalIgnoreCase);
            string name = title;
            for (int suffix = 2; names.Contains(name); suffix++)
                name = title + " (" + suffix.ToString(CultureInfo.InvariantCulture) + ")";
            return name;
        }

        internal static View3D CreateSavedView(Document document, ClashReviewScope scope, string scopeName)
        {
            ViewFamilyType type;
            using (var types = new FilteredElementCollector(document).OfClass(typeof(ViewFamilyType)))
                type = types.Cast<ViewFamilyType>().FirstOrDefault(item => item.ViewFamily == ViewFamily.ThreeDimensional);
            if (type == null) throw new InvalidOperationException("The project has no 3D view type.");

            string name = ReviewName(document, scopeName, ElementId.InvalidElementId);

            var schema = Schema.Lookup(SavedViewSchemaId);
            if (schema == null)
            {
                var builder = NewSchema(SavedViewSchemaId, "BimTdClashSavedView");
                builder.AddSimpleField(OwnerField, typeof(string));
                schema = builder.Finish();
            }
            View3D created = null;
            Modify(document, "Create Model Clash 3D view", delegate {
                created = View3D.CreateIsometric(document, type.Id);
                created.Name = name;
                created.ViewTemplateId = ElementId.InvalidElementId;
                created.DetailLevel = ViewDetailLevel.Fine;
                created.DisplayStyle = DisplayStyle.FlatColors;
                var marker = new Entity(schema);
                marker.Set(OwnerField, created.UniqueId);
                created.SetEntity(marker);
                WriteScope(created, scope);
            });
            return created;
        }

        internal static int ViewColor(View3D view)
        {
            return Read(view).Highlight;
        }

        internal static bool HasColors(View3D view)
        {
            return view != null && Read(view).Originals.Count > 0;
        }

        internal static HashSet<string> ActivePairs(View3D view, IEnumerable<ClashPair> results)
        {
            var active = new HashSet<string>(StringComparer.Ordinal);
            if (view == null) return active;
            var saved = Read(view);
            if (saved.ActivePairs != null) return saved.ActivePairs;
            if (saved.Originals.Count == 0) return active;

            // Older views store only the element overrides. Recover pairs whose two members were colored.
            foreach (var pair in results)
            {
                string first, second;
                if (ClashPair.TryGetElementUniqueIds(pair.Key, out first, out second)
                    && saved.Originals.ContainsKey(first) && saved.Originals.ContainsKey(second))
                    active.Add(pair.Key);
            }
            return active;
        }

        internal static HashSet<string> ApplyPairs(View3D view, IEnumerable<string> pairKeys, int rgb)
        {
            var document = view.Document;
            var active = new HashSet<string>(StringComparer.Ordinal);
            var members = new Dictionary<string, ElementId>(StringComparer.Ordinal);
            var current = new Dictionary<string, ElementId>(StringComparer.Ordinal);
            foreach (var key in pairKeys)
            {
                string first, second;
                if (!ClashPair.TryGetElementUniqueIds(key, out first, out second)) continue;
                var firstId = ResolveMember(document, members, first);
                var secondId = ResolveMember(document, members, second);
                if (firstId == ElementId.InvalidElementId || secondId == ElementId.InvalidElementId) continue;
                active.Add(key);
                current[first] = firstId;
                current[second] = secondId;
            }

            var saved = Read(view);
            if (current.Count == 0)
            {
                Reset(view, saved, rgb);
                return active;
            }

            FillPatternElement solidFill;
            using (var fills = new FilteredElementCollector(document).OfClass(typeof(FillPatternElement)))
            {
                solidFill = fills.Cast<FillPatternElement>().FirstOrDefault(item => {
                    var pattern = item.GetFillPattern();
                    return pattern.IsSolidFill && pattern.Target == FillPatternTarget.Drafting;
                });
            }
            if (solidFill == null) throw new InvalidOperationException("The project has no drafting solid fill pattern.");

            var previousFill = PatternId(document, saved.Fill);
            var previousColor = FromRgb(saved.Highlight);
            var highlight = FromRgb(rgb);
            Modify(document, "Highlight Model Clashes", delegate {
                bool stateChanged = saved.ActivePairs == null || !saved.ActivePairs.SetEquals(active)
                    || saved.Fill != solidFill.UniqueId || saved.Highlight != rgb;
                foreach (var uniqueId in saved.Originals.Keys.Where(id => !current.ContainsKey(id)).ToArray())
                {
                    Restore(view, uniqueId, saved.Originals[uniqueId], previousFill, previousColor);
                    saved.Originals.Remove(uniqueId);
                    stateChanged = true;
                }

                foreach (var entry in current)
                {
                    using (var settings = view.GetElementOverrides(entry.Value))
                    {
                        string baseline;
                        saved.Originals.TryGetValue(entry.Key, out baseline);
                        if (baseline == null || !IsHighlighted(settings, previousFill, previousColor))
                        {
                            var original = Capture(document, settings, baseline, previousFill, previousColor);
                            if (original != baseline)
                            {
                                saved.Originals[entry.Key] = original;
                                stateChanged = true;
                            }
                        }
                        if (IsHighlighted(settings, solidFill.Id, highlight)) continue;
                        settings.SetProjectionLineColor(highlight)
                            .SetCutLineColor(highlight)
                            .SetSurfaceForegroundPatternId(solidFill.Id)
                            .SetSurfaceForegroundPatternColor(highlight)
                            .SetSurfaceForegroundPatternVisible(true)
                            .SetCutForegroundPatternId(solidFill.Id)
                            .SetCutForegroundPatternColor(highlight)
                            .SetCutForegroundPatternVisible(true)
                            .SetSurfaceTransparency(HighlightTransparency);
                        view.SetElementOverrides(entry.Value, settings);
                    }
                }

                // Keep the pair selection and restoration data in the same undo record as the overrides.
                if (stateChanged)
                {
                    saved.Fill = solidFill.UniqueId;
                    saved.Highlight = rgb;
                    saved.ActivePairs = active;
                    Write(view, saved);
                }
            });
            return active;
        }

        static ElementId ResolveMember(Document document, IDictionary<string, ElementId> members, string uniqueId)
        {
            ElementId id;
            if (members.TryGetValue(uniqueId, out id)) return id;
            var element = document.GetElement(uniqueId);
            id = element == null ? ElementId.InvalidElementId : element.Id;
            members.Add(uniqueId, id);
            return id;
        }

        internal static void Clear(View3D view)
        {
            if (view == null) return;
            var saved = Read(view);
            Reset(view, saved, saved.Highlight);
        }

        static void Reset(View3D view, SavedColors saved, int rgb)
        {
            bool keepColor = IsSavedView(view);
            if (saved.Originals.Count == 0 && (saved.ActivePairs == null || saved.ActivePairs.Count == 0)
                && (!keepColor || saved.Highlight == rgb)) return;
            var appliedFill = PatternId(view.Document, saved.Fill);
            var appliedColor = FromRgb(saved.Highlight);
            Modify(view.Document, "Clear Model Clash Colors", delegate {
                foreach (var entry in saved.Originals) Restore(view, entry.Key, entry.Value, appliedFill, appliedColor);
                if (keepColor)
                {
                    saved.Originals.Clear();
                    saved.Fill = "";
                    saved.Highlight = rgb;
                    saved.ActivePairs = new HashSet<string>(StringComparer.Ordinal);
                    Write(view, saved);
                }
                else
                {
                    var schema = Schema.Lookup(saved.SchemaId);
                    if (schema != null) view.DeleteEntity(schema);
                }
            });
        }

        static SchemaBuilder NewSchema(Guid id, string name)
        {
            var builder = new SchemaBuilder(id);
            builder.SetSchemaName(name);
            builder.SetReadAccessLevel(AccessLevel.Public);
            builder.SetWriteAccessLevel(AccessLevel.Public);
            return builder;
        }

        sealed class SavedColors
        {
            internal Guid SchemaId;
            internal string Fill;
            internal int Highlight = DefaultColor;
            internal IDictionary<string, string> Originals = new Dictionary<string, string>();
            internal HashSet<string> ActivePairs;
        }

        static SavedColors Read(View3D view)
        {
            return Read(view, PairColorsSchemaId) ?? Read(view, ColorsSchemaId) ?? Read(view, LegacyColorsSchemaId) ?? new SavedColors();
        }

        static SavedColors Read(View3D view, Guid stateId)
        {
            var schema = Schema.Lookup(stateId);
            if (schema != null)
            {
                var state = view.GetEntity(schema);
                if (state.IsValid())
                {
                    return new SavedColors {
                        SchemaId = stateId,
                        Fill = state.Get<string>(FillField),
                        Highlight = stateId == LegacyColorsSchemaId ? DefaultColor : state.Get<int>(ColorField),
                        Originals = new Dictionary<string, string>(state.Get<IDictionary<string, string>>(OriginalsField)),
                        ActivePairs = stateId == PairColorsSchemaId
                            ? new HashSet<string>(state.Get<IList<string>>(PairsField), StringComparer.Ordinal)
                            : null
                    };
                }
            }
            return null;
        }

        static void Write(View3D view, SavedColors saved)
        {
            var schema = Schema.Lookup(PairColorsSchemaId);
            if (schema == null)
            {
                var builder = NewSchema(PairColorsSchemaId, "BimTdModelClashPairColors");
                builder.AddSimpleField(FillField, typeof(string));
                builder.AddSimpleField(ColorField, typeof(int));
                builder.AddMapField(OriginalsField, typeof(string), typeof(string));
                builder.AddArrayField(PairsField, typeof(string));
                schema = builder.Finish();
            }
            var state = new Entity(schema);
            state.Set(FillField, saved.Fill);
            state.Set(ColorField, saved.Highlight);
            state.Set<IDictionary<string, string>>(OriginalsField, saved.Originals);
            state.Set<IList<string>>(PairsField, saved.ActivePairs.ToList());
            view.SetEntity(state);
            if (saved.SchemaId != Guid.Empty && saved.SchemaId != PairColorsSchemaId)
                view.DeleteEntity(Schema.Lookup(saved.SchemaId));
        }

        static string Capture(Document document, OverrideGraphicSettings settings, string baseline, ElementId appliedFill, Color appliedColor)
        {
            var original = new[] {
                Encode(settings.ProjectionLineColor), Encode(settings.CutLineColor),
                PatternKey(document, settings.SurfaceForegroundPatternId), Encode(settings.SurfaceForegroundPatternColor),
                settings.IsSurfaceForegroundPatternVisible ? "1" : "0",
                PatternKey(document, settings.CutForegroundPatternId), Encode(settings.CutForegroundPatternColor),
                settings.IsCutForegroundPatternVisible ? "1" : "0",
                settings.Transparency.ToString(CultureInfo.InvariantCulture)
            };
            if (baseline != null)
            {
                // Preserve edits to view overrides made since the previous scan.
                var old = baseline.Split('|');
                if (Matches(settings.ProjectionLineColor, appliedColor)) original[0] = old[0];
                if (Matches(settings.CutLineColor, appliedColor)) original[1] = old[1];
                if (HasSurfaceColor(settings, appliedFill, appliedColor)) Array.Copy(old, 2, original, 2, 3);
                if (HasCutColor(settings, appliedFill, appliedColor)) Array.Copy(old, 5, original, 5, 3);
                if (old.Length > 8 && settings.Transparency == HighlightTransparency) original[8] = old[8];
            }
            return string.Join("|", original);
        }

        static void Restore(View3D view, string uniqueId, string originalColors, ElementId appliedFill, Color appliedColor)
        {
            var document = view.Document;
            var element = document.GetElement(uniqueId);
            if (element == null) return;
            var original = originalColors.Split('|');
            using (var current = view.GetElementOverrides(element.Id))
            {
                bool change = false;
                if (Matches(current.ProjectionLineColor, appliedColor))
                {
                    current.SetProjectionLineColor(Decode(original[0]));
                    change = true;
                }
                if (Matches(current.CutLineColor, appliedColor))
                {
                    current.SetCutLineColor(Decode(original[1]));
                    change = true;
                }
                if (HasSurfaceColor(current, appliedFill, appliedColor))
                {
                    current.SetSurfaceForegroundPatternId(PatternId(document, original[2]))
                        .SetSurfaceForegroundPatternColor(Decode(original[3]))
                        .SetSurfaceForegroundPatternVisible(original[4] == "1");
                    change = true;
                }
                if (HasCutColor(current, appliedFill, appliedColor))
                {
                    current.SetCutForegroundPatternId(PatternId(document, original[5]))
                        .SetCutForegroundPatternColor(Decode(original[6]))
                        .SetCutForegroundPatternVisible(original[7] == "1");
                    change = true;
                }
                if (original.Length > 8 && current.Transparency == HighlightTransparency)
                {
                    current.SetSurfaceTransparency(int.Parse(original[8], CultureInfo.InvariantCulture));
                    change = true;
                }
                if (change) view.SetElementOverrides(element.Id, current);
            }
        }

        static bool IsHighlighted(OverrideGraphicSettings settings, ElementId fill, Color color)
        {
            return Matches(settings.ProjectionLineColor, color) && Matches(settings.CutLineColor, color)
                && HasSurfaceColor(settings, fill, color) && HasCutColor(settings, fill, color)
                && settings.Transparency == HighlightTransparency;
        }

        static bool HasSurfaceColor(OverrideGraphicSettings settings, ElementId fill, Color color)
        {
            return settings.SurfaceForegroundPatternId == fill && Matches(settings.SurfaceForegroundPatternColor, color)
                && settings.IsSurfaceForegroundPatternVisible;
        }

        static bool HasCutColor(OverrideGraphicSettings settings, ElementId fill, Color color)
        {
            return settings.CutForegroundPatternId == fill && Matches(settings.CutForegroundPatternColor, color)
                && settings.IsCutForegroundPatternVisible;
        }

        static string PatternKey(Document document, ElementId id)
        {
            if (id == ElementId.InvalidElementId) return "";
            var element = document.GetElement(id) as FillPatternElement;
            return element == null ? "" : element.UniqueId;
        }

        static ElementId PatternId(Document document, string key)
        {
            var element = string.IsNullOrEmpty(key) ? null : document.GetElement(key) as FillPatternElement;
            return element == null ? ElementId.InvalidElementId : element.Id;
        }

        static string Encode(Color color)
        {
            int value = color.IsValid ? (color.Red << 16) | (color.Green << 8) | color.Blue : -1;
            return value.ToString(CultureInfo.InvariantCulture);
        }

        static Color Decode(string encoded)
        {
            int value = int.Parse(encoded, CultureInfo.InvariantCulture);
            return value < 0 ? Color.InvalidColorValue : FromRgb(value);
        }

        static Color FromRgb(int rgb)
        {
            return new Color((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        }

        static bool Matches(Color color, Color expected)
        {
            return color.IsValid && color.Red == expected.Red && color.Green == expected.Green && color.Blue == expected.Blue;
        }

        internal static void Modify(Document document, string name, Action action)
        {
            using (var transaction = new Transaction(document, name))
            {
                if (transaction.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not start " + name + ".");
                action();
                if (transaction.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit did not commit " + name + ".");
            }
        }
    }
}
