namespace SnippetPredictor

module Store =
    [<RequireQualifiedAccess>]
    type internal GroupPatch =
        | ClearMemberships
        | ReplaceMemberships of string array

    module internal GroupPatch =
        val fromNullableGroups: groups: string array | null -> GroupPatch

    type internal SnippetPatch =
        {
            NewSnippet: string option
            Tooltip: string option
            Group: GroupPatch option
            PredictionContexts: PredictionContexts array option
        }

    val getSnippetPath: (unit -> string)

    val loadConfig: getSnippetPath: (unit -> string) -> Config.ConfigState

    val makeErrorRecord: e: string -> System.Management.Automation.ErrorRecord

    val makeSnippetEntry:
        predictionContexts: PredictionContexts array ->
        snippet: string ->
        tooltip: string ->
        group: string array | null ->
            SnippetEntry

    val loadSnippets: getSnippetPath: (unit -> string) -> Result<SnippetEntry array, string>

    val addSnippets: getSnippetPath: (unit -> string) -> snippets: SnippetEntry seq -> Result<unit, string>

    val removeSnippets: getSnippetPath: (unit -> string) -> snippets: string seq -> Result<unit, string>

    val internal setSnippets:
        getSnippetPath: (unit -> string) -> snippets: string seq -> patch: SnippetPatch -> Result<unit, string>
