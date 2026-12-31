# SnippetPredictor

[![PowerShell Gallery](https://img.shields.io/powershellgallery/v/SnippetPredictor)](https://www.powershellgallery.com/packages/SnippetPredictor)
[![PowerShell Gallery](https://img.shields.io/powershellgallery/dt/SnippetPredictor)](https://www.powershellgallery.com/packages/SnippetPredictor)
![CI status](https://github.com/krymtkts/SnippetPredictor/actions/workflows/ci.yml/badge.svg)
[![codecov](https://codecov.io/gh/krymtkts/SnippetPredictor/graph/badge.svg?token=7HA9NC8PHT)](https://codecov.io/gh/krymtkts/SnippetPredictor)
![Top Language](https://img.shields.io/github/languages/top/krymtkts/SnippetPredictor?color=%23b845fc)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](https://opensource.org/licenses/MIT)

SnippetPredictor is a command-line predictor written in F#. It suggests code snippets based on the input.
This module requires PowerShell 7.2 and PSReadLine 2.2.2.

This project builds upon the following article:

[How to create a command-line predictor - PowerShell | Microsoft Learn](https://learn.microsoft.com/en-us/powershell/scripting/dev-cross-plat/create-cmdline-predictor?view=powershell-7.4)

## Installation

Install SnippetPredictor from the PowerShell Gallery:

[PowerShell Gallery | SnippetPredictor](https://www.powershellgallery.com/packages/SnippetPredictor/)

```powershell
# Recommended: PSResourceGet (PowerShellGet 3.0)
Install-PSResource -Name SnippetPredictor

# Alternatively, if you are using PowerShellGet 2.x:
Install-Module -Name SnippetPredictor
```

Before using SnippetPredictor, ensure that your PowerShell `PredictionSource` equals `HistoryAndPlugin`[^1]:

```powershell
# PredictionSource = HistoryAndPlugin required.
Get-PSReadLineOption | Select-Object PredictionSource
#
# PredictionSource
# ----------------
# HistoryAndPlugin
```

[^1]: [Using predictors in PSReadLine - PowerShell | Microsoft Learn](https://learn.microsoft.com/en-us/powershell/scripting/learn/shell/using-predictors?view=powershell-7.4#managing-predictive-intellisense)

Import the SnippetPredictor module and verify that the predictor loads:

```powershell
Import-Module SnippetPredictor

# Confirm SnippetPredictor(Snippet) loaded.
Get-PSSubsystem -Kind CommandPredictor
#
# Kind              SubsystemType      IsRegistered Implementations
# ----              -------------      ------------ ---------------
# CommandPredictor  ICommandPredictor          True {Snippet, Windows Package Manager - WinGet}
```

Set the prediction view style to `ListView`[^2]:

```powershell
Set-PSReadLineOption -PredictionViewStyle ListView
```

[^2]: [Using predictors in PSReadLine - PowerShell | Microsoft Learn](https://learn.microsoft.com/en-us/powershell/scripting/learn/shell/using-predictors?view=powershell-7.4#using-other-predictor-plug-ins)

Optionally enable SnippetPredictor completion in PSReadLine:

```powershell
Enable-SnippetPredictorKeyHandler
```

By default, Tab and Shift+Tab complete `:snp` and configured group identifiers.
They accept `:` or a partial identifier.
After a complete identifier, they cycle through matching snippets.
The `:tip` identifier isn't included in this completion.

Completion requires the cursor at the end of the line.
Every character before the identifier must be whitespace.
Other input uses standard PSReadLine completion.
The prediction ListView remains navigable with the standard UpArrow and DownArrow bindings.

To expand identifiers or select snippets without accepting the line, specify `-AcceptChord`:

```powershell
Enable-SnippetPredictorKeyHandler -AcceptChord Enter
```

The accept chord expands a partial identifier to the first matching complete identifier.
With a search term, it inserts the first ranked match that differs from the trimmed input.
For a complete identifier alone, it inserts the snippet if one matches.
When more than one snippet matches the identifier alone, it selects the first prediction.
The line remains open for these operations.
An exact unknown group identifier remains in the buffer.
It invokes PSReadLine's `Ding()` action for `Audible` and `None`.
For `Visual`, it emits a terminal BEL.
PSReadLine's `Ding()` has no visual effect in this case.
The terminal handles the BEL according to its notification settings.
Other inputs without a matching candidate use the standard PSReadLine `AcceptLine` action.

To exclude exact snippet matches from new PSReadLine history entries, enable history filtering.

```powershell
Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory
```

This also excludes matching manual input.
Comparison is case-sensitive and includes whitespace.
Other lines use the previous history handler.
Existing history isn't deleted.
The switch is independent of `-AcceptChord`.
When enabling again, specify both options if you want both behaviors.

Use `Disable-SnippetPredictorKeyHandler` to remove the bindings and history filtering.
Removing the module performs the same cleanup.
See [`Enable-SnippetPredictorKeyHandler.md`](./docs/SnippetPredictor/Enable-SnippetPredictorKeyHandler.md) for input, fallback, and cleanup details.
Use [`New-SnippetPredictorKeyHandler.md`](./docs/SnippetPredictor/New-SnippetPredictorKeyHandler.md) to compose custom handlers.

## Cmdlet help

Refer to the following documents for detailed cmdlet help:

- [`Add-Snippet.md`](./docs/SnippetPredictor/Add-Snippet.md)
- [`Disable-SnippetPredictorKeyHandler.md`](./docs/SnippetPredictor/Disable-SnippetPredictorKeyHandler.md)
- [`Enable-SnippetPredictorKeyHandler.md`](./docs/SnippetPredictor/Enable-SnippetPredictorKeyHandler.md)
- [`Get-Snippet.md`](./docs/SnippetPredictor/Get-Snippet.md)
- [`New-SnippetPredictorKeyHandler.md`](./docs/SnippetPredictor/New-SnippetPredictorKeyHandler.md)
- [`Remove-Snippet.md`](./docs/SnippetPredictor/Remove-Snippet.md)
- [`Set-Snippet.md`](./docs/SnippetPredictor/Set-Snippet.md)

## Usage

### Create snippets

First, set up your `~/.snippet-predictor.json` file.
The easiest way to do this is to run the `Add-Snippet` command:

```powershell
Add-Snippet "echo 'hello'" -Tooltip 'say hello' -Group @('greeting', 'shell')
```

The configuration loader and `Add-Snippet` reject exact duplicate snippet text.
Tooltip, group, and prediction contexts do not make duplicate text unique.

This will create a file with the following content.
You can also create the file manually if you prefer.

```json
{
  "Snippets": [
    {
      "Snippet": "echo 'hello'",
      "Tooltip": "say hello.",
      "Group": ["greeting", "shell"]
    }
  ]
}
```

A snippet can belong to no groups or one to nine groups.
Group IDs must be unique within a snippet under case-sensitive comparison.
The configuration preserves each snippet's group order.
The configuration stores one group as a string and two or more groups as an array.

### Search snippets

Filter snippets in your `~/.snippet-predictor.json` file using the following keywords:

- Use `:snp {input}` to search for `{input}` in the `Snippet` field.
- Use `:tip {input}` to search for `{input}` in the `Tooltip` field.
- Use `:{group} {input}` to search for `{input}` in the `Snippet` field for snippets in a specified `Group`.
  - Group identifiers must contain 1 to 12 ASCII letters or digits.
  - Typing a partial group name (e.g., `:p`) suggests matching groups like `:pwsh`.

Predictions rank exact matches first, followed by prefix, word-start, and other substring matches.
Word-start matches follow a separator.
Unicode letters, digits, combining marks, and connector punctuation such as `_` aren't separators.
Plain input, `:snp`, and group searches rank the `Snippet` field; `:tip` ranks the `Tooltip` field.
Matches with the same rank keep their configuration order.
Without a search term, snippets keep their configuration order.
Matching identifiers appear before snippets.
Tab completion and the accept handler use the same snippet ranking for `:snp` and group searches.

The predictor returns up to 50 results to match the capacity of the PSReadLine ListView.
Tab completion and accept handling still search all matching snippets.

With `:snp` or a complete group identifier, snippets can match all search terms in any order.
For example, `:snp git graph` ranks `git graph` before `git log --graph`.
Whitespace separates terms, and quotation marks stay part of the search text.
Ordinary input and `:tip` still search for the full text as a single phrase.

### Predict after commands and comments

For top-level commands, predictions search the final command after `;`, `|`, or a block comment.
Selecting a prediction replaces that command and its arguments, keeping the preceding input.
For example, registered snippets can produce these predictions:

```powershell
Write-Host 'start.'; git status
<# note #> git status
Get-Process | Select-Object Name
```

Snippets need explicit `Pipeline` permission to appear after `|`.
See [Configure predictions](#configure-predictions) for per-snippet settings.

The search targets the final command even when the cursor is elsewhere in the line.
It also works inside supported unfinished blocks on a single line, such as `& { git`.
The command's position in the inner pipeline determines its prediction context.
Matching doesn't check whether a snippet accepts pipeline input.
Redirections, invocation operators, and subexpression arguments prevent contextual replacement.
These commands use the existing whole-line search with `Command` snippets instead.
Replacement inside strings or comments isn't supported.

### Configure predictions

By default, the predictor searches snippets in a case-insensitive manner.
To enable case-sensitive search, set `SearchCaseSensitive` to `true` in `.snippet-predictor.json`.
The default value is `false`.

Set `PredictOnlyWithIdentifier` to `true` to suppress predictions for ordinary input.
Edit `.snippet-predictor.json`:

```json
{
  "PredictOnlyWithIdentifier": true,
  "Snippets": [
    {
      "Snippet": "git status",
      "Tooltip": "Show working tree status",
      "Group": "git"
    }
  ]
}
```

Omitting the setting or using `false` or `null` keeps the default behavior.

Use each snippet's `PredictionContexts` property to choose its ordinary prediction positions:

- `["Command"]`: the start of a line, after a leading block comment, or after `;`.
- `["Pipeline"]`: the second and later commands in a pipeline.
- `["Command", "Pipeline"]`: both positions.
- `"IdentifierOnly"`: identifier-based use without ordinary predictions.

Omitting the property or using `null` defaults to `["Command"]`.
Empty arrays, arrays containing `"IdentifierOnly"`, and unknown values are invalid.
Repeated contexts are invalid, even with different letter casing.
`PredictOnlyWithIdentifier` still suppresses ordinary predictions regardless of per-snippet contexts.

Neither setting changes identifier-based predictions, completion or accept handlers.
`:snp`, `:tip`, group and partial identifiers, and standalone `:` keep their existing behavior.

For example, allow a snippet in both positions:

```powershell
Add-Snippet 'Get-Date -Format "yyyy-MM-ddTHH:mm:ss"' -PredictionContexts Command, Pipeline
```

This formats the current date and time when used alone, or dates received through a pipeline.

### Edit configuration with JSON Schema

The JSON Schema provides completion, hover help and validation in Visual Studio Code.
Add this association to your Visual Studio Code user settings.

```json
{
  "json.schemas": [
    {
      "fileMatch": ["**/.snippet-predictor.json"],
      "url": "https://raw.githubusercontent.com/krymtkts/SnippetPredictor/main/schemas/snippet-predictor.schema.json"
    }
  ]
}
```

Schemas are available from version 0.10.0 onward.
The `main` schema may include unreleased changes.
To match your installed version, replace `main` with its release tag, such as `v0.10.0`.

For offline use, import SnippetPredictor and get the bundled schema's file URI.
Set `url` to the resulting URI and update it when changing the module version.

```powershell
$schema = Join-Path (Get-Module SnippetPredictor).ModuleBase 'schemas/snippet-predictor.schema.json'
([uri]$schema).AbsoluteUri
```

Use editor settings rather than a `$schema` property, which snippet cmdlets don't preserve.

The schema allows unknown properties and doesn't detect every duplicate key.
Runtime validation remains authoritative.
When changing configuration settings, update the schema and its tests too.

### List, update, and remove snippets

You can list your registered snippets with the `Get-Snippet` command.

Update a snippet by its exact current text. Unspecified fields stay unchanged, and pipeline input updates every selected snippet:

```powershell
Set-Snippet "echo 'hello'" -Tooltip 'say hello clearly'
```

To remove a snippet, use the `Remove-Snippet` command.

```powershell
Remove-Snippet "echo 'hello'"
```

You can also delete it directly from `~/.snippet-predictor.json`.

By combining `Get-Snippet` and `Remove-Snippet`, you can remove snippets that match a specific pattern. Perform this in one step:

```powershell
Get-Snippet | Where-Object -Property Tooltip -like *test* | Remove-Snippet
```

## Benchmarks

The solution includes the benchmark test project in the normal build and lint tasks.
Performance measurements run separately from unit tests.
They measure cache prediction and `ICommandPredictor.GetSuggestion`.
Measurements cover time and managed allocations, excluding configuration setup and cleanup.

Run from the repository root:

```powershell
dotnet build src/SnippetPredictor.Benchmark -c Release
dotnet run --project src/SnippetPredictor.Benchmark -c Release --no-build -- --filter '*' --job short --exporters json --artifacts BenchmarkDotNet.Artifacts/ranking-baseline
```

For before-and-after comparisons, keep the benchmark code and job settings unchanged.
Use the same SDK, runtime, and hardware, with a different artifact directory for each run.
Compare time, allocated bytes, and GC in the generated reports.
ShortRun uses three measured iterations.
Collect more samples before interpreting differences with overlapping uncertainty.
Use `--job Dry` to check setup, execution, and cleanup, not performance.

Managed allocations don't represent retained or native memory.
These benchmarks don't measure PSReadLine rendering or initial prediction latency.

The [PR benchmark workflow](.github/workflows/benchmark.yml) also compares base and head measurements.
