# GTScanNew — UI / UX Rework Documentation & Fallback Index

Started: 2026-12-13  
Scope: **Visuals, UI layout, theming, navigation, and UX workflow ONLY.**

## Strict Scope Boundary (Do Not Touch)
The following areas are **frozen** during this UI/UX rework and must not be altered:
- `Services/` (including `ScantoolService.cs`, `SilentMonitorService.cs`, `DataRecorder.cs`)
- `Services/BinTools/` (`AfmSwitch.cs`, `DriverDemandEdit.cs`, `ChecksumFixer.cs`, `E38Image.cs`, etc.)
- `Core/` (`Core/Programming/*`, `Core/Engine/*`, `Core/Diagnostics/*`, `Core/Security/*`)
- External projects: `C:\Dev\Ecu.Flash\` and `C:\Dev\OBDXMAUI\`
- All ECU read / write / flash / recovery / preflight / verify / journal / virtual-ECM methods in `Pages/ProgrammingPage*.cs`

## Fallback Folder (`_fallback/`)
`GTScanNew.csproj` excludes `_fallback/**` from `Compile`, `MauiXaml`, and `None` globs so original copies can live safely inside `C:\Dev\GTScanNew\_fallback\` without affecting builds.

### How to Restore Any Step
Copy the backed-up file(s) from `_fallback\<step_folder>\` back over the active path in `C:\Dev\GTScanNew\`, then rebuild.

## Step Checklist
- [x] **Step 0:** Exclude `_fallback\**` in `GTScanNew.csproj`, initialize `Docs\UI_UX_Rework\00_INDEX.md` *(run baseline snapshot & build in PowerShell)*
- [ ] **Step 1:** Move dead `Pages/MainPage.Launcher.cs` stub to `_fallback\step1_cleanup\` & sync Architecture map
- [ ] **Step 2:** Unify `PanelLook`, `UiKit`, `SettingsPage`, and `HomeTilesPage` visual tokens (`LookStamp`)
- [ ] **Step 3:** Shared `Controls/PageHeader`, update stale disconnected banners, replace `<Frame>` in `DiagnosticsPage.xaml`, bump `ActuatorsPage.xaml` touch targets
- [ ] **Step 4:** Reorganize `ProgrammingPage` layout into sticky safety bar + 4 `SfTabView` tabs (`EnableSwiping = false`)
- [ ] **Step 5:** Stage vs Write clarity on `ProgrammingPage` + stale-map warning + unsaved Driver Demand edits Back guard
- [ ] **Step 6:** Driver Demand mobile ergonomics (`38 dp` cells, single-sheet scale modal, collapsible Rate & Tip-in accordions)
- [ ] **Step 7:** Deep-link `[QueryProperty]` tabs on `ProgrammingPage` + quick links from `EcuFilesPage`
- [ ] **Step 8:** `HexEditorPage` `SfToolbar` + unsaved-edits guard; `ServiceRoutinesPage` category chip highlights + cards
- [ ] **Step 9:** Final visual consistency pass + Release Android & Windows build/test verification
