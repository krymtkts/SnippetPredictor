# Changelog

This file records all notable changes to this project.

This changelog uses the [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) format.
This project uses prerelease versions such as 0.1.0-alpha.

## [Unreleased]

## [0.13.0] - 2027-01-02

### Added

- Support up to nine unique group IDs per snippet through the `Group` property.
- Add `Set-Snippet` to update saved snippets.

### Changed

- Require non-null Group IDs to contain 1-12 ASCII letters or digits.
- Reject exact duplicate snippet text in the configuration and across `Add-Snippet` calls.
- Return `Group` as an array from `Get-Snippet`, including for snippets in one group.

### Fixed

- Keep null Group values ungrouped instead of converting them to empty strings.

## [0.12.0] - 2026-12-19

### Added

- Suggest Command and Pipeline snippets inside supported unfinished PowerShell blocks.
- Support multi-keyword searches with `:snp` and group identifiers.

### Changed

- Use the same snippet ranking for Tab completion and the accept handler as for predictions.
- Limit predictions to 50 results to match the capacity of PSReadLine's ListView. Tab completion and accept handling still search all matching snippets.
- Bump FSharp.Core to 11.0.102.

## [0.11.0] - 2026-11-15

### Added

- Add `ExcludeSnippetsFromHistory` to skip exact snippet matches in PSReadLine history.

### Changed

- Bump FSharp.Core to 11.0.101. Import can fail if an older FSharp.Core is already loaded.

## [0.10.0] - 2026-10-24

### Added

- Add `PredictOnlyWithIdentifier` to restrict snippet predictions to identifier input.
- Predict snippets after `;`, `|`, or leading block comments while preserving preceding input.
- Add `PredictionContexts` to snippet configuration and `Add-Snippet`. Pipeline predictions require explicit permission. Repeated contexts are invalid.
- Bundle JSON Schema for editor completion, hover help and configuration validation.

### Changed

- Rank predictions by exact, prefix, word-start, then substring matches; keep ties in existing order.

### Fixed

- Reject duplicate configuration keys using case-insensitive name comparison.

## [0.9.0] - 2026-09-27

### Added

- Keep unknown group identifiers from executing with `-AcceptChord` and notify users with a bell.

### Changed

- Sort group identifier suggestions in ordinal order.
- Treat `SNIPPET_PREDICTOR_CONFIG` values consisting of whitespace as unset.

### Fixed

- Reject null entries and missing, null, empty, or blank `Snippet` values. Treat missing or null `Tooltip` values as empty strings and include JSON paths in diagnostics.
- Surface snippet configuration file read failures as diagnostics.
- Reject null, empty, or all-whitespace values for `NextChord` and `PreviousChord`.

## [0.8.0] - 2026-09-12

### Added

- Add optional accept handling for partial and complete `:snp` and group identifiers. Use `-AcceptChord` to keep the line open.

## [0.7.0] - 2026-08-09

### Added

- Add `Enable-SnippetPredictorKeyHandler` to register opt-in key bindings. The default Tab and Shift+Tab bindings cycle through `:snp` completion candidates. Provide composable handlers for custom completion and prediction ListView bindings.
- Add identifier and group-scoped snippet completion to the opt-in key bindings. Complete `:snp` and group identifiers from `:` or partial input. Complete matching snippets after an exact identifier.
- Add lifecycle cleanup for the opt-in PSReadLine key bindings. Provide `Disable-SnippetPredictorKeyHandler` for explicit cleanup. Clean up registered bindings automatically on module removal.

## [0.6.0] - 2026-06-27

### Fixed

- Refine the regular expression pattern to support leading whitespace in snippet input.

## [0.5.0] - 2025-12-30

### Added

- Add a debounce mechanism for snippet refresh to optimize file change handling.

### Changed

- Update help documentation.

### Fixed

- Fix a potential group serialization error by returning an empty string instead of null.

## [0.4.0] - 2025-05-10

### Added

- Add group ID suggestions for empty input in snippet search.

### Changed

- Add predictor lifecycle management to manage resources more reliably.
- Refine cmdlet documentation.
- Add project metadata for description and copyright information.

### Fixed

- Fix `Get-Snippet` to return a single `SnippetEntry` instead of an array.

## [0.3.0] - 2025-04-12

### Added

- Add `SearchCaseSensitive` option to `SnippetConfig` for configurable case sensitivity.

### Changed

- Update documentation to describe case-sensitive search configuration.

## [0.2.0] - 2025-03-22

### Added

- Add `Group` property to `SnippetEntry` for organizing snippets and supporting group filtering.
- Add tooltip-based suggestion support, including formatting the group in tooltips when defined.

### Changed

- Change default snippet search to support case-insensitive matching.
- Update module description to specify PowerShell and PSReadLine version requirements.

### Fixed

- Support single quotes in snippet JSON examples by using a custom JSON encoder.

## [0.1.0] - 2025-02-23

### Added

- Add help documentation for the `SnippetPredictor` module and cmdlets.

### Changed

- Adjust JSON serialization options to allow case-insensitive field names in snippet configuration.
- Rename the `Text` parameter to `Snippet` in basic cmdlets for improved usability.
- Retrieve an empty array instead of throwing an error when snippet configuration is not found.

## [0.1.0-beta] - 2025-02-21

### Added

- Add basic cmdlets to manage snippets: `Get-Snippet`, `Add-Snippet`, and `Remove-Snippet`.
- Add automatic snippet refreshing on configuration file changes using a file watcher.
- Add a snippet symbol to exclude other predictors from suggestions.

### Fixed

- Trim input after removing the snippet symbol.

## [0.1.0-alpha] - 2025-02-11

### Added

- Add initial snippet loading and filtering functionality.
- Support PowerShell custom predictor interface (`ISubsystemPredictor`).

### Notes

- This is the initial alpha release of `SnippetPredictor`.
- Supported PowerShell versions are 7.2 and higher.

---

[Unreleased]: https://github.com/krymtkts/SnippetPredictor/compare/v0.12.0...HEAD
[0.12.0]: https://github.com/krymtkts/SnippetPredictor/compare/v0.11.0...v0.12.0
[0.11.0]: https://github.com/krymtkts/SnippetPredictor/compare/v0.10.0...v0.11.0
[0.10.0]: https://github.com/krymtkts/SnippetPredictor/compare/v0.9.0...v0.10.0
[0.9.0]: https://github.com/krymtkts/SnippetPredictor/compare/v0.8.0...v0.9.0
[0.8.0]: https://github.com/krymtkts/SnippetPredictor/compare/v0.7.0...v0.8.0
[0.7.0]: https://github.com/krymtkts/SnippetPredictor/compare/v0.6.0...v0.7.0
[0.6.0]: https://github.com/krymtkts/SnippetPredictor/compare/v0.5.0...v0.6.0
[0.5.0]: https://github.com/krymtkts/SnippetPredictor/compare/v0.4.0...v0.5.0
[0.4.0]: https://github.com/krymtkts/SnippetPredictor/compare/v0.3.0...v0.4.0
[0.3.0]: https://github.com/krymtkts/SnippetPredictor/compare/v0.2.0...v0.3.0
[0.2.0]: https://github.com/krymtkts/SnippetPredictor/compare/v0.1.0...v0.2.0
[0.1.0]: https://github.com/krymtkts/SnippetPredictor/compare/v0.1.0-beta...v0.1.0
[0.1.0-beta]: https://github.com/krymtkts/SnippetPredictor/compare/v0.1.0-alpha...v0.1.0-beta
[0.1.0-alpha]: https://github.com/krymtkts/SnippetPredictor/releases/tag/v0.1.0-alpha
