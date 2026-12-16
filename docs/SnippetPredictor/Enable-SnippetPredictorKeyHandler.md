---
document type: cmdlet
external help file: SnippetPredictor-Help.xml
HelpUri: https://github.com/krymtkts/SnippetPredictor/blob/main/docs/SnippetPredictor/Enable-SnippetPredictorKeyHandler.md
Locale: en-US
Module Name: SnippetPredictor
ms.date: 08-29-2026
PlatyPS schema version: 2024-05-01
title: Enable-SnippetPredictorKeyHandler
---

# Enable-SnippetPredictorKeyHandler

## SYNOPSIS

Registers opt-in PSReadLine key bindings and history filtering for SnippetPredictor.

## SYNTAX

### __AllParameterSets

```
Enable-SnippetPredictorKeyHandler [[-NextChord] <string>] [[-PreviousChord] <string>]
 [[-AcceptChord] <string>] [-ExcludeSnippetsFromHistory]
 [<CommonParameters>]
```

## ALIASES

## DESCRIPTION

Registers PSReadLine key bindings for SnippetPredictor completion.
A chord is the key or sequence of keys assigned to a handler.

By default, the command binds Tab and Shift+Tab.
Use `-NextChord` and `-PreviousChord` to select other chords.

The handlers accept `:` or a partial identifier.
They complete `:snp` and matching group identifiers.
After a complete identifier, they complete snippets in configuration order.
If you enter a search term, they rank matches in the same order as SnippetPredictor predictions.
The `:tip` identifier isn't included.

Repeated Tab or Shift+Tab presses cycle through matching candidates.
When one candidate remains, the next press starts a new lookup using the replaced input.
For example, press Tab twice after `:sn`.
The first press completes `:snp`; the second starts snippet completion.

The cursor must be at the end of the line.
Every character before the identifier must be whitespace.
Unsupported input delegates to standard PSReadLine completion.

