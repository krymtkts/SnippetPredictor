---
document type: cmdlet
external help file: SnippetPredictor-Help.xml
HelpUri: https://github.com/krymtkts/SnippetPredictor/blob/main/docs/SnippetPredictor/Get-Snippet.md
Locale: en-US
Module Name: SnippetPredictor
ms.date: 12-30-2026
PlatyPS schema version: 2024-05-01
title: Get-Snippet
---

# Get-Snippet

## SYNOPSIS

Retrieves a saved snippets.

## SYNTAX

### __AllParameterSets

```
Get-Snippet [<CommonParameters>]
```

## ALIASES

## DESCRIPTION

Retrieves a saved snippets.
The save snippets stored in the snippet configuration.
The snippet configuration resides in `~/.snippet-predictor.json`.
The `Group` property is a string array for grouped snippets, including those with one group.
It is `$null` for ungrouped snippets.

## EXAMPLES

### Example 1

```powershell
Get-Snippet
```

Retrieves a saved snippets.

## PARAMETERS

### CommonParameters

This cmdlet supports `-Debug`, `-ErrorAction`, `-ErrorVariable`, and `-InformationAction`.
It also supports `-InformationVariable`, `-OutBuffer`, `-OutVariable`, and `-PipelineVariable`.
Other common parameters are `-ProgressAction`, `-Verbose`, `-WarningAction`, and `-WarningVariable`.
For more information, see [about_CommonParameters](https://go.microsoft.com/fwlink/?LinkID=113216).

## INPUTS

## OUTPUTS

### SnippetPredictor.SnippetEntry

A record containing snippet text and tooltip, plus group and prediction context flags.

## NOTES

## RELATED LINKS

- [SnippetPredictor.md](https://github.com/krymtkts/SnippetPredictor/blob/main/docs/SnippetPredictor/SnippetPredictor.md)
