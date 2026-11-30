# BIM TD engine updates

Open **BIM TD > MCP > Update** to check the official release for the running Revit version. The command loads a verified newer version when available. **Information** displays the installed version and optionally points to Update. Install the current full setup once and restart Revit on machines that still show **Reload**. The stable command ID remains `BimTd.Reload`.

## Legacy loader and historical test notes

The BIM TD tab has three small stacked buttons: Connect MCP, Status, Reload.

Reload loads the latest engine published by `scripts/Build.ps1` for the running Revit year and runtime. Building publishes `build-info.json` atomically after both binaries are ready. A checksum and assembly identity check runs before the current engine is stopped. The connection state is preserved, pending requests are cancelled, and clients must read the document again to obtain a fresh document key. If the current build is already loaded, Reload reports that without restarting it.

A stable loader owns the original three-button column and Reload command. Install it once using `scripts/Install.ps1`, then restart Revit. For routine updates, run `scripts/Build.ps1 -Year 2023 -EngineOnly` and click Reload. This preserves the loader binary and registration while publishing a new engine. The engine refreshes icons, tooltips, help and the command implementations for the existing Connect MCP and Status buttons using the supported ribbon API. Icons use dark orange (#C65A11) foregrounds on transparent backgrounds. The previous button state is restored when an engine stops or a startup fails.

The engine also creates or reuses the Information panel to the right of MCP and a large symbol-only Information button. The information glyph uses a 40px vector image and a matching 40 x 40 image-control viewport. Its dialog shows the current BIM TD assembly Version first, followed by Author: Tuan Dat Phan. Status uses a gauge icon and shows connection status and the running Revit version from Application.VersionNumber, without hardcoding a year. The Information button is hidden when the engine stops and reused on the next start, preventing duplicate controls.

Panels on BIM TD containing exactly one visible large button hide the caption area and center the icon in the column. The optional alignment adapter discovers public AdWindows properties for the running host and centers realized controls after layout. It preserves and restores original presentation values and WPF bindings on engine stop. The MCP three-button column and other tabs are excluded. This has been checked against the installed Revit 2023 AdWindows controls; visible placement in the running Revit window still requires acceptance after Reload.

Changes to stable loader code or rebuilding the original stacked-button layout may require a Revit restart. Reload is not a general reload command for other Revit add-ins. Do not reinstall the loader for routine engine or icon updates.

Old assemblies remain in process memory on .NET Framework; Reload does not unload them. At most 16 engine load attempts are allowed per loader session. Restart Revit to reset that limit. If startup fails, the loader cleans up the candidate and restores the previous engine. Cleanup or restore failure blocks further reloads until restart.

Reload never saves or edits the Revit document. This package has been built against the installed Revit 2023 API. Other Revit years still need their matching build and acceptance testing.

Validation: lifecycle unit tests cover connection preservation, rollback and cleanup failures; metadata tests reject mismatched years/runtimes, bad checksums and outside paths; a two-engine binding test compiles and executes a C# probe against the new ScriptContext assembly. Actual Revit ribbon rendering and button-triggered Reload need acceptance after the initial restart.

Live validation: see reload-live-fix.md. Two consecutive engine reloads completed in one Revit 2023 process; the second used the fixed cleanup without a recovery guard. Information measured 40 x 40 in the rendered Revit UI, and the document remained unmodified.
