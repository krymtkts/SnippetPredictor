namespace SnippetPredictor

open System.Collections.Generic
open System.Management.Automation

[<Cmdlet(VerbsCommon.Get, Noun.snippet)>]
[<OutputType(typeof<SnippetEntry>)>]
type GetSnippetCommand() =
    inherit Cmdlet()

    abstract member GetSnippetPath: unit -> string
    default __.GetSnippetPath() = Store.getSnippetPath ()

    override __.EndProcessing() =
        Store.loadSnippets __.GetSnippetPath
        |> function
            | Ok snippets -> snippets |> Seq.iter __.WriteObject
            | Error e -> e |> Store.makeErrorRecord |> __.WriteError

[<Cmdlet(VerbsCommon.Add, Noun.snippet)>]
type AddSnippetCommand() =
    inherit Cmdlet()

    let snippets = List<SnippetEntry>()

    [<Parameter(Position = 0,
                Mandatory = true,
                ValueFromPipeline = true,
                ValueFromPipelineByPropertyName = true,
                HelpMessage = "The text of the snippet")>]
    member val Snippet = "" with get, set

    [<Parameter(Position = 1,
                Mandatory = false,
                ValueFromPipelineByPropertyName = true,
                HelpMessage = "The tooltip of the snippet")>]
    member val Tooltip = "" with get, set

    [<Parameter(Position = 2,
                Mandatory = false,
                ValueFromPipelineByPropertyName = true,
                HelpMessage = "The groups of the snippet")>]
    [<ValidateCount(1, Group.maxGroupsPerSnippet)>]
    [<ValidatePattern(Group.pattern)>]
    member val Group: string array | null = null with get, set

    [<Parameter(Mandatory = false,
                ValueFromPipelineByPropertyName = true,
                HelpMessage = "The contexts in which to suggest the snippet")>]
    [<ValidateNotNullOrEmpty>]
    member val PredictionContexts: PredictionContexts array = [| PredictionContexts.Command |] with get, set

    abstract member GetSnippetPath: unit -> string
    default __.GetSnippetPath() = Store.getSnippetPath ()

    override __.ProcessRecord() =
        Store.makeSnippetEntry __.PredictionContexts __.Snippet __.Tooltip __.Group
        |> snippets.Add

    override __.EndProcessing() =
        snippets
        |> Store.addSnippets __.GetSnippetPath
        |> function
            | Ok() -> ()
            | Error e -> e |> Store.makeErrorRecord |> __.WriteError

[<Cmdlet(VerbsCommon.Remove, Noun.snippet)>]
type RemoveSnippetCommand() =
    inherit Cmdlet()

    let snippets = List<string>()

    [<Parameter(Position = 0,
                Mandatory = true,
                ValueFromPipeline = true,
                ValueFromPipelineByPropertyName = true,
                HelpMessage = "The text of the snippet to remove")>]
    member val Snippet = "" with get, set

    abstract member GetSnippetPath: unit -> string
    default __.GetSnippetPath() = Store.getSnippetPath ()

    override __.ProcessRecord() = __.Snippet |> snippets.Add

    override __.EndProcessing() =
        snippets
        |> Store.removeSnippets __.GetSnippetPath
        |> function
            | Ok() -> ()
            | Error e -> e |> Store.makeErrorRecord |> __.WriteError

[<Cmdlet(VerbsCommon.Set, Noun.snippet)>]
type SetSnippetCommand() =
    inherit PSCmdlet()

    let snippets = List<string>()

    [<Parameter(Position = 0,
                Mandatory = true,
                ValueFromPipeline = true,
                ValueFromPipelineByPropertyName = true,
                HelpMessage = "The existing text of the snippet")>]
    member val Snippet = "" with get, set

    [<Parameter(Mandatory = false, HelpMessage = "The replacement text of the snippet")>]
    [<ValidateNotNullOrEmpty>]
    member val NewSnippet = "" with get, set

    [<Parameter(Mandatory = false, HelpMessage = "The replacement tooltip of the snippet")>]
    [<ValidateNotNull>]
    member val Tooltip = "" with get, set

    [<Parameter(Mandatory = false, HelpMessage = "The replacement groups of the snippet")>]
    [<AllowNull>]
    member val Group: string array | null = null with get, set

    [<Parameter(Mandatory = false, HelpMessage = "The replacement contexts in which to suggest the snippet")>]
    [<ValidateNotNullOrEmpty>]
    member val PredictionContexts: PredictionContexts array = [| PredictionContexts.Command |] with get, set

    abstract member GetSnippetPath: unit -> string
    default __.GetSnippetPath() = Store.getSnippetPath ()

    override __.ProcessRecord() = __.Snippet |> snippets.Add

    override __.EndProcessing() =
        let boundParameters = __.MyInvocation.BoundParameters

        let optional name value =
            if boundParameters.ContainsKey name then
                Some value
            else
                None

        let patch: Store.SnippetPatch =
            {
                NewSnippet = optional "NewSnippet" __.NewSnippet
                Tooltip = optional "Tooltip" __.Tooltip
                Group = optional "Group" __.Group |> Option.map Store.GroupPatch.fromNullableGroups
                PredictionContexts = optional "PredictionContexts" __.PredictionContexts
            }

        Store.setSnippets __.GetSnippetPath snippets patch
        |> function
            | Ok() -> ()
            | Error e -> e |> Store.makeErrorRecord |> __.WriteError
