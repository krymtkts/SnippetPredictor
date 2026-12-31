---
document type: cmdlet
external help file: SnippetPredictor-Help.xml
HelpUri: https://github.com/krymtkts/SnippetPredictor/blob/main/docs/SnippetPredictor/Set-Snippet.md
Locale: en-US
Module Name: SnippetPredictor
ms.date: 12-31-2026
PlatyPS schema version: 2024-05-01
title: Set-Snippet
---

# Set-Snippet

## SYNOPSIS

Update saved snippets in the snippet configuration.

## SYNTAX

### __AllParameterSets

```
Set-Snippet [-Snippet] <string> [-NewSnippet <string>] [-Tooltip <string>] [-Group <string[]>]
 [-PredictionContexts <PredictionContexts[]>] [<CommonParameters>]
```

## DESCRIPTION

Select snippets by their exact current text and update one or more fields.
Unspecified fields remain unchanged. Specify at least one update parameter.
The same update applies to every selected snippet in a pipeline batch.
The cmdlet rejects missing targets and duplicate final snippet text without saving any changes.

Pass `$null` to `-Group` to clear all group memberships. Pass an empty tooltip to `-Tooltip` to clear it.
Group IDs and prediction contexts follow the validation rules of `Add-Snippet`.

## EXAMPLES

### Example 1

```powershell
Set-Snippet 'git status' -Tooltip 'Show the working tree status'
```

Update the tooltip of one snippet.

### Example 2

```powershell
Get-Snippet | Where-Object { $_.Group -contains 'git' } | Set-Snippet -Group @('git', 'work')
```

Replace the group memberships of matching snippets.

### Example 3

```powershell
Set-Snippet 'git status' -Group $null
```

Clear the group memberships of a snippet.

## PARAMETERS

### -Group

Replace all group memberships. Specify one to nine unique group IDs, or `$null` to clear them.
An empty array is invalid. Group IDs contain 1 to 12 ASCII letters or digits.

```yaml
Type: System.String[]
DefaultValue: ''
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
HelpMessage: ''
```

### -NewSnippet

The replacement text must contain at least one non-whitespace character.

```yaml
Type: System.String
DefaultValue: ''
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
HelpMessage: ''
```

### -PredictionContexts

Replace the contexts in which to suggest the snippet for ordinary input. Omission preserves the current contexts.
Use `Command`, `Pipeline`, or both. Use `IdentifierOnly` alone to suppress ordinary predictions.
Repeated or overlapping contexts are invalid.

```yaml
Type: SnippetPredictor.PredictionContexts[]
DefaultValue: ''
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
HelpMessage: ''
```

### -Snippet

The exact current text of the snippet to update. Accepts strings by value and pipeline objects by their `Snippet` property.

```yaml
Type: System.String
DefaultValue: ''
SupportsWildcards: false
Aliases: []
ParameterSets:
- Name: (All)
  Position: 0
  IsRequired: true
  ValueFromPipeline: true
  ValueFromPipelineByPropertyName: true
  ValueFromRemainingArguments: false
DontShow: false
AcceptedValues: []
HelpMessage: ''
```

### -Tooltip

Replace the tooltip. An empty string clears it; omission preserves the current value.

```yaml
Type: System.String
DefaultValue: ''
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
HelpMessage: ''
```

### CommonParameters

This cmdlet supports the common parameters: -Debug, -ErrorAction, -ErrorVariable, -InformationAction, -InformationVariable, -OutBuffer, -OutVariable, -PipelineVariable, -ProgressAction, -Verbose, -WarningAction, and -WarningVariable. For more information, see [about_CommonParameters](https://go.microsoft.com/fwlink/?LinkID=113216).

## INPUTS

### System.String

The exact current snippet text.

### SnippetPredictor.SnippetEntry

The output of `Get-Snippet`. Other pipeline objects can select a snippet through a `Snippet` property.

## OUTPUTS

### System.Object

No output.

## NOTES

## RELATED LINKS

- [SnippetPredictor.md](https://github.com/krymtkts/SnippetPredictor/blob/main/docs/SnippetPredictor/SnippetPredictor.md)