Specify `-AcceptChord` to register an accept handler.
For a partial identifier, it replaces the command line with the first matching complete identifier.
With a search term, it replaces the line with the first ranked match.
It skips matches identical to the trimmed input.
If a complete identifier alone matches one snippet, it replaces the line with that snippet.
If the identifier alone matches two or more snippets, it invokes `NextSuggestion`.
This selects the first item in the prediction ListView.
Replacement and prediction selection leave the line open.
An exact unknown group identifier such as `:unknown` leaves the line open.
It invokes PSReadLine's `Ding()` action for `Audible` and `None`.
For `Visual`, it leaves the line open and emits a terminal BEL.
PSReadLine's `Ding()` has no visual effect in this case.
The terminal handles the BEL according to its notification settings.
See [PSReadLine issue #4766](https://github.com/PowerShell/PSReadLine/issues/4766) for the upstream limitation.
Other inputs without a matching candidate use the standard PSReadLine `AcceptLine` action.
In Vi mode, the command registers the accept handler in Insert mode.

The command doesn't change prediction ListView navigation.
Use the standard PSReadLine UpArrow and DownArrow bindings to navigate the ListView.

Specify `-ExcludeSnippetsFromHistory` to filter new PSReadLine history entries.
The filter skips full-line matches with registered snippets, including matching manual input.
Comparison includes case, whitespace and line endings, regardless of prediction settings.
Other input uses the previous `AddToHistoryHandler`.

## EXAMPLES

### Example 1

```powershell
Enable-SnippetPredictorKeyHandler
```

Registers completion bindings for the default Tab and Shift+Tab chords.
Type `:` and press Tab to cycle through `:snp` and configured group identifiers.
Type `:snp log graph` and press Tab to complete a snippet such as `git log --oneline --graph`.
Matches for the full search text come first.

### Example 2

```powershell
Enable-SnippetPredictorKeyHandler -AcceptChord Enter
```

Registers the accept handler on Enter with the default completion bindings.
For a partial identifier with matches, pressing Enter replaces the command line.
For an exact unknown group identifier, pressing Enter leaves the command line open.
It invokes `Ding()` or emits a terminal BEL for `Visual`.

### Example 3

```powershell
Enable-SnippetPredictorKeyHandler -NextChord Ctrl+j -PreviousChord Ctrl+k
Disable-SnippetPredictorKeyHandler
```

Registers and then removes completion bindings for custom chords.

### Example 4

```powershell
Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory
```

Registers default completion bindings and excludes exact snippet matches from PSReadLine history.

## PARAMETERS

### -AcceptChord

Specifies the key or sequence of keys to bind to the accept handler.
If omitted, the command doesn't register an accept handler.

```yaml
Type: System.String
DefaultValue: ""
SupportsWildcards: false
Aliases: []
ParameterSets:
  - Name: (All)
    Position: 2
    IsRequired: false
    ValueFromPipeline: false
    ValueFromPipelineByPropertyName: false
    ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ""
```

### -ExcludeSnippetsFromHistory

Excludes exact snippet matches from PSReadLine's in-memory history and history file.
Disabled by default and independent of `-AcceptChord`.

```yaml
Type: System.Management.Automation.SwitchParameter
DefaultValue: False
SupportsWildcards: false
Aliases: []
ParameterSets:
  - Name: (All)
    Position: Named
    IsRequired: false
    ValueFromPipeline: false
    ValueFromPipelineByPropertyName: false
    ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ""
```

### -NextChord

Specifies the key or sequence of keys to bind to the next completion handler.

```yaml
Type: System.String
DefaultValue: Tab
SupportsWildcards: false
Aliases: []
ParameterSets:
  - Name: (All)
    Position: 0
    IsRequired: false
    ValueFromPipeline: false
    ValueFromPipelineByPropertyName: false
    ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ""
```

### -PreviousChord

Specifies the key or sequence of keys to bind to the previous completion handler.

```yaml
Type: System.String
DefaultValue: Shift+Tab
SupportsWildcards: false
Aliases: []
ParameterSets:
  - Name: (All)
    Position: 1
    IsRequired: false
    ValueFromPipeline: false
    ValueFromPipelineByPropertyName: false
    ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ""
```

### CommonParameters

This cmdlet supports the common parameters.
For details, see [about_CommonParameters](https://go.microsoft.com/fwlink/?LinkID=113216).

## INPUTS

## OUTPUTS

### System.Object

No output.

## NOTES

The command doesn't change the PSReadLine prediction source or view style.
The command overwrites existing bindings for the selected chords.
It doesn't preserve an arbitrary custom action for later restoration.
The bindings apply to the current PowerShell session.
Enabling the handlers again first cleans up bindings and history filtering from the previous call.
Omitting `-ExcludeSnippetsFromHistory` on that call disables previous history filtering.
Use `Disable-SnippetPredictorKeyHandler` to remove the bindings and history filtering explicitly.
Removing the SnippetPredictor module performs the same cleanup automatically.
Identifier matching is case-sensitive.
Snippet matching follows the `SearchCaseSensitive` configuration value.
Input such as `x :` isn't handled because a non-whitespace character precedes the identifier.
During cleanup, the command assigns `TabCompleteNext` to Tab and `TabCompletePrevious` to Shift+Tab.
It assigns `AcceptLine` to Enter when Enter is a registered chord.
The command removes bindings for other registered chords.
A binding replaced by the user after this command runs isn't changed during cleanup.

Cleanup restores the previous `AddToHistoryHandler` unless the user replaced the installed one.
Existing history entries aren't deleted.
PSReadLine 2.2.2 also applies the filter when loading history files; 2.4.5 doesn't.
The filter doesn't affect PowerShell's `Get-History`.

## RELATED LINKS

- [Disable-SnippetPredictorKeyHandler](https://github.com/krymtkts/SnippetPredictor/blob/main/docs/SnippetPredictor/Disable-SnippetPredictorKeyHandler.md)
- [New-SnippetPredictorKeyHandler](https://github.com/krymtkts/SnippetPredictor/blob/main/docs/SnippetPredictor/New-SnippetPredictorKeyHandler.md)
- [SnippetPredictor.md](https://github.com/krymtkts/SnippetPredictor/blob/main/docs/SnippetPredictor/SnippetPredictor.md)
