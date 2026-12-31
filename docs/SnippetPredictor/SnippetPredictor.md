---
document type: module
Help Version: 0.1.0
HelpInfoUri: "https://github.com/krymtkts/SnippetPredictor/blob/main/docs/SnippetPredictor/SnippetPredictor.md"
Locale: en-US
Module Guid: 46275f69-83fc-4a16-89b5-fd0e750c6358
Module Name: SnippetPredictor
ms.date: 08-29-2026
PlatyPS schema version: 2024-05-01
title: SnippetPredictor Module
---

# SnippetPredictor Module

## Description

A predictor that suggests snippets based on command-line input.
The snippet configuration resides in `~/.snippet-predictor.json`.

Use the following identifiers to filter snippets:

- Use `:snp {input}` to search for `{input}` in the `Snippet` field.
- Use `:tip {input}` to search for `{input}` in the `Tooltip` field.
- Use `:{group} {input}` to search for `{input}` in the `Snippet` field for snippets in a specified `Group`.
  - Group identifiers contain 1 to 12 ASCII letters or digits.
  - Typing a partial group name (e.g., `:p`) suggests matching groups like `:pwsh`.

A snippet can belong to up to nine groups, and the configuration preserves group order.

With `:snp` or a complete group identifier, snippets can match all search terms in any order.
Matches for the full search text appear before matches for separated terms.
Whitespace separates terms, and quotation marks stay part of the search text.
Ordinary input and `:tip` still search for the full text as a single phrase.

Use `Enable-SnippetPredictorKeyHandler` to register PSReadLine bindings.
Use `Disable-SnippetPredictorKeyHandler` to remove them.
The key handler command help describes completion, accept handling, history filtering, and cleanup.

By default, the predictor searches snippets in a case-insensitive manner.
To enable case-sensitive search, set `SearchCaseSensitive` to `true` in `.snippet-predictor.json`.
The default value is `false`.

Set `PredictOnlyWithIdentifier` to `true` to suppress predictions for ordinary input.
Identifier-based predictions keep their existing behavior.
`:snp`, `:tip`, group and partial identifiers, and standalone `:` aren't affected.
Omitting the setting or using `false` or `null` keeps predictions enabled for ordinary input.
This setting affects predictions, not completion or accept handlers.

Each snippet can specify `PredictionContexts` to control where it appears for ordinary input.
Use `["Command"]` for the start of a line, after a leading block comment, and after `;`.
Use `["Pipeline"]` for the second and later commands in a pipeline.
Use `["Command", "Pipeline"]` for both positions.
Omitting the property or using `null` defaults to `["Command"]`.
Use the string `"IdentifierOnly"` to exclude a snippet from ordinary predictions.
An empty array, an array containing `"IdentifierOnly"`, and unknown values are invalid.
Repeated contexts are invalid, even with different letter casing.
Identifier-based predictions, completion and accept handlers remain unchanged.
Standalone `:` also keeps its existing behavior.
`PredictOnlyWithIdentifier` still suppresses ordinary predictions regardless of per-snippet contexts.

The predictor searches the command at the end of the input and preserves preceding input.
This also works inside supported unfinished PowerShell blocks on a single line.
The pipeline inside the block determines the context, regardless of any outer pipeline.
Accepting a prediction replaces that command and its arguments with the snippet.
Context selection assumes the cursor is at the end of the line, regardless of its actual position.
Unsupported syntax uses the existing whole-line search with Command snippets.
Prediction contexts don't verify pipeline input compatibility.

## SnippetPredictor

### [Add-Snippet](Add-Snippet.md)

Add snippets with tooltip to the snippet configuration.

### [Disable-SnippetPredictorKeyHandler](Disable-SnippetPredictorKeyHandler.md)

Remove PSReadLine key bindings and history filtering registered by SnippetPredictor.

### [Enable-SnippetPredictorKeyHandler](Enable-SnippetPredictorKeyHandler.md)

Register opt-in PSReadLine key bindings and history filtering for SnippetPredictor.

### [Get-Snippet](Get-Snippet.md)

Retrieve a saved snippet.

### [New-SnippetPredictorKeyHandler](New-SnippetPredictorKeyHandler.md)

Return a composable SnippetPredictor key handler for custom key bindings.

### [Remove-Snippet](Remove-Snippet.md)

Remove specified snippets from the snippet configuration.

### [Set-Snippet](Set-Snippet.md)

Update saved snippets in the snippet configuration.
