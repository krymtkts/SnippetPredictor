namespace SnippetPredictor

module Suggestion =
    open System
    open System.Collections
    open System.IO
    open System.Globalization
    open System.Management.Automation.Subsystem.Prediction
    open System.Text.RegularExpressions
    open System.Threading

    open Config

    let getSnippetPath = Config.getSnippetPath

    module CaseSensitivity =
        [<Literal>]
        let sensitive = 1

        [<Literal>]
        let insensitive = 0

    module SearchCaseSensitivity =
        let ofBool =
            function
            | true -> CaseSensitivity.sensitive
            | false -> CaseSensitivity.insensitive

        let stringComparison =
            function
            | CaseSensitivity.sensitive -> StringComparison.Ordinal
            | _ -> StringComparison.OrdinalIgnoreCase

    [<Literal>]
    let Snp = "snp"

    [<Literal>]
    let Tip = "tip"

    let private snpCompletionIdentifiers = [| $":{Snp}" |]

    let private emptySnippetTexts = Generic.HashSet<string>(StringComparer.Ordinal)

    let private emptyGroupIndices =
        Generic.Dictionary<string, int array>(StringComparer.Ordinal)

    let private includeAll (_: SnippetEntry) = true

    let private includeCommand (snippet: SnippetEntry) =
        snippet.PredictionContexts
        |> PredictionContexts.overlaps PredictionContexts.Command

    let private includePipeline (snippet: SnippetEntry) =
        snippet.PredictionContexts
        |> PredictionContexts.overlaps PredictionContexts.Pipeline

    [<Literal>]
    let private ExactMatchRank = 0

    [<Literal>]
    let private PrefixMatchRank = 1

    [<Literal>]
    let private WordStartMatchRank = 2

    [<Literal>]
    let private SubstringMatchRank = 3

    [<Literal>]
    let private KeywordMatchRank = 4

    // NOTE: PSReadLine 2.4.5's ListView holds up to 50 entries across history and predictors.
    // NOTE: The prediction API does not report the view style, so the limit preserves prediction order rather than favoring InlineView candidates.
    [<Literal>]
    let private PredictionLimit = 50

    module Disposal =
        [<Literal>]
        let disposed = 1

        [<Literal>]
        let notDisposed = 0

        type Flag() =

            let mutable status = notDisposed

            member __.IsDisposed = Volatile.Read(&status) = disposed

            member __.TryMarkDisposed() =
                Interlocked.Exchange(&status, disposed) = notDisposed

            member __.IfNotDisposed(f: unit -> unit) = if __.IsDisposed then () else f ()
            member __.IfDisposed(f: unit -> unit) = if __.IsDisposed then f () else ()

    type private Snapshot =
        {
            Snippets: SnippetEntry array
            SnippetTexts: Generic.HashSet<string>
            GroupIds: string array
            GroupIndices: Generic.Dictionary<string, int array>
            CompletionIdentifiers: string array
            SearchComparison: StringComparison
            PredictOnlyWithIdentifier: bool
            HasValidConfiguration: bool
        }

    let inline private iterRankedMatches
        (matches: struct (int * int) array)
        count
        ranksPresent
        ([<InlineIfLambda>] action: int -> int -> unit)
        =
        let mutable outputIndex = 0

        let lastRank =
            if ranksPresent &&& (1 <<< KeywordMatchRank) = 0 then
                SubstringMatchRank
            else
                KeywordMatchRank

        for rank = ExactMatchRank to lastRank do
            if ranksPresent &&& (1 <<< rank) <> 0 then
                for position = 0 to count - 1 do
                    let struct (index, candidateRank) = matches[position]

                    if candidateRank = rank then
                        action outputIndex index
                        outputIndex <- outputIndex + 1

    [<TailCall>]
    let rec private skipWhitespace (query: string) offset =
        if offset < query.Length && Char.IsWhiteSpace query[offset] then
            skipWhitespace query (offset + 1)
        else
            offset

    [<TailCall>]
    let rec private keywordEnd (query: string) offset =
        if offset < query.Length && not (Char.IsWhiteSpace query[offset]) then
            keywordEnd query (offset + 1)
        else
            offset

    [<Struct>]
    type private SearchQuery =
        {
            Text: string
            Terms: struct (int * int) array
        }

    type Cache() as __ =

        let mutable snapshot =
            {
                Snippets = Array.empty
                SnippetTexts = emptySnippetTexts
                GroupIds = Array.empty
                GroupIndices = emptyGroupIndices
                CompletionIdentifiers = snpCompletionIdentifiers
                SearchComparison = StringComparison.OrdinalIgnoreCase
                PredictOnlyWithIdentifier = false
                HasValidConfiguration = false
            }

        let semaphore = new SemaphoreSlim(1, 1)
        let refreshCts = new CancellationTokenSource()
        let mutable watcher: FileSystemWatcher | null = null
        let disposed = Disposal.Flag()

        let disposeWatcher (w: FileSystemWatcher | null) =
            match w with
            | null -> ()
            | w ->
                try
                    w.EnableRaisingEvents <- false
                    w.Dispose()
                with :? ObjectDisposedException ->
                    ()

        let exchangeAndDisposeWatcher (newWatcher: FileSystemWatcher | null) =
            let oldWatcher = Interlocked.Exchange(&watcher, newWatcher)
            disposeWatcher oldWatcher

        let tryRemoveCurrentWatcher (expected: FileSystemWatcher) =
            let removed = Interlocked.CompareExchange(&watcher, null, expected)

            if Object.ReferenceEquals(removed, expected) then
                disposeWatcher expected
                true
            else
                false

        let createFallbackSnapshot snippets searchComparison : Snapshot =
            {
                Snippets = snippets
                SnippetTexts = emptySnippetTexts
                GroupIds = Array.empty
                GroupIndices = emptyGroupIndices
                CompletionIdentifiers = snpCompletionIdentifiers
                SearchComparison = searchComparison
                PredictOnlyWithIdentifier = false
                HasValidConfiguration = false
            }

        let createSnapshot (previous: Snapshot) result =
            match result with
            | ConfigState.Empty -> createFallbackSnapshot Array.empty previous.SearchComparison
            | ConfigState.Invalid errorEntry -> createFallbackSnapshot [| errorEntry |] previous.SearchComparison
            | ConfigState.Valid {
                                    SearchCaseSensitive = searchCaseSensitive
                                    PredictOnlyWithIdentifier = predictOnlyWithIdentifier
                                    Snippets = entries
                                } ->
                let snippets, snippetTexts =
                    match entries with
                    | null
                    | [||] -> Array.empty, emptySnippetTexts
                    | snippets -> snippets, Generic.HashSet<string>(StringComparer.Ordinal)

                let groupIndices =
                    if snippets.Length = 0 then
                        emptyGroupIndices
                    else
                        let groupBuffers =
                            Generic.Dictionary<string, Generic.List<int>>(StringComparer.Ordinal)

                        snippets
                        |> Array.iteri (fun index snippet ->
                            snippetTexts.Add snippet.Snippet |> ignore

                            match snippet.Group with
                            | null -> ()
                            | groupIds ->
                                groupIds
                                |> Array.iter (fun groupId ->
                                    match groupId with
                                    | Snp
                                    | Tip -> ()
                                    | _ ->
                                        match groupBuffers.TryGetValue groupId with
                                        | true, indices -> indices.Add index
                                        | false, _ ->
                                            let indices = Generic.List<int>()
                                            indices.Add index
                                            groupBuffers.Add(groupId, indices)))

                        let indicesByGroup =
                            Generic.Dictionary<string, int array>(groupBuffers.Count, StringComparer.Ordinal)

                        for KeyValue(groupId, indices) in groupBuffers do
                            indicesByGroup.Add(groupId, indices.ToArray())

                        indicesByGroup

                let groupIds =
                    groupIndices.Keys
                    |> Seq.toArray
                    |> Array.sortWith (fun left right -> StringComparer.Ordinal.Compare(left, right))

                let completionIdentifiers =
                    groupIds
                    |> Array.map (fun groupId -> $":{groupId}")
                    |> Array.append snpCompletionIdentifiers

                {
                    Snippets = snippets
                    SnippetTexts = snippetTexts
                    GroupIds = groupIds
                    GroupIndices = groupIndices
                    CompletionIdentifiers = completionIdentifiers
                    SearchComparison =
                        searchCaseSensitive
                        |> SearchCaseSensitivity.ofBool
                        |> SearchCaseSensitivity.stringComparison
                    HasValidConfiguration = true
                    PredictOnlyWithIdentifier = predictOnlyWithIdentifier
                }

        let startRefreshTask (path: string) =
            let cancellationToken = refreshCts.Token

            task {
                let mutable acquired = false

                try
                    try
                        do! semaphore.WaitAsync(cancellationToken)
                        acquired <- true
                        Logger.LogFile [ "Snippet refresh started." ]

                        let! result = parseSnippetFile path
                        let previous = Volatile.Read(&snapshot)
                        let next = createSnapshot previous result
                        Interlocked.Exchange(&snapshot, next) |> ignore

                        Logger.LogFile
                            [
                                $"""Snippet snapshot updated: {match result with
                                                               | ConfigState.Valid _ -> "Valid."
                                                               | ConfigState.Empty -> "Empty."
                                                               | ConfigState.Invalid _ -> "Invalid."}"""
                            ]
                    with
                    | :? OperationCanceledException
                    | :? ObjectDisposedException -> ()
                    | e -> Logger.LogFile [ $"Snippet refresh failed: {e.GetType().Name}." ]
                finally
                    if acquired then
                        try
                            semaphore.Release() |> ignore
                        with :? ObjectDisposedException ->
                            ()

            }
            |> ignore

        let refreshDebounceMs = 200
        let mutable pendingRefreshPath = ""

        let createGuardedTimer (invoke: unit -> unit) =
            new Timer(
                TimerCallback(fun _ ->
                    try
                        disposed.IfNotDisposed invoke
                    with
                    | :? ObjectDisposedException
                    | :? OperationCanceledException -> ()
                    | e -> Logger.LogFile [ $"Guarded timer callback failed: {e.GetType().Name}." ]),
                null,
                Timeout.Infinite,
                Timeout.Infinite
            )

        let refreshTimer =
            createGuardedTimer (fun () ->
                let path = Volatile.Read(&pendingRefreshPath)

                if not (String.IsNullOrWhiteSpace(path)) then
                    __.OnRefresh path
                    startRefreshTask path)

        let scheduleDebouncedRefresh (path: string) =
            Volatile.Write(&pendingRefreshPath, path)

            try
                refreshTimer.Change(refreshDebounceMs, Timeout.Infinite) |> ignore
            with :? ObjectDisposedException ->
                ()

        let watcherRestartBackoffMs = 200
        let mutable pendingRestartDirectory = ""

        let mutable restartAction: string -> unit = ignore

        let restartWatcherTimer =
            createGuardedTimer (fun () ->
                let path = Volatile.Read(&pendingRestartDirectory)

                if not (String.IsNullOrWhiteSpace(path)) then
                    restartAction path)

        let scheduleWatcherRestart (directory: string) =
            Volatile.Write(&pendingRestartDirectory, directory)

            try
                restartWatcherTimer.Change(watcherRestartBackoffMs, Timeout.Infinite) |> ignore
            with :? ObjectDisposedException ->
                ()

        let handleRefresh (e: FileSystemEventArgs) =
            disposed.IfNotDisposed(fun () ->
                Logger.LogFile [ $"Snippet file notification: {e.ChangeType}." ]
                scheduleDebouncedRefresh e.FullPath)

        let rec startFileWatchingEvent (directory: string) =
            disposed.IfNotDisposed(fun () ->
                let w = __.CreateWatcher(directory, Config.snippetFilesName)

                w.EnableRaisingEvents <- true
                w.IncludeSubdirectories <- false
                w.NotifyFilter <- NotifyFilters.LastWrite

                handleRefresh |> w.Created.Add
                handleRefresh |> w.Changed.Add

                w.Error.Add
                <| fun e ->
                    // NOTE: Only the currently registered watcher instance may restart.
                    if Object.ReferenceEquals(Volatile.Read(&watcher), w) then
                        if tryRemoveCurrentWatcher w then
                            scheduleWatcherRestart directory
                            Logger.LogFile [ $"Snippet watcher restart requested: {e.GetException().GetType().Name}." ]

                if disposed.IsDisposed then
                    // NOTE: Dispose immediately if already disposed.
                    disposeWatcher w
                else
                    exchangeAndDisposeWatcher w
                    Logger.LogFile [ "Snippet watcher registered." ])

        do
            // NOTE: Assign after definition to avoid forward-reference issues.
            restartAction <- startFileWatchingEvent

        let groupLabel (groups: string array) (searchedGroup: string | null) =
            match groups with
            | [| groupId |] -> groupId
            | _ ->
                let concatenatedLength = groups |> Array.sumBy _.Length |> (+) (groups.Length - 1)

                if concatenatedLength <= 12 then
                    String.Join(",", groups)
                else
                    let representativeGroup =
                        match searchedGroup with
                        | null -> groups[0]
                        | groupId -> groupId

                    $"{representativeGroup}+{groups.Length - 1}"

        let snippetToSuggestion (leadingInput: string) (searchedGroup: string | null) (s: SnippetEntry) =
            let text =
                if leadingInput.Length = 0 then
                    s.Snippet
                else
                    leadingInput + s.Snippet

            s.Group
            |> function
                | null -> PredictiveSuggestion(text, s.Tooltip)
                | groups ->
                    let label = groupLabel groups searchedGroup
                    PredictiveSuggestion(text, $"[{label}]{s.Tooltip}")

        let (|Empty|_|) = String.IsNullOrWhiteSpace

        let inputPattern = Regex("^\\s*:([a-zA-Z0-9]+)(\\s*)(.*)")

        let (|Prefix|_|) (value: string) =
            // NOTE: Remove the snippet or tooltip symbol from the input.
            // NOTE: These symbols are used to exclude other predictors from suggestions.
            let m = inputPattern.Match(value)

            if m.Success then
                (m.Groups[1].Value, m.Groups[3].Value.TrimEnd(), m.Groups[2].Length > 0) |> Some
            else
                None

        let (|NoPrefix|) (value: string) = value.Trim()

        let isWordCharacter (text: string) index =
            let character = text[index]

            // NOTE: U+0000 through U+007F covers all ASCII characters, including controls and punctuation.
            // NOTE: ASCII letters, digits, and '_' match the Unicode word categories below without a category lookup.
            if character <= '\u007F' then
                (character >= 'a' && character <= 'z')
                || (character >= 'A' && character <= 'Z')
                || (character >= '0' && character <= '9')
                || character = '_'
            else
                let index =
                    if
                        index > 0
                        && Char.IsLowSurrogate(character)
                        && Char.IsHighSurrogate(text[index - 1])
                    then
                        index - 1
                    else
                        index

                // NOTE: Letters, decimal digits, combining marks, and connector punctuation remain part of a word.
                // NOTE: Combining marks and connectors must not create word-start matches; other categories are delimiters.
                match CharUnicodeInfo.GetUnicodeCategory(text, index) with
                | UnicodeCategory.UppercaseLetter
                | UnicodeCategory.LowercaseLetter
                | UnicodeCategory.TitlecaseLetter
                | UnicodeCategory.ModifierLetter
                | UnicodeCategory.OtherLetter
                | UnicodeCategory.DecimalDigitNumber
                | UnicodeCategory.NonSpacingMark
                | UnicodeCategory.SpacingCombiningMark
                | UnicodeCategory.EnclosingMark
                | UnicodeCategory.ConnectorPunctuation -> true
                | _ -> false

        let hasWordStartInRange comparison (query: string) (text: string) start count =
            let finish = start + count
            let mutable position = text.IndexOf(query, start, count, comparison)
            let mutable wordStart = false

            while position >= 0 && not wordStart do
                wordStart <- not (isWordCharacter text (position - 1))

                if not wordStart then
                    let next = position + 1
                    position <- text.IndexOf(query, next, finish - next, comparison)

            wordStart

        let hasLaterWordStart (comparison: StringComparison) (query: string) (text: string) first =
            let next = text.IndexOf(query, first + 1, comparison)

            if next < 0 then
                false
            elif not (isWordCharacter text (next - 1)) then
                true
            else
                let last =
                    MemoryExtensions.LastIndexOf(text.AsSpan(), text.AsSpan(next, query.Length))

                if not (isWordCharacter text (last - 1)) then
                    true
                elif hasWordStartInRange comparison query text (last + 1) (text.Length - last - 1) then
                    true
                elif last > next then
                    hasWordStartInRange comparison query text (next + 1) (last + query.Length - next - 2)
                else
                    false

        let matchRank (comparison: StringComparison) (query: string) (text: string) =
            let first = text.IndexOf(query, comparison)

            if first < 0 then
                ValueNone
            elif first = 0 then
                ValueSome(
                    if text.Length = query.Length then
                        ExactMatchRank
                    else
                        PrefixMatchRank
                )
            else
                let wordStart =
                    if not (isWordCharacter text (first - 1)) then
                        true
                    else
                        let suffix = text.Length - query.Length

                        (suffix > first
                         && not (isWordCharacter text (suffix - 1))
                         && text.EndsWith(query, comparison))
                        || hasLaterWordStart comparison query text first

                ValueSome(if wordStart then WordStartMatchRank else SubstringMatchRank)

        let reserveSuggestions (suggestions: Generic.List<PredictiveSuggestion>) count =
            if suggestions.Capacity < suggestions.Count + count then
                suggestions.Capacity <- suggestions.Count + count

        let appendUnrankedSnippets (current: Snapshot) pred (suggestions: Generic.List<PredictiveSuggestion>) =
            let limit = PredictionLimit - suggestions.Count
            let mutable count = 0
            let mutable index = 0

            while count < limit && index < current.Snippets.Length do
                if pred current.Snippets[index] then
                    count <- count + 1

                index <- index + 1

            reserveSuggestions suggestions count

            for position = 0 to index - 1 do
                let snippet = current.Snippets[position]

                if pred snippet then
                    snippet |> snippetToSuggestion "" null |> suggestions.Add

        let appendUnrankedGroupSnippets
            (current: Snapshot)
            (indices: int array)
            (groupId: string)
            (suggestions: Generic.List<PredictiveSuggestion>)
            =
            let count = max 0 (min indices.Length (PredictionLimit - suggestions.Count))
            reserveSuggestions suggestions count

            for position = 0 to count - 1 do
                current.Snippets[indices[position]]
                |> snippetToSuggestion "" groupId
                |> suggestions.Add

        [<TailCall>]
        let rec matchKeywords (source: ReadOnlySpan<char>) comparison (query: SearchQuery) index =
            if index = query.Terms.Length then
                true
            else
                let struct (start, length) = query.Terms[index]

                if source.Contains(query.Text.AsSpan(start, length), comparison) then
                    matchKeywords source comparison query (index + 1)
                else
                    false

        let literalQuery text = { Text = text; Terms = Array.empty }

        let keywordQuery text =
            let firstEnd = keywordEnd text 0

            if firstEnd = 0 || firstEnd = text.Length then
                literalQuery text
            else
                let secondStart = skipWhitespace text firstEnd

                if secondStart = text.Length then
                    literalQuery text
                else
                    let mutable count = 1
                    let mutable offset = secondStart

                    while offset < text.Length do
                        count <- count + 1
                        offset <- offset |> keywordEnd text |> skipWhitespace text

                    let terms = Array.zeroCreate count
                    terms[0] <- struct (0, firstEnd)
                    offset <- secondStart

                    for index = 1 to count - 1 do
                        let finish = keywordEnd text offset
                        terms[index] <- struct (offset, finish - offset)
                        offset <- skipWhitespace text finish

                    { Text = text; Terms = terms }

        let matchSearchRank comparison (query: SearchQuery) (text: string) =
            match matchRank comparison query.Text text with
            | ValueNone when query.Terms.Length > 0 && matchKeywords (text.AsSpan()) comparison query 0 ->
                ValueSome KeywordMatchRank
            | rank -> rank

        let collectCompletionMatches (current: Snapshot) (pred: SnippetEntry -> bool) (query: SearchQuery) =
            let mutable matches: struct (int * int) array = Array.empty
            let mutable count = 0
            let mutable limit = 0
            let mutable ranksPresent = 0

            for index = 0 to current.Snippets.Length - 1 do
                let snippet = current.Snippets[index]

                if pred snippet then
                    match matchSearchRank current.SearchComparison query snippet.Snippet with
                    | ValueSome rank ->
                        if count = 0 then
                            limit <- current.Snippets.Length - index
                            matches <- Array.zeroCreate (min 4 limit)
                        elif count = matches.Length then
                            let capacity = count + min count (limit - count)
                            let expanded = Array.zeroCreate capacity
                            Array.Copy(matches, expanded, count)
                            matches <- expanded

                        matches[count] <- struct (index, rank)
                        count <- count + 1
                        ranksPresent <- ranksPresent ||| (1 <<< rank)
                    | ValueNone -> ()

            struct (matches, count, ranksPresent)

        let collectGroupCompletionMatches (current: Snapshot) (indices: int array) (query: SearchQuery) =
            let mutable matches: struct (int * int) array = Array.empty
            let mutable count = 0
            let mutable limit = 0
            let mutable ranksPresent = 0

            for position = 0 to indices.Length - 1 do
                let index = indices[position]
                let snippet = current.Snippets[index]

                match matchSearchRank current.SearchComparison query snippet.Snippet with
                | ValueSome rank ->
                    if count = 0 then
                        limit <- indices.Length - position
                        matches <- Array.zeroCreate (min 4 limit)
                    elif count = matches.Length then
                        let capacity = count + min count (limit - count)
                        let expanded = Array.zeroCreate capacity
                        Array.Copy(matches, expanded, count)
                        matches <- expanded

                    matches[count] <- struct (index, rank)
                    count <- count + 1
                    ranksPresent <- ranksPresent ||| (1 <<< rank)
                | ValueNone -> ()

            struct (matches, count, ranksPresent)

        let collectPredictionMatches (current: Snapshot) pred field limit query =
            let mutable buckets: struct ((int array | null) * int) array = Array.empty

            for index = 0 to current.Snippets.Length - 1 do
                let snippet = current.Snippets[index]

                if pred snippet then
                    match matchSearchRank current.SearchComparison query (field snippet) with
                    | ValueSome rank ->
                        if buckets.Length = 0 then
                            buckets <- Array.zeroCreate (KeywordMatchRank + 1)

                        match buckets[rank] with
                        | struct (null, _) ->
                            let indices = Array.zeroCreate (min limit (current.Snippets.Length - index))
                            indices[0] <- index
                            buckets[rank] <- struct (indices, 1)
                        | struct (indices, count) when count < indices.Length ->
                            indices[count] <- index
                            buckets[rank] <- struct (indices, count + 1)
                        | _ -> ()
                    | ValueNone -> ()

            buckets

        let collectGroupPredictionMatches (current: Snapshot) (indices: int array) limit query =
            let mutable buckets: struct ((int array | null) * int) array = Array.empty

            for position = 0 to indices.Length - 1 do
                let index = indices[position]
                let snippet = current.Snippets[index]

                match matchSearchRank current.SearchComparison query snippet.Snippet with
                | ValueSome rank ->
                    if buckets.Length = 0 then
                        buckets <- Array.zeroCreate (KeywordMatchRank + 1)

                    match buckets[rank] with
                    | struct (null, _) ->
                        let rankIndices = Array.zeroCreate (min limit (indices.Length - position))
                        rankIndices[0] <- index
                        buckets[rank] <- struct (rankIndices, 1)
                    | struct (rankIndices, count) when count < rankIndices.Length ->
                        rankIndices[count] <- index
                        buckets[rank] <- struct (rankIndices, count + 1)
                    | _ -> ()
                | ValueNone -> ()

            buckets

        let appendRankedSnippets
            (current: Snapshot)
            (leadingInput: string)
            (groupId: string | null)
            (suggestions: Generic.List<PredictiveSuggestion>)
            (buckets: struct ((int array | null) * int) array)
            =
            let count = buckets |> Array.sumBy (fun struct (_, count) -> count)
            reserveSuggestions suggestions (min count (PredictionLimit - suggestions.Count))

            for struct (indices, count) in buckets do
                match indices with
                | null -> ()
                | indices ->
                    let count = min count (PredictionLimit - suggestions.Count)

                    for position = 0 to count - 1 do
                        current.Snippets[indices[position]]
                        |> snippetToSuggestion leadingInput groupId
                        |> suggestions.Add

        let chooseSnippets
            (current: Snapshot)
            (pred: SnippetEntry -> bool)
            (field: SnippetEntry -> string)
            (suggestions: Generic.List<PredictiveSuggestion>)
            (query: SearchQuery)
            =
            if String.IsNullOrEmpty(query.Text) then
                appendUnrankedSnippets current pred suggestions
            elif suggestions.Count < PredictionLimit then
                let limit = PredictionLimit - suggestions.Count

                collectPredictionMatches current pred field limit query
                |> appendRankedSnippets current "" null suggestions

            suggestions

        let chooseGroupSnippets
            (current: Snapshot)
            indices
            groupId
            (suggestions: Generic.List<PredictiveSuggestion>)
            query
            =
            if String.IsNullOrEmpty(query.Text) then
                appendUnrankedGroupSnippets current indices groupId suggestions
            elif suggestions.Count < PredictionLimit then
                let limit = PredictionLimit - suggestions.Count

                collectGroupPredictionMatches current indices limit query
                |> appendRankedSnippets current "" groupId suggestions

            suggestions

        let unrankedCompletionTexts (current: Snapshot) pred =
            current.Snippets
            |> Seq.choose (fun x -> if pred x then Some x.Snippet else None)
            |> Seq.toArray

        let unrankedGroupCompletionTexts (current: Snapshot) (indices: int array) =
            indices |> Array.map (fun index -> current.Snippets[index].Snippet)

        let chooseCompletionTexts (current: Snapshot) pred query =
            if String.IsNullOrEmpty(query) then
                unrankedCompletionTexts current pred
            else
                let struct (matches, count, ranksPresent) =
                    query |> keywordQuery |> collectCompletionMatches current pred

                if count = 0 then
                    Array.empty
                else
                    let texts = Array.zeroCreate count

                    iterRankedMatches matches count ranksPresent (fun position index ->
                        texts[position] <- current.Snippets[index].Snippet)

                    texts

        let chooseGroupCompletionTexts (current: Snapshot) (indices: int array) query =
            if String.IsNullOrEmpty(query) then
                unrankedGroupCompletionTexts current indices
            else
                let struct (matches, count, ranksPresent) =
                    query |> keywordQuery |> collectGroupCompletionMatches current indices

                if count = 0 then
                    Array.empty
                else
                    let texts = Array.zeroCreate count

                    iterRankedMatches matches count ranksPresent (fun position index ->
                        texts[position] <- current.Snippets[index].Snippet)

                    texts

        let completionIdentifierPattern = Regex("^\\s*:([a-zA-Z0-9]*)$")

        let (|CompletionIdentifier|_|) (value: string) =
            let m = completionIdentifierPattern.Match(value)

            if m.Success then Some m.Groups[1].Value else None

        let basicGroupIds = [| Snp; Tip |]

        let isKnownGroupIdOrPrefix (current: Snapshot) input =
            current.GroupIds
            |> Seq.append basicGroupIds
            |> Seq.exists (fun groupId -> groupId.StartsWith(input, StringComparison.Ordinal))

        let chooseGroupIds (current: Snapshot) input =
            current.GroupIds
            |> Seq.append basicGroupIds
            |> Seq.choose (fun groupId ->
                if groupId <> input && groupId.StartsWith(input) then
                    ($":{groupId}", "") |> PredictiveSuggestion |> Some
                else
                    None)

        let chooseCompletionGroupIds (current: Snapshot) input =
            let prefix = $":{input}"

            current.CompletionIdentifiers
            |> Array.filter (fun identifier -> identifier.StartsWith(prefix, StringComparison.Ordinal))

        let chooseContextualSnippets (current: Snapshot) (context: PredictionContext) =
            let input = context.InputAst.Extent.Text

            match PredictionInput.tryCommandRange context with
            | ValueNone ->
                input.Trim()
                |> literalQuery
                |> chooseSnippets current includeCommand _.Snippet (Generic.List<PredictiveSuggestion>())
            | ValueSome(struct (start, length, predictionContext)) ->
                let query = input.Substring(start, length).Trim()
                let suggestions = Generic.List<PredictiveSuggestion>()

                let pred =
                    if predictionContext = PredictionContexts.Pipeline then
                        includePipeline
                    else
                        includeCommand

                let buckets =
                    query
                    |> literalQuery
                    |> collectPredictionMatches current pred _.Snippet PredictionLimit

                if buckets.Length > 0 then
                    let leadingInput = input.Substring(0, start)
                    appendRankedSnippets current leadingInput null suggestions buckets

                suggestions

        let predict (current: Snapshot) context input =
            match input with
            | Empty -> Generic.List<PredictiveSuggestion>()
            | Prefix(groupId, input, hasSeparator) ->
                let suggestions = Generic.List<PredictiveSuggestion>()

                if not hasSeparator && String.IsNullOrWhiteSpace(input) then
                    chooseGroupIds current groupId
                    |> Seq.truncate PredictionLimit
                    |> Seq.iter suggestions.Add

                let query =
                    if groupId = Tip then
                        literalQuery input
                    else
                        keywordQuery input

                match groupId with
                | Snp -> chooseSnippets current includeAll _.Snippet suggestions query
                | Tip -> chooseSnippets current includeAll _.Tooltip suggestions query
                | groupId ->
                    match current.GroupIndices.TryGetValue groupId with
                    | true, indices -> chooseGroupSnippets current indices groupId suggestions query
                    | false, _ -> suggestions
            | NoPrefix input ->
                if current.PredictOnlyWithIdentifier && input <> ":" then
                    Generic.List<PredictiveSuggestion>()
                else
                    let filterByContext = current.HasValidConfiguration && input <> ":"

                    match context with
                    | ValueSome context when filterByContext -> chooseContextualSnippets current context
                    | _ ->
                        let pred = if filterByContext then includeCommand else includeAll

                        input
                        |> literalQuery
                        |> chooseSnippets current pred _.Snippet (Generic.List<PredictiveSuggestion>())

        member __.getPredictiveSuggestions(input: string) : Generic.List<PredictiveSuggestion> =
            predict (Volatile.Read(&snapshot)) ValueNone input

        member __.isRegisteredSnippet(input: string) =
            let current = Volatile.Read(&snapshot)

            not disposed.IsDisposed
            && current.HasValidConfiguration
            && current.SnippetTexts.Contains input

        member __.getContextualSuggestions(context: PredictionContext) : Generic.List<PredictiveSuggestion> =
            let current = Volatile.Read(&snapshot)
            predict current (ValueSome context) context.InputAst.Extent.Text

        abstract CreateWatcher: directory: string * filter: string -> FileSystemWatcher

        default _.CreateWatcher(directory: string, filter: string) =
            new FileSystemWatcher(directory, filter)

        abstract OnRefresh: path: string -> unit
        default _.OnRefresh(_path: string) = ()

        member __.load getSnippetPath =
            let snippetDirectory, snippetPath = getSnippetPath ()
            startRefreshTask snippetPath
            startFileWatchingEvent snippetDirectory

        member __.getCompletionTexts(input: string) =
            let current = Volatile.Read(&snapshot)

            match input with
            | Prefix(groupId, searchInput, hasSeparator) ->
                match groupId with
                | Snp -> chooseCompletionTexts current includeAll searchInput
                | Tip -> Array.empty
                | groupId ->
                    match current.GroupIndices.TryGetValue groupId with
                    | true, indices -> chooseGroupCompletionTexts current indices searchInput
                    | false, _ when not hasSeparator && String.IsNullOrEmpty(searchInput) ->
                        chooseCompletionGroupIds current groupId
                    | false, _ -> Array.empty
            | CompletionIdentifier groupId -> chooseCompletionGroupIds current groupId
            | _ -> Array.empty

        member __.getExactIdentifierSnippetTexts(input: string) =
            let current = Volatile.Read(&snapshot)

            if current.HasValidConfiguration then
                match input with
                | Prefix(groupId, searchInput, false) when String.IsNullOrEmpty(searchInput) ->
                    match groupId with
                    | Snp -> includeAll |> unrankedCompletionTexts current
                    | Tip -> Array.empty
                    | groupId ->
                        match current.GroupIndices.TryGetValue groupId with
                        | true, indices -> unrankedGroupCompletionTexts current indices
                        | false, _ -> Array.empty
                | _ -> Array.empty
            else
                Array.empty

        member __.isUnknownGroupIdentifier(input: string) =
            let current = Volatile.Read(&snapshot)

            if current.HasValidConfiguration then
                match input with
                | CompletionIdentifier groupId when not (String.IsNullOrEmpty(groupId)) ->
                    not (isKnownGroupIdOrPrefix current groupId)
                | _ -> false
            else
                false

        interface IDisposable with
            member __.Dispose() =
                if disposed.TryMarkDisposed() then
                    refreshCts.Cancel()

                    refreshTimer.Dispose()
                    restartWatcherTimer.Dispose()

                    exchangeAndDisposeWatcher null
                    refreshCts.Dispose()
                    semaphore.Dispose()
