namespace SnippetPredictor

module Store =
    open System
    open System.Collections.Generic
    open System.Management.Automation

    open Config

    [<RequireQualifiedAccess>]
    type internal GroupPatch =
        | ClearMemberships
        | ReplaceMemberships of string array

    module internal GroupPatch =
        let fromNullableGroups (groups: string array | null) =
            match groups with
            | null -> GroupPatch.ClearMemberships
            | groups -> GroupPatch.ReplaceMemberships groups

    type internal SnippetPatch =
        {
            NewSnippet: string option
            Tooltip: string option
            Group: GroupPatch option
            PredictionContexts: PredictionContexts array option
        }

    type private ValidatedSnippetPatch =
        {
            Patch: SnippetPatch
            PredictionContexts: PredictionContexts option
        }

    let getSnippetPath = Config.getSnippetPath >> snd

    let toError (e: SnippetEntry) =
        if String.IsNullOrEmpty e.Tooltip then
            e.Snippet
        else
            $"{e.Snippet}: {e.Tooltip}"
        |> Error

    let loadConfig (getSnippetPath: unit -> string) =
        let snippetPath = getSnippetPath ()
        snippetPath |> parseSnippetFileSync

    let makeErrorRecord (e: string) =
        new ErrorRecord(new Exception(e), "", ErrorCategory.InvalidData, null)

    let private validatePredictionContexts (predictionContexts: PredictionContexts array) =
        let permissions =
            match predictionContexts with
            | contexts when contexts.Length = 0 ->
                invalidArg (nameof predictionContexts) "Specify at least one prediction context."
            | contexts ->
                let permissions =
                    contexts
                    |> Array.fold
                        (fun permissions context ->
                            if permissions |> PredictionContexts.overlaps context then
                                invalidArg (nameof predictionContexts) "Prediction contexts must not overlap."

                            permissions ||| context)
                        PredictionContexts.IdentifierOnly

                if not (permissions |> PredictionContexts.isValid) then
                    invalidArg (nameof predictionContexts) "Specify Command, Pipeline, or IdentifierOnly."

                if
                    contexts.Length > 1
                    && contexts |> Array.contains PredictionContexts.IdentifierOnly
                then
                    invalidArg (nameof predictionContexts) "IdentifierOnly must be specified alone."

                permissions

        permissions

    let makeSnippetEntry
        (predictionContexts: PredictionContexts array)
        (snippet: string)
        (tooltip: string)
        (group: string array | null)
        =
        group |> Group.validateMembership |> ignore

        let permissions = predictionContexts |> validatePredictionContexts

        {
            Snippet = snippet
            Tooltip = tooltip
            Group = group
            PredictionContexts = permissions
        }

    let loadSnippets getSnippetPath =
        loadConfig getSnippetPath
        |> function
            | ConfigState.Empty -> Array.empty |> Ok
            | ConfigState.Valid snippets ->
                snippets
                |> _.Snippets
                |> function
                    | null -> Array.empty |> Ok
                    | snps -> snps |> Ok
            | ConfigState.Invalid e -> e |> toError

    let addSnippets (getSnippetPath: (unit -> string)) (snippets: SnippetEntry seq) =
        let additions = Array.ofSeq snippets

        loadConfig getSnippetPath
        |> function
            | ConfigState.Empty ->
                match SnippetEntries.tryFindDuplicateText additions with
                | Some snippet -> Error $"Duplicate snippet text: {snippet}"
                | None ->
                    {
                        SearchCaseSensitive = false
                        PredictOnlyWithIdentifier = false
                        Snippets = additions
                    }
                    |> storeConfig getSnippetPath
            | ConfigState.Valid config ->
                let newSnippets =
                    config.Snippets
                    |> function
                        | null -> additions
                        | existing -> Array.append existing additions

                match SnippetEntries.tryFindDuplicateText newSnippets with
                | Some snippet -> Error $"Duplicate snippet text: {snippet}"
                | None -> { config with Snippets = newSnippets } |> storeConfig getSnippetPath
            | ConfigState.Invalid e -> e |> toError

    let removeSnippets (getSnippetPath: (unit -> string)) (snippets: string seq) =
        loadConfig getSnippetPath
        |> function
            | ConfigState.Empty -> Ok()
            | ConfigState.Valid config ->
                let newSnippets =
                    config.Snippets
                    |> function
                        | null -> Array.empty
                        | snps ->
                            let removals = set snippets
                            snps |> Array.filter (_.Snippet >> removals.Contains >> not)

                { config with Snippets = newSnippets } |> storeConfig getSnippetPath
            | ConfigState.Invalid e -> e |> toError

    let private validatePatch (patch: SnippetPatch) =
        match patch with
        | {
              NewSnippet = None
              Tooltip = None
              Group = None
              PredictionContexts = None
          } -> Error "Specify at least one snippet field to update."
        | _ when patch.NewSnippet |> Option.exists String.IsNullOrWhiteSpace ->
            Error "Snippet text cannot be empty or whitespace."
        | _ ->
            try
                patch.Group
                |> Option.iter (function
                    | GroupPatch.ClearMemberships -> ()
                    | GroupPatch.ReplaceMemberships groups -> groups |> Group.validateMembership |> ignore)

                let predictionContexts =
                    patch.PredictionContexts |> Option.map validatePredictionContexts

                {
                    Patch = patch
                    PredictionContexts = predictionContexts
                }
                |> Ok
            with
            | :? SnippetConfigValidationException as e -> Error e.Detail
            | :? ArgumentException as e -> Error e.Message

    let private applyPatch (validatedPatch: ValidatedSnippetPatch) (entry: SnippetEntry) =
        let patch = validatedPatch.Patch

        let group =
            match patch.Group with
            | None -> entry.Group
            | Some GroupPatch.ClearMemberships -> null
            | Some(GroupPatch.ReplaceMemberships groups) -> groups

        {
            Snippet = patch.NewSnippet |> Option.defaultValue entry.Snippet
            Tooltip = patch.Tooltip |> Option.defaultValue entry.Tooltip
            Group = group
            PredictionContexts =
                validatedPatch.PredictionContexts
                |> Option.defaultValue entry.PredictionContexts
        }

    let private updateConfig (targets: string array) (patch: ValidatedSnippetPatch) (config: SnippetConfig) =
        let entries = config.Snippets |> Option.ofObj |> Option.defaultValue Array.empty
        let targetSet = HashSet<string>(targets, StringComparer.Ordinal)
        let found = HashSet<string>(StringComparer.Ordinal)

        let updatedEntries =
            entries
            |> Array.map (fun entry ->
                if targetSet.Contains entry.Snippet then
                    found.Add entry.Snippet |> ignore
                    applyPatch patch entry
                else
                    entry)

        targets
        |> Array.tryFind (found.Contains >> not)
        |> function
            | Some target -> Error $"Snippet not found: {target}"
            | None -> Ok()
        |> Result.bind (fun () ->
            updatedEntries
            |> SnippetEntries.tryFindDuplicateText
            |> function
                | Some snippet -> Error $"Duplicate snippet text: {snippet}"
                | None -> Ok())
        |> Result.map (fun () ->
            { config with
                Snippets = updatedEntries
            })

    let setSnippets (getSnippetPath: unit -> string) (snippets: string seq) (patch: SnippetPatch) =
        let targets = Array.ofSeq snippets

        validatePatch patch
        |> Result.bind (fun validatedPatch ->
            if Array.isEmpty targets then
                Error "Specify at least one snippet to update."
            else
                loadConfig getSnippetPath
                |> function
                    | ConfigState.Empty -> Error $"Snippet not found: {targets[0]}"
                    | ConfigState.Invalid e -> e |> toError
                    | ConfigState.Valid config -> Ok config
                |> Result.bind (updateConfig targets validatedPatch)
                |> Result.bind (storeConfig getSnippetPath))
