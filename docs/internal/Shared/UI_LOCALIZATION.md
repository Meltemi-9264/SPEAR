# UI localization

SPEAR follows the language set in Sea Power. `SpearLanguage.cs` reads the saved `General/Language` option while native resources are loading. Once available, the resource handler supplies the language and signals changes. `UiLocale` maps game codes to a supported `UiLanguage`. A missing locale or entry falls back to the English text supplied by the caller.

## Adding a translation

1. Add a `UiLanguage` value and the codes the game reports to `src/SPEAR.Core/UiLocale.cs`. Aliases for the same language share a cache identity.
2. Follow the existing `*.zh-CN.cs` partial classes. Start with any one of `SpearText` (settings, reference cards and doctrine), `DiagText` (diagnostics, badges and alerts) or `EwText` (EW controls). Register the dictionary with `.With(...)` on that module’s `Catalog`. Catalogs ship in the assembly. Adding a language requires a build.
3. Link new catalog source files in `tests/SPEAR.EW.Tests/SPEAR.EW.Tests.csproj`. Run `scripts/test-offline.ps1` and verify the native language switch, long labels and tooltips in game.

## Choosing display keys

Use an explicit key and an English fallback when context matters. For example, `EwText.Translate("ew.rail.title", "EW")` labels the rail independently of the compact button, and `SpearText.Translate("pillar.status.built_in_active", "Built-in active")` keeps a menu status key independent from its displayed English text. Missing translations display the supplied fallback. The one-argument helpers still use the English source as a lookup key. Changing such a string also requires updating its translations.

Translate templates before inserting dynamic values. Preserve format specifiers, alignment and rich text tags. Keep ship names, emitter identifiers, resource paths, log tokens and simulation comparisons intact. The catalog validator checks placeholders against source-text keys. For explicit keys with formatted values, test the supplied English template and translations together.

## Persisted options

The AWS dropdown binds `DisplayOptions` and `DisplayIndex` to the UI. The index selects the corresponding original `SelectedOption`. `DisplayValue` returns the localized label for known doctrine tokens while leaving unknown/inherited coordinator ship names verbatim. The game continues to read and write the original values, including `Auto-SM`. The display index is transient. Never write the index or the translated label to an INI file. Coordinator names remain verbatim, even if a name happens to match a translatable label.

## Live Language-Switch Invariants

- **`EwDrawerShell.RefreshLanguage()`:** Reuses `SetLayersOpen(layers)` after `EnsureAttached(overlay)` so `_layersPopover.Visibility` and `SyncLayersPopoverVisuals()` stay synchronized when switching language with the Map Overlays popover open. Passes `null, null` to `RegisterView(...)` so `slot.Title` and `slot.RailLabel` are not double-translated.
- **`SpearText.HasIrLockLine(string)`:** Checks both English and registered localized IR lock prefixes (`IR Lock:` / `IR/RF Lock:` and translations) so `IrLockRangeUiPatch` never appends duplicate tooltip lines after switching languages mid-mission.
- **Verified Live (`2026-12-31`, `0.47.0.0`, `DynamicEW-P1-TC01-Corridor-OffAxis-CEC.ini`):** Live `en` → `cn` → `fr` (English fallback) → `en` transitions verified via screenshots and `SPEAR.QA` probe across `SPEAR Settings`, EW drawer + Map Overlays popover, AWS doctrine items (`DisplayValue` localized, `ResolvedOption`/`SelectedOption` & ship names untouched), and IR lock-range formatting/duplicate guards with zero SPEAR errors.
