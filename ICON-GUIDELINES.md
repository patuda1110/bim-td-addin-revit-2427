# BIM TD Icon Guidelines

Apply these rules whenever creating a new add-in or ribbon button on the BIM TD tab:

- Use dark orange (#C65A11, RGB 198/90/17) as the primary icon color for a consistent BIM TD appearance.
- Use a transparent background. Do not add a black background, tile, or backing plate.
- Keep shapes clear and recognizable at the displayed ribbon size, especially 16 x 16 pixels for small stacked buttons.
- Check contrast against both light and dark Revit themes.
- Keep icon labels, tooltips, notes, and other add-in UI text in English.
- Center a single large icon vertically and horizontally within its panel column, with balanced space above and below. Hide the reserved button caption instead of merely using invisible caption text. Keep the name accessible through its tooltip.
- Use a status gauge for Status, and a circled information symbol for Information. Render Information at 40 x 40 using a vector image and a matching image-control viewport; merely enlarging the source image is insufficient when Revit constrains the viewport to 32px. Keep the large Information button symbol-only, with its name available in the tooltip.

These rules guide future icon work. They do not change existing installed icons automatically.
