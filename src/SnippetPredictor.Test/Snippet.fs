module SnippetPredictorTest.Snippet

open Expecto
open Expecto.Flip

open SnippetPredictor
open SnippetPredictorTest.Utility

open System
open System.Diagnostics
open System.IO

[<Tests>]
let tests_predictionRanking =
    let withCache sensitive texts action =
        let entries =
            texts
            |> Array.mapi (fun index text ->
                {|
                    Snippet = text
                    Tooltip = $"tooltip {index}"
                    Group = "git"
                |})

        let json =
            System.Text.Json.JsonSerializer.Serialize(
                {|
                    SearchCaseSensitive = sensitive
                    Snippets = entries
                |}
            )

        use file = new TempFile(".snippet-predictor.json", json)
        use cache = new Suggestion.Cache()
        cache.load (fun () -> file.GetSnippetDirectoryPath(), file.GetSnippetPath())

        (fun () -> cache.getCompletionTexts(":snp").Length = texts.Length)
        |> expectEventually "should load ranking fixtures"

        action cache

    let suggestions input (cache: Suggestion.Cache) =
        cache.getPredictiveSuggestions input
        |> Seq.map (fun suggestion -> suggestion.SuggestionText, suggestion.ToolTip)
        |> Seq.toArray

    testList
        "prediction relevance"
        [
            test "keeps later higher ranked predictions when lower ranks have filled" {
                let distributed = Array.init 120 (fun index -> $"git log --graph # {index}")
                let literal = Array.init 60 (fun index -> $"log graph # {index}")

                withCache false (Array.append distributed literal) (fun cache ->
                    suggestions ":snp log graph" cache
                    |> Array.map fst
                    |> Expect.equal "should keep the first 50 higher ranked predictions" literal[..49]

                    cache.getCompletionTexts ":snp log graph"
                    |> Expect.equal "should not truncate completion ranks" (Array.append literal distributed))
            }
            test "limits predictions without limiting completion or exact identifier matches" {
                let texts = Array.init 60 (fun index -> $"git status # {index}")

                withCache false texts (fun cache ->
                    [| "git"; ":snp git"; ":git git"; ":tip tooltip"; ":snp" |]
                    |> Array.iter (fun input ->
                        suggestions input cache
                        |> Array.map fst
                        |> Expect.equal $"should limit {input} without changing order" texts[..49])

                    cache.getCompletionTexts ":snp git"
                    |> Expect.equal "should keep all completion candidates" texts

                    cache.getExactIdentifierSnippetTexts ":snp"
                    |> Expect.equal "should keep all exact identifier matches" texts)
            }
            test "does not promote an inline match beyond the prediction limit" {
                let ranked = Array.init 50 (fun index -> $"git status # {index}")
                let texts = Array.append ranked [| ":snp git inline" |]

                withCache false texts (fun cache ->
                    suggestions ":snp git" cache
                    |> Array.map fst
                    |> Expect.equal "should preserve rank rather than promote the inline match" ranked)
            }
            test "keeps the preceding command in limited contextual predictions" {
                let ranked = Array.init 60 (fun index -> $"Write-Output git # {index}")
                let inlineMatches = [| "GIT status"; "git status" |]

                let texts = Array.append ranked inlineMatches

                let leading = "Write-Host start; "

                withCache false texts (fun cache ->
                    let context =
                        System.Management.Automation.Subsystem.Prediction.PredictionContext.Create(leading + "git")

                    cache.getContextualSuggestions context
                    |> Seq.map _.SuggestionText
                    |> Seq.toArray
                    |> Expect.equal
                        "should preserve the highest ranked candidates and the leading command"
                        (Array.append inlineMatches ranked[..47]
                         |> Array.map (fun text -> leading + text)))
            }
            test "keeps literal matching outside explicit snippet searches" {
                withCache false [| "git log --graph" |] (fun cache ->
                    [|
                        "log graph"
                        "Write-Host start; log graph"
                        "Get-Item . | log graph"
                        "if ($true) { log graph"
                        ":tip tooltip 0"
                    |]
                    |> Array.iter (fun input ->
                        let expected =
                            if input = ":tip tooltip 0" then
                                [| "git log --graph", "[git]tooltip 0" |]
                            else
                                [||]

                        suggestions input cache
                        |> Expect.equal $"should preserve literal matching for {input}" expected)

                    suggestions ":tip 0 tooltip" cache
                    |> Expect.isEmpty "should not match tooltip words in reverse order")
            }
            test "ranks literal matches before distributed keyword matches for explicit identifiers" {
                let texts =
                    [|
                        "git status"
                        "git"
                        "git log --oneline --graph --all"
                        "git graph"
                        "graph git"
                        "git   graph"
                    |]

                [| false; true |]
                |> Array.iter (fun sensitive ->
                    withCache sensitive texts (fun cache ->
                        [| ":snp"; ":git" |]
                        |> Array.iter (fun identifier ->
                            [|
                                "log graph", [| 2 |]
                                "git git", [| 0; 1; 2; 3; 4; 5 |]
                                "git graph", [| 3; 2; 4; 5 |]
                                "graph git", [| 4; 2; 3; 5 |]
                                "git   graph", [| 5; 2; 3; 4 |]
                                "git\tgraph", [| 2; 3; 4; 5 |]
                                "LOG graph", if sensitive then [||] else [| 2 |]
                                "'log' graph", [||]
                                "log graph missing", [||]
                                "git log graph oneline", [| 2 |]
                                "git log graph missing", [||]
                                "log", [| 2 |]
                            |]
                            |> Array.iter (fun (query, indices) ->
                                let input = $"{identifier} {query}"
                                let expected = indices |> Array.map (fun index -> texts[index])

                                suggestions input cache
                                |> Array.map fst
                                |> Expect.equal $"should predict matching snippets for {input}" expected

                                cache.getCompletionTexts input
                                |> Expect.equal $"should complete matching snippets for {input}" expected))))
            }
            test "ranks predictions and completions while preserving exact identifier accept order" {
                let texts =
                    [|
                        "digit"
                        "Write-Host git"
                        "git status"
                        "git"
                        "git log"
                        "digit git"
                        "git show"
                        "unrelated"
                    |]

                withCache false texts (fun cache ->
                    let expected =
                        [| 3; 2; 4; 6; 1; 5; 0 |]
                        |> Array.map (fun index -> texts[index], $"[git]tooltip {index}")

                    for input in [ "git"; "  git  "; ":snp git"; ":git git" ] do
                        cache |> suggestions input |> Expect.equal "should rank stably" expected

                    let ranked = expected |> Array.map fst

                    [| ":snp git"; ":git git" |]
                    |> Array.iter (fun input ->
                        cache.getCompletionTexts input
                        |> Expect.equal "should rank completions stably" ranked)

                    cache.getExactIdentifierSnippetTexts ":git"
                    |> Expect.equal "should retain accept order" texts

                    for input in [ ":snp"; ":git"; ":tip" ] do
                        cache
                        |> suggestions input
                        |> Array.map fst
                        |> Expect.equal "should retain empty-query order" texts

                    for input in [ ""; "   " ] do
                        cache
                        |> suggestions input
                        |> Expect.isEmpty "should not predict empty ordinary input"

                    cache
                    |> suggestions ":g"
                    |> Array.map fst
                    |> Expect.equal "should keep identifiers ahead of snippets" [| ":git" |])
            }

            test "ranks raw tooltips instead of snippets or displayed group labels" {
                let texts = [| "git"; "git status"; "digit"; "Write-Host git" |]

                let entries =
                    Array.zip texts [| "digit"; "Write-Host git"; "git status"; "git" |]
                    |> Array.map (fun (snippet, tooltip) ->
                        {|
                            Snippet = snippet
                            Tooltip = tooltip
                            Group = if snippet = "Write-Host git" then "other" else "git"
                        |})

                use file =
                    new TempFile(
                        ".snippet-predictor.json",
                        System.Text.Json.JsonSerializer.Serialize({| Snippets = entries |})
                    )

                use cache = new Suggestion.Cache()
                cache.load (fun () -> file.GetSnippetDirectoryPath(), file.GetSnippetPath())

                (fun () -> cache.getCompletionTexts(":snp").Length = texts.Length)
                |> expectEventually "should load tooltip fixtures"

                cache
                |> suggestions ":tip git"
                |> Array.map fst
                |> Expect.equal "should rank by tooltip" [| texts[3]; texts[2]; texts[1]; texts[0] |]

                cache
                |> suggestions ":tip [git]"
                |> Expect.isEmpty "should not search rendered group labels"

                cache
                |> suggestions ":git git"
                |> Array.map fst
                |> Expect.equal "should exclude other groups" [| "git"; "git status"; "digit" |]
            }

            test "preserves Group query order across prediction, completion, and exact accept" {
                let entries
                    : {|
                        Snippet: string
                        Tooltip: string
                        Group: string | null
                    |} array =
                    [|
                        {|
                            Snippet = "git status"
                            Tooltip = "status"
                            Group = "git"
                        |}
                        {|
                            Snippet = "git diff"
                            Tooltip = "diff"
                            Group = "other"
                        |}
                        {|
                            Snippet = "git commit"
                            Tooltip = "commit"
                            Group = "git"
                        |}
                        {|
                            Snippet = "git log"
                            Tooltip = "log"
                            Group = null
                        |}
                        {|
                            Snippet = "git show"
                            Tooltip = "show"
                            Group = "git"
                        |}
                    |]

                let expected = [| "git status"; "git commit"; "git show" |]

                use file =
                    new TempFile(
                        ".snippet-predictor.json",
                        System.Text.Json.JsonSerializer.Serialize({| Snippets = entries |})
                    )

                use cache = new Suggestion.Cache()
                cache.load (fun () -> file.GetSnippetDirectoryPath(), file.GetSnippetPath())

                (fun () -> cache.getCompletionTexts(":git").Length = expected.Length)
                |> expectEventually "should load mixed Group fixtures"

                [| ":git"; ":git git" |]
                |> Array.iter (fun input ->
                    cache
                    |> suggestions input
                    |> Array.map fst
                    |> Expect.equal $"should predict Group snippets in registration order for {input}" expected

                    cache.getCompletionTexts input
                    |> Expect.equal $"should complete Group snippets in registration order for {input}" expected)

                cache.getExactIdentifierSnippetTexts ":git"
                |> Expect.equal "should accept Group snippets in registration order" expected

                cache.getCompletionTexts ":Git git"
                |> Expect.isEmpty "should keep Group lookup case-sensitive"
            }

            for sensitive in [ false; true ] do
                testCase $"case comparison {sensitive}" (fun () ->
                    let texts = [| "GIT"; "DIGIT"; "git"; "GIT status"; "Write GIT"; "digit" |]

                    withCache sensitive texts (fun cache ->
                        let expected =
                            if sensitive then
                                [| "git"; "digit" |]
                            else
                                [| "GIT"; "git"; "GIT status"; "Write GIT"; "DIGIT"; "digit" |]

                        cache
                        |> suggestions "git"
                        |> Array.map fst
                        |> Expect.equal "should honor comparison at every rank" expected

                        cache.getCompletionTexts ":snp git"
                        |> Expect.equal "should honor comparison when ranking completions" expected

                        let comparison =
                            if sensitive then
                                StringComparison.Ordinal
                            else
                                StringComparison.OrdinalIgnoreCase

                        let membership =
                            texts
                            |> Array.filter (fun text -> text.Contains("git", comparison))
                            |> Array.sort

                        cache
                        |> suggestions "git"
                        |> Array.map fst
                        |> Array.sort
                        |> Expect.equal "should retain Contains membership" membership))

            for sensitive in [ false; true ] do
                testCase $"classifies all ASCII boundaries with case comparison {sensitive}" (fun () ->
                    let characters = Array.init 128 char
                    let texts = characters |> Array.map (fun character -> $"x{character}git")

                    let isWordCharacter character =
                        Char.IsLetterOrDigit character || character = '_'

                    let expected =
                        Array.append
                            (characters |> Array.filter (isWordCharacter >> not))
                            (characters |> Array.filter isWordCharacter)
                        |> Array.map (fun character -> $"x{character}git")

                    withCache sensitive texts (fun cache ->
                        cache
                        |> suggestions "git"
                        |> Array.map fst
                        |> Expect.equal "should preserve the top ASCII boundary ranks" (Array.truncate 50 expected)

                        cache.getCompletionTexts ":snp git"
                        |> Expect.equal "should preserve all ASCII boundary ranks in completion" expected))

            for sensitive in [ false; true ] do
                testCase $"finds later word starts with opposite case {sensitive}" (fun () ->
                    let texts = [| "digit"; "digit GIT"; "DIGIT"; "DIGIT git" |]

                    withCache sensitive texts (fun cache ->
                        let lowerExpected, upperExpected =
                            if sensitive then
                                [| texts[3]; texts[0]; texts[1] |], [| texts[1]; texts[2]; texts[3] |]
                            else
                                [| texts[1]; texts[3]; texts[0]; texts[2] |],
                                [| texts[1]; texts[3]; texts[0]; texts[2] |]

                        cache
                        |> suggestions "git"
                        |> Array.map fst
                        |> Expect.equal "should honor comparison at later uppercase initials" lowerExpected

                        cache
                        |> suggestions "GIT"
                        |> Array.map fst
                        |> Expect.equal "should honor comparison at later lowercase initials" upperExpected))

            test "preserves sparse matches and empty results" {
                for matchIndex in [ 0; 64; 127 ] do
                    let texts = Array.init 128 (fun index -> $"unrelated {index}")
                    texts[matchIndex] <- "git"

                    withCache false texts (fun cache ->
                        for input in [ "git"; ":snp git"; ":git git" ] do
                            cache
                            |> suggestions input
                            |> Expect.equal
                                "should retain the only match and its tooltip"
                                [| "git", $"[git]tooltip {matchIndex}" |]

                        for input in [ "missing"; ":snp missing"; ":git missing"; ":unknown git" ] do
                            cache |> suggestions input |> Expect.isEmpty "should return no candidates")
            }

            test "preserves stable ranks across array growth" {
                for count in [ 1; 4; 5; 16; 17; 129 ] do
                    let texts =
                        Array.append
                            (Array.init 7 (fun index -> $"unrelated {index}"))
                            (Array.init count (fun index ->
                                match index % 4 with
                                | 0 -> $"digit {index}"
                                | 1 -> $"Write git {index}"
                                | 2 -> $"git status {index}"
                                | _ when index = 3 -> "git"
                                | _ -> $"git show {index}"))

                    let expected =
                        [| 3; 2; 1; 0 |]
                        |> Array.collect (fun expectedRank ->
                            texts
                            |> Array.mapi (fun index text -> index, text)
                            |> Array.choose (fun (index, text) ->
                                let sampleIndex = index - 7

                                let rank =
                                    if sampleIndex < 0 then
                                        -1
                                    elif sampleIndex = 3 then
                                        3
                                    else
                                        match sampleIndex % 4 with
                                        | 2
                                        | 3 -> 2
                                        | 1 -> 1
                                        | _ -> 0

                                if rank = expectedRank then
                                    Some(text, $"[git]tooltip {index}")
                                else
                                    None))

                    withCache false texts (fun cache ->
                        for input in [ "git"; ":snp git"; ":git git" ] do
                            cache
                            |> suggestions input
                            |> Expect.equal
                                "should preserve the highest ranked predictions"
                                (Array.truncate 50 expected))
            }

            test "keeps matching identifiers before unranked snippets" {
                let entries =
                    [| "git", "git"; "unrelated", "gitextra" |]
                    |> Array.map (fun (snippet, group) ->
                        {|
                            Snippet = snippet
                            Tooltip = "tooltip"
                            Group = group
                        |})

                use file =
                    new TempFile(
                        ".snippet-predictor.json",
                        System.Text.Json.JsonSerializer.Serialize({| Snippets = entries |})
                    )

                use cache = new Suggestion.Cache()
                cache.load (fun () -> file.GetSnippetDirectoryPath(), file.GetSnippetPath())

                (fun () -> cache.getCompletionTexts(":snp").Length = entries.Length)
                |> expectEventually "should load identifier fixtures"

                cache
                |> suggestions ":git"
                |> Expect.equal
                    "should retain identifier and snippet order"
                    [| ":gitextra", ""; "git", "[git]tooltip" |]
            }

            test "recognizes Unicode word characters and delimiter boundaries" {
                let inside =
                    [|
                        "my_git"
                        "1git"
                        "égit"
                        "a\u0301git"
                        "\U00010400git"
                        "\U0001D7CEgit"
                        "x\u203Fgit"
                    |]

                let starts = [| " git"; "'git"; "Invoke-gitstatus"; "\U0001F600git"; "digit git" |]

                withCache false (Array.append inside starts) (fun cache ->
                    cache
                    |> suggestions "git"
                    |> Array.map fst
                    |> Expect.equal "should classify left boundaries only" (Array.append starts inside))
            }

            test "finds overlapping matches and later word starts" {
                withCache false [| "zaba"; "zababa aba"; "aba"; "aba tail" |] (fun cache ->
                    cache
                    |> suggestions "aba"
                    |> Array.map fst
                    |> Expect.equal "should use the best occurrence" [| "aba"; "aba tail"; "zababa aba"; "zaba" |])

                withCache false [| "xa-a"; "xa-a-a" |] (fun cache ->
                    cache
                    |> suggestions "a-a"
                    |> Array.map fst
                    |> Expect.equal "should inspect overlapping occurrences" [| "xa-a-a"; "xa-a" |])
            }

            test "finds middle word starts when later occurrences are internal" {
                let texts =
                    [|
                        "digit digit"
                        "digit digit digit"
                        "digit digit git digit"
                        "digit git digit"
                        "digit digit git"
                        "digit digit digit git digit digit"
                        "git"
                    |]

                withCache false texts (fun cache ->
                    cache
                    |> suggestions "git"
                    |> Array.map fst
                    |> Expect.equal
                        "should consider every occurrence needed for the best rank"
                        [| texts[6]; texts[2]; texts[3]; texts[4]; texts[5]; texts[0]; texts[1] |])
            }

            test "skips trailing query initials without losing middle word starts" {
                let texts =
                    [|
                        "digit digit gx gix g"
                        "digit digit git gx gix g"
                        "digit digit GIT gx gix g"
                        "digit digit git" + String.replicate 10000 "x"
                        "digit digit digit" + String.replicate 10000 "x"
                    |]

                for sensitive in [ false; true ] do
                    let expected =
                        if sensitive then
                            [| texts[1]; texts[3]; texts[0]; texts[2]; texts[4] |]
                        else
                            [| texts[1]; texts[2]; texts[3]; texts[0]; texts[4] |]

                    withCache sensitive texts (fun cache ->
                        cache
                        |> suggestions "git"
                        |> Array.map fst
                        |> Expect.equal "should validate full queries and preserve stable ranks" expected)
            }

            test "retains overlapping and differently cased matches around the literal endpoint" {
                let texts =
                    [|
                        "xaaa xaaaa"
                        "xaaa aa xaaaa"
                        "xaaa AA xaaaa"
                        "xaaa xaaa AA"
                        "xaaa aa xa"
                    |]

                for sensitive in [ false; true ] do
                    let expected =
                        if sensitive then
                            [| texts[1]; texts[4]; texts[0]; texts[2]; texts[3] |]
                        else
                            [| texts[1]; texts[2]; texts[3]; texts[4]; texts[0] |]

                    withCache sensitive texts (fun cache ->
                        cache
                        |> suggestions "aa"
                        |> Array.map fst
                        |> Expect.equal "should inspect both sides of the literal endpoint" expected)
            }

            test "ranks alternating-case repeated matches without losing word starts" {
                let repeated = String.replicate 25 "digit DIGIT "
                let tail = String.replicate 10000 "x"

                let texts =
                    [|
                        repeated + repeated + tail
                        repeated + repeated + "GIT"
                        repeated + "GIT " + repeated + tail
                        repeated + "git " + repeated + tail
                    |]

                for sensitive in [ false; true ] do
                    let expected =
                        if sensitive then
                            [| texts[3]; texts[0]; texts[1]; texts[2] |]
                        else
                            [| texts[1]; texts[2]; texts[3]; texts[0] |]

                    withCache sensitive texts (fun cache ->
                        cache
                        |> suggestions "git"
                        |> Array.map fst
                        |> Expect.equal "should preserve word-start ranks and stable internal matches" expected)
            }

            test "checks suffix word boundaries without skipping middle matches" {
                let texts =
                    [|
                        "digit"
                        "digit xgit"
                        "digit gix"
                        "digit GIT"
                        "digit git"
                        "digit git gix"
                        "digit git xgit"
                        "digit _git"
                        "digit égit"
                    |]

                for sensitive in [ false; true ] do
                    let expected =
                        if sensitive then
                            [|
                                texts[4]
                                texts[5]
                                texts[6]
                                texts[0]
                                texts[1]
                                texts[2]
                                texts[3]
                                texts[7]
                                texts[8]
                            |]
                        else
                            [|
                                texts[3]
                                texts[4]
                                texts[5]
                                texts[6]
                                texts[0]
                                texts[1]
                                texts[2]
                                texts[7]
                                texts[8]
                            |]

                    withCache sensitive texts (fun cache ->
                        cache
                        |> suggestions "git"
                        |> Array.map fst
                        |> Expect.equal "should require a full suffix match and retain the fallback search" expected)
            }

            test "preserves ordinal casing for Unicode tails and ASCII lookalikes" {
                for sensitive in [ false; true ] do
                    let comparison =
                        if sensitive then
                            StringComparison.Ordinal
                        else
                            StringComparison.OrdinalIgnoreCase

                    for query in [| "snp"; "kit"; "item"; "gÉ"; "é" |] do
                        let tails =
                            [| query; query.ToUpperInvariant(); "ſnp"; "Kit"; "ıtem"; "İtem"; "gÈ"; "Gé" |]

                        let texts = tails |> Array.map (fun tail -> $"x{query} x{query} {tail}")

                        let matches, internalMatches =
                            Array.zip tails texts
                            |> Array.partition (fun (tail, _) -> tail.StartsWith(query, comparison))

                        let expected = Array.append matches internalMatches |> Array.map snd

                        withCache sensitive texts (fun cache ->
                            cache
                            |> suggestions query
                            |> Array.map fst
                            |> Expect.equal "should retain the runtime ordinal comparison rules" expected)
            }

            test "preserves ranks for ASCII and Unicode query initials" {
                for sensitive in [ false; true ] do
                    for query in [| "git"; "GIT"; "-git"; "a-a"; "é"; "éGIT"; String.replicate 16 "g" + "it" |] do
                        let texts =
                            [|
                                "x" + query
                                "x" + query + " " + query
                                query + " tail"
                                query
                                "x" + query + "-" + query
                            |]

                        withCache sensitive texts (fun cache ->
                            let expected = [| texts[3]; texts[2]; texts[1]; texts[4]; texts[0] |]

                            cache
                            |> suggestions query
                            |> Array.map fst
                            |> Expect.equal "should preserve the best occurrence and stable ranks" expected

                            cache.getCompletionTexts $":git {query}"
                            |> Expect.equal "should rank completions by the best occurrence" expected)
            }
        ]

[<Tests>]
let tests_Dispose =
    testList
        "Nullable.dispose"
        [

            test "when value is null" {
                // NOTE: for coverage.
                null |> Nullable.dispose
            }

        ]

[<Tests>]
let tests_Disposal =
    // NOTE: for coverage.
    testList
        "Disposal"
        [

            test "when not disposed" {
                let flag = Suggestion.Disposal.Flag()
                let mutable called = false
                flag.IfDisposed(fun () -> failtest "should not call the function disposed handler")
                flag.IfNotDisposed(fun () -> called <- true)
                Expect.equal "should call the function not disposed handler" called true
            }

            test "when disposed" {
                let flag = Suggestion.Disposal.Flag()
                let mutable called = false
                flag.TryMarkDisposed() |> ignore
                flag.IfDisposed(fun () -> called <- true)
                flag.IfNotDisposed(fun () -> failtest "should not call the function not disposed handler")
                Expect.equal "should call the function disposed handler" called true
            }

        ]

[<Tests>]
let tests_parseSnippets =
    let expectValid =
        function
        | Config.ConfigState.Valid entry -> entry
        | _ -> failtest "Expected ConfigState.Valid but got a different state"

    let expectInvalid =
        function
        | Config.ConfigState.Invalid entry -> entry
        | _ -> failtest "Expected ConfigState.Invalid but got a different state"

    let expectInvalidTooltip (expectedTooltip: string) state =
        let actualTooltip = state |> expectInvalid |> _.Tooltip

        actualTooltip.Contains(expectedTooltip)
        |> Expect.isTrue $"should include the diagnostic detail '{expectedTooltip}'"

    testList
        "parseSnippets"
        [

            test "when JSON is empty string" {
                ""
                |> Config.parseSnippets
                |> _.IsEmpty
                |> Expect.equal "should return ConfigState.Empty" true
            }

            test "when JSON is null" {
                "null"
                |> Config.parseSnippets
                |> expectInvalid
                |> Expect.equal
                    "should return ConfigState.Invalid"
                    {
                        SnippetEntry.Snippet = "'.snippet-predictor.json is null or invalid format.'"
                        SnippetEntry.Tooltip = ""
                        SnippetEntry.Group = null
                        SnippetEntry.PredictionContexts = PredictionContexts.Command
                    }
            }

            test "when JSON is empty" {
                "{}"
                |> Config.parseSnippets
                |> expectValid
                |> Expect.equal
                    "should return ConfigState.Valid"
                    {
                        SearchCaseSensitive = false
                        PredictOnlyWithIdentifier = false
                        SnippetConfig.Snippets = null
                    }
            }

            test "when JSON is broken" {
                "{"
                |> Config.parseSnippets
                |> expectInvalid
                |> Expect.equal
                    "should return ConfigState.Invalid"
                    {
                        SnippetEntry.Snippet = "'An error occurred while parsing .snippet-predictor.json'"
                        SnippetEntry.Tooltip =
                            "Expected depth to be zero at the end of the JSON payload. There is an open JSON object or array that should be closed. Path: $ | LineNumber: 0 | BytePositionInLine: 1."
                        SnippetEntry.Group = null
                        SnippetEntry.PredictionContexts = PredictionContexts.Command
                    }

            }

            test "when JSON has null snippets" {
                """{"snippets":null}"""
                |> Config.parseSnippets
                |> expectValid
                |> Expect.equal
                    "should return ConfigState.Valid"
                    {
                        SearchCaseSensitive = false
                        PredictOnlyWithIdentifier = false
                        SnippetConfig.Snippets = null
                    }
            }

            test "when JSON snippet is missing" {
                """{"snippets":[{"snippet":"valid"},{}]}"""
                |> Config.parseSnippets
                |> expectInvalidTooltip "Snippet is required and cannot be empty or whitespace."
            }

            test "when JSON snippet is null" {
                """{"snippets":[{"snippet":"valid"},{"snippet":null}]}"""
                |> Config.parseSnippets
                |> expectInvalidTooltip "Snippet is required and cannot be empty or whitespace."
            }

            test "when JSON snippet entry is null" {
                """{"snippets":[{"snippet":"valid"},null]}"""
                |> Config.parseSnippets
                |> expectInvalidTooltip "Snippet entry cannot be null."
            }

            test "when JSON has empty snippets" {
                """{"snippets":[]}"""
                |> Config.parseSnippets
                |> expectValid
                |> Expect.equal
                    "should return ConfigState.Valid"
                    {
                        SearchCaseSensitive = false
                        PredictOnlyWithIdentifier = false
                        SnippetConfig.Snippets = [||]
                    }
            }

            test "when JSON tooltip is missing or null" {
                """{"snippets":[{"snippet":"without tooltip"},{"snippet":"null tooltip","tooltip":null}]}"""
                |> Config.parseSnippets
                |> expectValid
                |> Expect.equal
                    "should normalize missing and null tooltips"
                    {
                        SearchCaseSensitive = false
                        PredictOnlyWithIdentifier = false
                        Snippets =
                            [|
                                {
                                    SnippetEntry.Snippet = "without tooltip"
                                    SnippetEntry.Tooltip = ""
                                    SnippetEntry.Group = null
                                    SnippetEntry.PredictionContexts = PredictionContexts.Command
                                }
                                {
                                    SnippetEntry.Snippet = "null tooltip"
                                    SnippetEntry.Tooltip = ""
                                    SnippetEntry.Group = null
                                    SnippetEntry.PredictionContexts = PredictionContexts.Command
                                }
                            |]
                    }
            }

            test "when JSON snippet is empty" {
                """{"snippets":[{"snippet":""}]}"""
                |> Config.parseSnippets
                |> expectInvalidTooltip "Snippet is required and cannot be empty or whitespace."
            }

            test "when JSON snippet is whitespace" {
                """{"snippets":[{"snippet":"   "}]}"""
                |> Config.parseSnippets
                |> expectInvalidTooltip "Snippet is required and cannot be empty or whitespace."
            }

            test "when JSON has snippets without group" {
                """{"snippets":[{"snippet": "echo 'example'", "tooltip": "example tooltip"}]}"""
                |> Config.parseSnippets
                |> expectValid
                |> Expect.equal
                    "should return ConfigState.Valid"
                    {
                        SearchCaseSensitive = false
                        PredictOnlyWithIdentifier = false
                        Snippets =
                            [|
                                {
                                    SnippetEntry.Snippet = "echo 'example'"
                                    SnippetEntry.Tooltip = "example tooltip"
                                    SnippetEntry.Group = null
                                    SnippetEntry.PredictionContexts = PredictionContexts.Command
                                }
                            |]
                    }
            }

            test "when JSON has snippets" {
                """{"snippets":[{"snippet": "echo 'example'", "tooltip": "example tooltip", "group": "group"}]}"""
                |> Config.parseSnippets
                |> expectValid
                |> Expect.equal
                    "should return ConfigState.Valid"
                    {
                        SearchCaseSensitive = false
                        PredictOnlyWithIdentifier = false
                        SnippetConfig.Snippets =
                            [|
                                {
                                    SnippetEntry.Snippet = "echo 'example'"
                                    SnippetEntry.Tooltip = "example tooltip"
                                    SnippetEntry.Group = [| "group" |]
                                    SnippetEntry.PredictionContexts = PredictionContexts.Command
                                }
                            |]
                    }
            }

            test "when JSON has snippets with trailing comma" {
                """{
    // comment
    "snippets":[
        {"snippet": "echo 'example'", "tooltip": "example tooltip"},
    ]
}"""
                |> Config.parseSnippets
                |> expectValid
                |> Expect.equal
                    "should return ConfigState.Valid"
                    {
                        SearchCaseSensitive = false
                        PredictOnlyWithIdentifier = false
                        SnippetConfig.Snippets =
                            [|
                                {
                                    SnippetEntry.Snippet = "echo 'example'"
                                    SnippetEntry.Tooltip = "example tooltip"
                                    SnippetEntry.Group = null
                                    SnippetEntry.PredictionContexts = PredictionContexts.Command
                                }
                            |]
                    }
            }

            test "when JSON has snippet that has null group" {
                """{"snippets":[{"snippet": "echo 'example'", "tooltip": "example tooltip", "group": null}]}"""
                |> Config.parseSnippets
                |> expectValid
                |> Expect.equal
                    "should return ConfigState.Valid"
                    {
                        SearchCaseSensitive = false
                        PredictOnlyWithIdentifier = false
                        SnippetConfig.Snippets =
                            [|
                                {
                                    SnippetEntry.Snippet = "echo 'example'"
                                    SnippetEntry.Tooltip = "example tooltip"
                                    SnippetEntry.Group = null
                                    SnippetEntry.PredictionContexts = PredictionContexts.Command
                                }
                            |]
                    }
            }

            test "when JSON has an empty group" {
                """{"snippets":[{"snippet": "echo 'example'", "tooltip": "example tooltip", "group": ""}]}"""
                |> Config.parseSnippets
                |> expectInvalidTooltip "Group ID must contain 1 to 12 ASCII letters or digits"
            }

            test "when JSON has snippet that has group with disallowed characters" {
                """{"snippets":[{"snippet": "echo 'example'", "tooltip": "example tooltip", "group": "group!"}]}"""
                |> Config.parseSnippets
                |> expectInvalid
                |> Expect.equal
                    "should return ConfigState.Invalid"
                    {
                        SnippetEntry.Snippet = "'An error occurred while parsing .snippet-predictor.json'"
                        SnippetEntry.Tooltip =
                            "Group ID must contain 1 to 12 ASCII letters or digits: group! Path: $.snippets[0]"
                        SnippetEntry.Group = null
                        SnippetEntry.PredictionContexts = PredictionContexts.Command
                    }
            }

            test "when JSON has search case sensitive set to true" {
                """{"searchCaseSensitive": true, "snippets":[{"snippet": "echo 'example'", "tooltip": "example tooltip", "group": null}]}"""
                |> Config.parseSnippets
                |> expectValid
                |> Expect.equal
                    "should return SearchCaseSensitive"
                    {
                        SearchCaseSensitive = true
                        PredictOnlyWithIdentifier = false
                        SnippetConfig.Snippets =
                            [|
                                {
                                    SnippetEntry.Snippet = "echo 'example'"
                                    SnippetEntry.Tooltip = "example tooltip"
                                    SnippetEntry.Group = null
                                    SnippetEntry.PredictionContexts = PredictionContexts.Command
                                }
                            |]
                    }
            }
            test "when JSON has search case sensitive set to null" {
                """{"searchCaseSensitive": null, "snippets":[{"snippet": "echo 'example'", "tooltip": "example tooltip", "group": null}]}"""
                |> Config.parseSnippets
                |> expectValid
                |> Expect.equal
                    "should return SearchCaseSensitive"
                    {
                        SearchCaseSensitive = false
                        PredictOnlyWithIdentifier = false
                        SnippetConfig.Snippets =
                            [|
                                {
                                    SnippetEntry.Snippet = "echo 'example'"
                                    SnippetEntry.Tooltip = "example tooltip"
                                    SnippetEntry.Group = null
                                    SnippetEntry.PredictionContexts = PredictionContexts.Command
                                }
                            |]
                    }
            }

        ]

module getSnippet =

    let PathSeparator = Path.DirectorySeparatorChar

    [<Tests>]
    let tests_getSnippetPathWith =
        testList
            "getSnippetPathWith"
            [

                test "when env var is set" {
                    Config.getSnippetPathWith (fun _ -> ".") (fun _ -> "")
                    |> Expect.equal
                        "should return the path based on env var."
                        (".", $".{PathSeparator}.snippet-predictor.json")
                }

                test "when env var path has surrounding whitespace" {
                    let snippetDirectory = " custom directory "

                    Config.getSnippetPathWith (fun _ -> snippetDirectory) (fun _ -> "")
                    |> Expect.equal
                        "should preserve nonblank paths"
                        (snippetDirectory, Path.Combine(snippetDirectory, ".snippet-predictor.json"))
                }

                test "when env var is null" {
                    let userProfile = "/Users/username"

                    Config.getSnippetPathWith (fun _ -> null) (fun _ -> userProfile)
                    |> Expect.equal
                        "should return the default path"
                        (userProfile, $"{userProfile}{PathSeparator}.snippet-predictor.json")
                }

                test "when env var is empty" {
                    let userProfile = "/Users/username"

                    Config.getSnippetPathWith (fun _ -> "") (fun _ -> userProfile)
                    |> Expect.equal
                        "should return the default path"
                        (userProfile, $"{userProfile}{PathSeparator}.snippet-predictor.json")
                }

                test "when env var is whitespace" {
                    let userProfile = "/Users/username"

                    Config.getSnippetPathWith (fun _ -> " \t\r\n") (fun _ -> userProfile)
                    |> Expect.equal
                        "should return the default path"
                        (userProfile, $"{userProfile}{PathSeparator}.snippet-predictor.json")
                }

            ]

module getPredictiveSuggestions =
    open System.Management.Automation.Subsystem.Prediction

    [<Tests>]
    let tests_getPredictiveSuggestions =
        let cache = new Suggestion.Cache()
        cache.load (fun () -> testAssetDirectory, testAssetPath ".snippet-predictor-valid.json")
        let completionCache = new Suggestion.Cache()
        completionCache.load (fun () -> testAssetDirectory, testAssetPath ".snippet-predictor-completion.json")

        let expected1 =
            {
                SnippetEntry.Snippet = "echo 'example'"
                SnippetEntry.Tooltip = "example  tooltip"
                SnippetEntry.Group = [| "group" |]
                SnippetEntry.PredictionContexts = PredictionContexts.Command
            }

        let expected2 =
            {
                SnippetEntry.Snippet = "touch sample.txt"
                SnippetEntry.Tooltip = "new file"
                SnippetEntry.Group = null
                SnippetEntry.PredictionContexts = PredictionContexts.Command
            }

        let entryToSuggestion snippet =
            let tooltip =
                match snippet.Group with
                | null -> snippet.Tooltip
                | groups ->
                    let groupLabel = String.Join(",", groups)
                    $"[{groupLabel}]{snippet.Tooltip}"

            PredictiveSuggestion(snippet.Snippet, tooltip)

        let asserter (expected: PredictiveSuggestion) (actual: PredictiveSuggestion) =
            actual.SuggestionText = expected.SuggestionText
            && actual.ToolTip = expected.ToolTip

        let assertSuggestion = entryToSuggestion >> asserter

        testList
            "getPredictiveSuggestions"
            [

                test "when snippet symbol is set and matched" {
                    let actual = cache.getPredictiveSuggestions ":snp      Echo    "
                    actual |> Expect.isNonEmpty "snippets"

                    actual
                    |> Expect.all
                        "should return the snippets filtered by the input removing snippet symbol."
                        (assertSuggestion expected1)
                }

                test "when snippet symbol is not set and matched" {
                    let actual = cache.getPredictiveSuggestions "    tou    "
                    actual |> Expect.isNonEmpty "snippets"

                    actual
                    |> Expect.all "should return the snippets filtered by the input." (assertSuggestion expected2)
                }

                test "when no snippets matched with :" {
                    cache.getPredictiveSuggestions ":    " |> Expect.isEmpty "should return empty."
                }

                test "when invalid config diagnostic is available" {
                    use tmpDir = new TempDirectory("SnippetPredictor.Test.")
                    let fileName = ".snippet-predictor.json"
                    let filePath = Path.Combine(tmpDir.Path, fileName)
                    File.WriteAllText(filePath, """{"snippets":[{}]}""")
                    use invalidCache = new Suggestion.Cache()

                    invalidCache.load (fun () -> tmpDir.Path, filePath)

                    System.Threading.SpinWait.SpinUntil(
                        (fun () -> invalidCache.getPredictiveSuggestions("An error").Count > 0),
                        TimeSpan.FromSeconds 2.0
                    )
                    |> Expect.isTrue "should load invalid config diagnostic"

                    let actual = invalidCache.getPredictiveSuggestions "An error"
                    actual |> Expect.hasLength "should return the diagnostic candidate" 1

                    let hasDiagnosticPath =
                        match actual[0].ToolTip with
                        | null -> false
                        | tooltip ->
                            tooltip.Contains("snippets[0]", System.StringComparison.OrdinalIgnoreCase)
                            && tooltip.Contains("Snippet is required and cannot be empty or whitespace.")

                    hasDiagnosticPath
                    |> Expect.isTrue "should show the invalid field in the diagnostic"
                }

                test "when a read error replaces the current cache with a diagnostic" {
                    use tmpDir = new TempDirectory("SnippetPredictor.Test.")
                    let filePath = Path.Combine(tmpDir.Path, Config.snippetFilesName)

                    File.WriteAllText(
                        filePath,
                        """{"Snippets":[{"Snippet":"Write-Host original","Tooltip":"original","Group":"original"}]}"""
                    )

                    use cache = new Suggestion.Cache()

                    let load () =
                        cache.load (fun () -> tmpDir.Path, filePath)

                    load ()

                    System.Threading.SpinWait.SpinUntil(
                        (fun () -> cache.getCompletionTexts (":") = [| ":snp"; ":original" |]),
                        TimeSpan.FromSeconds 2.0
                    )
                    |> Expect.isTrue "should load the original snippet"

                    File.Delete(filePath)
                    Directory.CreateDirectory(filePath) |> ignore
                    load ()

                    System.Threading.SpinWait.SpinUntil(
                        (fun () -> cache.getPredictiveSuggestions("An error").Count > 0),
                        TimeSpan.FromSeconds 2.0
                    )
                    |> Expect.isTrue "should surface the read error diagnostic"

                    cache.getCompletionTexts (":")
                    |> Expect.equal "should replace the previous group with the diagnostic" [| ":snp" |]
                }

                test "when no snippets matched" {
                    cache.getPredictiveSuggestions "    exo    "
                    |> Expect.isEmpty "should return empty."
                }

                test "when input is whitespace" {
                    cache.getPredictiveSuggestions "    " |> Expect.isEmpty "should return empty."
                }

                test "when tooltip symbol is set and matched" {
                    let actual = cache.getPredictiveSuggestions ":tip    Example  tooltip    "
                    actual |> Expect.isNonEmpty "snippets"

                    actual
                    |> Expect.all
                        "should return the snippets filtered by the input removing tooltip symbol."
                        (assertSuggestion expected1)
                }

                test "when tooltip symbol is not set and not matched" {
                    cache.getPredictiveSuggestions "    example  tooltip    "
                    |> Expect.isEmpty "should return empty."
                }

                test "when group symbol is set and matched" {
                    let actual = cache.getPredictiveSuggestions ":group     "
                    actual |> Expect.isNonEmpty "snippets"

                    actual
                    |> Expect.all
                        "should return the snippets filtered by the input removing group symbol."
                        (assertSuggestion expected1)
                }

                test "when group symbol is set and matched case insensitive" {
                    let actual = cache.getPredictiveSuggestions ":group  Echo   "
                    actual |> Expect.isNonEmpty "snippets"

                    actual
                    |> Expect.all
                        "should return the snippets filtered by the input removing group symbol."
                        (assertSuggestion expected1)
                }

                test "when no group symbol is set and not matched" {
                    cache.getPredictiveSuggestions "    group    "
                    |> Expect.isEmpty "should return empty."
                }

                test "when group symbol is set and invalid" {
                    cache.getPredictiveSuggestions ":grp     "
                    |> Expect.isEmpty "should return empty."
                }

                let expectedGroups =
                    [
                        PredictiveSuggestion(":group", "")
                        PredictiveSuggestion("Write-Host gr", "[gr]example 2")
                    ]

                test "when group symbol is set and partially matched" {
                    cache.getPredictiveSuggestions "   :gr"
                    |> Seq.iteri (fun index actual ->
                        actual
                        |> asserter expectedGroups[index]
                        |> Expect.isTrue "should return group and matched snippets")
                }

                test "when group identifiers are partially matched, return them in ordinal order" {
                    completionCache.getPredictiveSuggestions ":g"
                    |> Seq.map _.SuggestionText
                    |> Seq.toArray
                    |> Expect.equal "should return matching group identifiers in ordinal order" [| ":gr"; ":group" |]
                }

                test "when a separator follows a partially matched group symbol" {
                    let actual = cache.getPredictiveSuggestions "   :gr     "
                    actual |> Expect.hasLength "should exclude matching group identifiers" 1

                    actual[0]
                    |> asserter expectedGroups[1]
                    |> Expect.isTrue "should return only snippets in the exact group"
                }

                test "when group symbol is set and start non-whitespace and partially matched" {
                    cache.getPredictiveSuggestions "  x :gr     "
                    |> Expect.isEmpty "should return empty."
                }

            ]

    [<Tests>]
    let tests_getCompletionTexts =
        let cache = new Suggestion.Cache()
        cache.load (fun () -> testAssetDirectory, testAssetPath ".snippet-predictor-valid.json")
        let completionCache = new Suggestion.Cache()

        completionCache.load (fun () -> testAssetDirectory, testAssetPath ".snippet-predictor-completion.json")

        testList
            "getCompletionTexts"
            [

                test "when snippet symbol is set and matched" {
                    cache.getCompletionTexts "    :snp      Echo    "
                    |> Expect.equal "should return matching snippet text" [| "echo 'example'" |]
                }

                test "when snippet symbol is set without search input" {
                    cache.getCompletionTexts ":snp"
                    |> Expect.equal
                        "should return all snippet texts"
                        [| "echo 'example'"; "touch sample.txt"; "Write-Host gr" |]
                }

                test "when snippet symbol is set and not matched" {
                    cache.getCompletionTexts ":snp missing" |> Expect.isEmpty "should return empty"
                }

                test "when snippet symbol is not set" {
                    cache.getCompletionTexts "Echo" |> Expect.isEmpty "should return empty"
                }

                test "when tooltip symbol is set" {
                    cache.getCompletionTexts ":tip example" |> Expect.isEmpty "should return empty"
                }

                test "when group symbol is set and matched" {
                    cache.getCompletionTexts ":group Echo"
                    |> Expect.equal "should return matching group snippet text" [| "echo 'example'" |]
                }

                test "when group symbol is set and not matched" {
                    cache.getCompletionTexts ":group missing"
                    |> Expect.isEmpty "should return empty"
                }

                test "when identifier is empty" {
                    completionCache.getCompletionTexts ":"
                    |> Expect.equal
                        "should return snippet and sorted group identifiers"
                        [| ":snp"; ":Group"; ":gr"; ":group" |]
                }

                test "when identifier has leading whitespace" {
                    completionCache.getCompletionTexts "    :g"
                    |> Expect.equal "should return matching group identifiers" [| ":gr"; ":group" |]
                }

                test "when identifier is partially matched" {
                    completionCache.getCompletionTexts ":gro"
                    |> Expect.equal "should return the matching group identifier" [| ":group" |]
                }

                test "when snippet identifier is partially matched" {
                    completionCache.getCompletionTexts ":sn"
                    |> Expect.equal "should return the snippet identifier" [| ":snp" |]
                }

                test "when identifier differs by case" {
                    completionCache.getCompletionTexts ":G"
                    |> Expect.equal "should match identifiers by ordinal comparison" [| ":Group" |]

                    completionCache.getCompletionTexts ":SN"
                    |> Expect.isEmpty "should distinguish identifier case"
                }

                test "when reserved identifiers are partially matched" {
                    completionCache.getCompletionTexts ":s"
                    |> Expect.equal "should not duplicate the reserved snippet identifier" [| ":snp" |]

                    completionCache.getCompletionTexts ":t"
                    |> Expect.isEmpty "should exclude the tooltip identifier"
                }

                test "when reserved identifiers are predicted" {
                    completionCache.getPredictiveSuggestions ":s"
                    |> Seq.map _.SuggestionText
                    |> Seq.toArray
                    |> Expect.equal "should not duplicate the reserved snippet identifier" [| ":snp" |]

                    completionCache.getPredictiveSuggestions ":t"
                    |> Seq.map _.SuggestionText
                    |> Seq.toArray
                    |> Expect.equal "should not duplicate the reserved tooltip identifier" [| ":tip" |]
                }

                test "when exact group is also another group prefix" {
                    completionCache.getCompletionTexts ":gr"
                    |> Expect.equal "should prefer exact group completion" [| "Write-Output gr" |]
                }

                test "when exact group differs by case" {
                    completionCache.getCompletionTexts ":Group"
                    |> Expect.equal "should return the exact case-sensitive group" [| "Write-Output Group" |]
                }

                test "when group snippet search differs by case" {
                    completionCache.getCompletionTexts ":group GROUP"
                    |> Expect.equal "should use snippet search case sensitivity" [| "Write-Output group" |]
                }

                test "when identifier has a non-whitespace prefix" {
                    completionCache.getCompletionTexts "x    :"
                    |> Expect.isEmpty "should exclude a non-whitespace prefix"

                    completionCache.getCompletionTexts "Get-Item :"
                    |> Expect.isEmpty "should exclude ordinary command input"
                }

                test "when partial identifier has trailing whitespace" {
                    completionCache.getCompletionTexts ":gro "
                    |> Expect.isEmpty "should not complete an unregistered group"
                }

            ]

    [<Tests>]
    let tests_getExactIdentifierSnippetTexts =
        let cache = new Suggestion.Cache()
        cache.load (fun () -> testAssetDirectory, testAssetPath ".snippet-predictor-valid.json")
        let completionCache = new Suggestion.Cache()

        completionCache.load (fun () -> testAssetDirectory, testAssetPath ".snippet-predictor-completion.json")
        let invalidCache = new Suggestion.Cache()
        invalidCache.load (fun () -> testAssetDirectory, testAssetPath ".snippet-predictor-invalid.json")

        testList
            "getExactIdentifierSnippetTexts"
            [

                test "when snippet identifier is exact" {
                    cache.getExactIdentifierSnippetTexts "    :snp"
                    |> Expect.equal
                        "should return all snippet texts"
                        [| "echo 'example'"; "touch sample.txt"; "Write-Host gr" |]
                }

                test "when group identifier is exact" {
                    cache.getExactIdentifierSnippetTexts ":group"
                    |> Expect.equal "should return snippets in the exact group" [| "echo 'example'" |]
                }

                test "when exact group is also another group prefix" {
                    completionCache.getExactIdentifierSnippetTexts ":gr"
                    |> Expect.equal "should return snippets in the exact group" [| "Write-Output gr" |]
                }

                test "when identifier is partial" {
                    completionCache.getExactIdentifierSnippetTexts ":gro"
                    |> Expect.isEmpty "should exclude a partial identifier"
                }

                test "when tooltip identifier is exact" {
                    completionCache.getExactIdentifierSnippetTexts ":tip"
                    |> Expect.isEmpty "should exclude the tooltip identifier"
                }

                test "when identifier has a separator" {
                    cache.getExactIdentifierSnippetTexts ":group "
                    |> Expect.isEmpty "should exclude an identifier with a separator"
                }

                test "when identifier has search input" {
                    cache.getExactIdentifierSnippetTexts ":group Echo"
                    |> Expect.isEmpty "should exclude an identifier with search input"
                }

                test "when identifier has a non-whitespace prefix" {
                    cache.getExactIdentifierSnippetTexts "x :group"
                    |> Expect.isEmpty "should exclude a non-whitespace prefix"
                }

                test "when group identifier is unknown" {
                    cache.getExactIdentifierSnippetTexts ":unknown"
                    |> Expect.isEmpty "should exclude an unknown group"
                }

                test "when configuration is invalid" {
                    invalidCache.getExactIdentifierSnippetTexts ":snp"
                    |> Expect.isEmpty "should exclude the configuration error suggestion"
                }

            ]

    [<Tests>]
    let tests_isUnknownGroupIdentifier =
        let cache = new Suggestion.Cache()
        cache.load (fun () -> testAssetDirectory, testAssetPath ".snippet-predictor-valid.json")
        let invalidCache = new Suggestion.Cache()
        invalidCache.load (fun () -> testAssetDirectory, testAssetPath ".snippet-predictor-invalid.json")

        testList
            "isUnknownGroupIdentifier"
            [

                test "when group identifier is known" {
                    cache.isUnknownGroupIdentifier ":group"
                    |> Expect.isFalse "should recognize a configured group identifier"
                }

                test "when snippet identifier is known" {
                    cache.isUnknownGroupIdentifier "    :snp"
                    |> Expect.isFalse "should recognize the snippet identifier"
                }

                test "when tooltip identifier is known" {
                    cache.isUnknownGroupIdentifier ":tip"
                    |> Expect.isFalse "should preserve tooltip fallback behavior"

                    cache.isUnknownGroupIdentifier ":t"
                    |> Expect.isFalse "should preserve partial tooltip fallback behavior"
                }

                test "when identifier is empty" {
                    cache.isUnknownGroupIdentifier ":"
                    |> Expect.isFalse "should preserve empty identifier fallback behavior"
                }

                test "when identifier is a known prefix" {
                    cache.isUnknownGroupIdentifier ":sn"
                    |> Expect.isFalse "should preserve partial identifier completion"
                }

                test "when group identifier is unknown" {
                    cache.isUnknownGroupIdentifier ":unknown"
                    |> Expect.isTrue "should recognize an unknown group identifier"

                    cache.isUnknownGroupIdentifier "    :unknown"
                    |> Expect.isTrue "should allow leading whitespace before an unknown identifier"
                }

                test "when identifier has a search input" {
                    cache.isUnknownGroupIdentifier ":unknown text"
                    |> Expect.isFalse "should exclude group-scoped input"
                }

                test "when identifier has a non-whitespace prefix" {
                    cache.isUnknownGroupIdentifier "x :unknown"
                    |> Expect.isFalse "should exclude a non-whitespace prefix"
                }

                test "when configuration is invalid" {
                    invalidCache.isUnknownGroupIdentifier ":unknown"
                    |> Expect.isFalse "should preserve fallback for invalid configuration"
                }

            ]

    [<Tests>]
    let tests_Dispose =
        let cache = new Suggestion.Cache()

        testList
            "Cache.Dispose"
            [

                test "OnRefresh default is callable" {
                    // NOTE: for coverage. (Cache.OnRefresh has a default implementation.)
                    cache.OnRefresh("dummy")
                }

                test "when watcher is stopped" {
                    // NOTE: for coverage.
                    (cache :> IDisposable).Dispose()
                }

            ]

module CacheDisposeBehavior =

    let waitUntilFileUnlocked (timeoutMs: int) (pollMs: int) (filePath: string) =
        waitUntil timeoutMs pollMs (fun () ->
            try
                use _ = File.Open(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)

                true
            with :? IOException ->
                false)

    type CacheForTest(createWatcher: string * string -> FileSystemWatcher, onRefresh: string -> unit) =
        inherit Suggestion.Cache()

        override _.CreateWatcher(directory: string, filter: string) = createWatcher (directory, filter)

        override _.OnRefresh(path: string) = onRefresh path

    type TestWatcher(directory: string, filter: string) =
        inherit FileSystemWatcher(directory, filter)

        // NOTE: For this behavior test we need to be able to raise events after Cache.Dispose() without relying on OS timing. Avoid tearing down native resources here.
        override __.Dispose(_: bool) = __.EnableRaisingEvents <- false

        member __.ReleaseHandles() = base.Dispose(true)

        member __.TriggerChanged(directory: string, name: string) =
            __.OnChanged(new FileSystemEventArgs(WatcherChangeTypes.Changed, directory, name))

        member __.TriggerError(ex: exn) = __.OnError(new ErrorEventArgs(ex))

    [<Tests>]
    let tests_DisposeStopsHandlingEvents =
        testList
            "Cache.Dispose behavior"
            [
                test "Changed after Dispose does nothing" {
                    use tmpDir = new TempDirectory("SnippetPredictor.Test.")
                    let fileName = ".snippet-predictor.json"
                    let filePath = Path.Combine(tmpDir.Path, fileName)

                    File.WriteAllText(
                        filePath,
                        """{"Snippets":[{"Snippet":"Write-Host cache dispose marker","Tooltip":"marker","Group":"test"}]}"""
                    )

                    let mutable watcherCreatedCount = 0
                    let mutable refreshCalls = 0
                    let mutable watcher: TestWatcher option = None

                    let cache =
                        new CacheForTest(
                            (fun _ ->
                                watcherCreatedCount <- watcherCreatedCount + 1
                                let w = new TestWatcher(tmpDir.Path, fileName)
                                watcher <- Some w
                                w),
                            (fun _ -> refreshCalls <- refreshCalls + 1)
                        )

                    cache.load (fun () -> tmpDir.Path, filePath)

                    (fun () ->
                        cache.getCompletionTexts ":snp"
                        |> Array.contains "Write-Host cache dispose marker")
                    |> expectEventually "initial refresh should load the snippet"

                    (cache :> IDisposable).Dispose()

                    let w = watcher |> Expect.wantSome "watcher should be created"

                    try
                        w.TriggerChanged(tmpDir.Path, fileName)
                    finally
                        w.ReleaseHandles()

                    refreshCalls |> Expect.equal "should not refresh after Dispose" 0

                    watcherCreatedCount |> Expect.equal "should not create watcher again" 1
                }

                test "Error after Dispose does not restart watcher" {
                    use tmpDir = new TempDirectory("SnippetPredictor.Test.")
                    let fileName = ".snippet-predictor.json"
                    let filePath = Path.Combine(tmpDir.Path, fileName)

                    File.WriteAllText(
                        filePath,
                        """{"Snippets":[{"Snippet":"Write-Host cache dispose marker","Tooltip":"marker","Group":"test"}]}"""
                    )

                    let mutable watcherCreatedCount = 0
                    let mutable watcher: TestWatcher option = None

                    let cache =
                        new CacheForTest(
                            (fun _ ->
                                watcherCreatedCount <- watcherCreatedCount + 1
                                let w = new TestWatcher(tmpDir.Path, fileName)
                                watcher <- Some w
                                w),
                            ignore
                        )

                    cache.load (fun () -> tmpDir.Path, filePath)

                    (fun () ->
                        cache.getCompletionTexts ":snp"
                        |> Array.contains "Write-Host cache dispose marker")
                    |> expectEventually "initial refresh should load the snippet"

                    (cache :> IDisposable).Dispose()

                    let w = watcher |> Expect.wantSome "watcher should be created"

                    try
                        w.TriggerError(InvalidOperationException("boom"))
                    finally
                        w.ReleaseHandles()

                    watcherCreatedCount |> Expect.equal "should not restart watcher after Dispose" 1
                }
            ]

    [<Tests>]
    let tests_ErrorBackoff =
        testList
            "Cache watcher restart backoff"
            [

                test "Error restarts watcher after backoff (not immediately)" {
                    use tmpDir = new TempDirectory("SnippetPredictor.Test.")
                    let fileName = ".snippet-predictor.json"
                    let filePath = Path.Combine(tmpDir.Path, fileName)
                    File.WriteAllText(filePath, """{"Snippets": []}""")

                    let mutable watcherCreatedCount = 0
                    let mutable watchers: TestWatcher list = []

                    let cache =
                        new CacheForTest(
                            (fun _ ->
                                watcherCreatedCount <- watcherCreatedCount + 1
                                let w = new TestWatcher(tmpDir.Path, fileName)
                                watchers <- w :: watchers
                                w),
                            ignore
                        )

                    try
                        cache.load (fun () -> tmpDir.Path, filePath)

                        watcherCreatedCount |> Expect.equal "should create initial watcher" 1
                        let w = watchers |> List.tryHead |> Expect.wantSome "watcher should be created"

                        let sw = Stopwatch.StartNew()
                        w.TriggerError(InvalidOperationException("boom"))

                        // Should not restart immediately.
                        System.Threading.Thread.Sleep 50
                        watcherCreatedCount |> Expect.equal "should not restart watcher immediately" 1

                        // Should restart after the fixed backoff.
                        waitUntil 2000 20 (fun () -> watcherCreatedCount = 2)
                        |> Expect.isTrue "should restart watcher after backoff"

                        (sw.ElapsedMilliseconds >= 150L)
                        |> Expect.isTrue "restart should be delayed (backoff)"
                    finally
                        (cache :> IDisposable).Dispose()

                        // Cleanup: release native handles for all watchers.
                        for w in watchers do
                            w.ReleaseHandles()

                        waitUntilFileUnlocked 2000 20 filePath
                        |> Expect.isTrue "temp snippet file should be unlocked after Dispose"
                }

            ]

    [<Tests>]
    let tests_ChangedIsDebounced =
        let testWithRelease (w: TestWatcher) (cache: Suggestion.Cache) (filePath: string) (test: unit -> unit) =
            try
                test ()
            finally
                w.ReleaseHandles()
                (cache :> IDisposable).Dispose()

                waitUntilFileUnlocked 2000 20 filePath
                |> Expect.isTrue "temp snippet file should be unlocked after Cache.Dispose"

        let testTriggerAndRelease
            (w: TestWatcher)
            (cache: Suggestion.Cache)
            (predicate: unit -> bool)
            (tmpDirPath: string)
            (fileName: string)
            (filePath: string)
            =
            testWithRelease w cache filePath (fun () ->
                w.TriggerChanged(tmpDirPath, fileName)

                waitUntil 2000 20 predicate
                |> Expect.isTrue "should reach OnRefresh even if it throws")

        testList
            "Cache debounced refresh"
            [

                test "Changed is debounced" {
                    use tmpDir = new TempDirectory("SnippetPredictor.Test.")
                    let fileName = ".snippet-predictor.json"
                    let filePath = Path.Combine(tmpDir.Path, fileName)
                    File.WriteAllText(filePath, """{"Snippets": []}""")

                    let mutable refreshCalls = 0
                    let mutable watcher: TestWatcher option = None

                    let cache =
                        new CacheForTest(
                            (fun _ ->
                                let w = new TestWatcher(tmpDir.Path, fileName)
                                watcher <- Some w
                                w),
                            (fun _ -> refreshCalls <- refreshCalls + 1)
                        )

                    cache.load (fun () -> tmpDir.Path, filePath)

                    refreshCalls <- 0

                    let w = watcher |> Expect.wantSome "watcher should be created"

                    testWithRelease w cache filePath (fun () ->
                        for _ in 1..10 do
                            w.TriggerChanged(tmpDir.Path, fileName)

                        waitUntil 2000 20 (fun () -> refreshCalls = 1)
                        |> Expect.isTrue "should refresh exactly once after debounced Changed burst"

                        System.Threading.Thread.Sleep 400
                        refreshCalls |> Expect.equal "should still be one refresh" 1)

                }

                test "Changed refreshes the suggestion snapshot" {
                    use tmpDir = new TempDirectory("SnippetPredictor.Test.")
                    let fileName = ".snippet-predictor.json"
                    let filePath = Path.Combine(tmpDir.Path, fileName)

                    File.WriteAllText(
                        filePath,
                        """{"SearchCaseSensitive":true,"Snippets":[{"Snippet":"Write-Host OLD","Tooltip":"old","Group":"old"}]}"""
                    )

                    let mutable watcher: TestWatcher option = None

                    let cache =
                        new CacheForTest(
                            (fun _ ->
                                let w = new TestWatcher(tmpDir.Path, fileName)
                                watcher <- Some w
                                w),
                            ignore
                        )

                    cache.load (fun () -> tmpDir.Path, filePath)

                    waitUntil 2000 20 (fun () -> cache.getCompletionTexts ":" = [| ":snp"; ":old" |])
                    |> Expect.isTrue "should load initial completion identifiers"

                    cache.getCompletionTexts ":old write-host"
                    |> Expect.isEmpty "should apply the initial case-sensitive search setting"

                    cache.getCompletionTexts ":old Write-Host"
                    |> Expect.equal "should match the initial case-sensitive text" [| "Write-Host OLD" |]

                    let w = watcher |> Expect.wantSome "watcher should be created"

                    testWithRelease w cache filePath (fun () ->
                        File.WriteAllText(
                            filePath,
                            """{"SearchCaseSensitive":false,"Snippets":[{"Snippet":"Write-Host new","Tooltip":"new","Group":"new"}]}"""
                        )

                        w.TriggerChanged(tmpDir.Path, fileName)

                        waitUntil 2000 20 (fun () ->
                            cache.getCompletionTexts ":" = [| ":snp"; ":new" |]
                            && (cache.getCompletionTexts ":old").Length = 0
                            && cache.getCompletionTexts ":new write-host" = [| "Write-Host new" |])
                        |> Expect.isTrue "should refresh cache data and search settings together"

                        cache.getExactIdentifierSnippetTexts ":new"
                        |> Expect.equal "should read snippets from the published snapshot" [| "Write-Host new" |]

                        cache.isUnknownGroupIdentifier ":new"
                        |> Expect.isFalse "should recognize the group from the published snapshot"

                        cache.isUnknownGroupIdentifier ":old"
                        |> Expect.isTrue "should no longer recognize the previous group"

                        cache.getPredictiveSuggestions ":new write-host"
                        |> Seq.map _.SuggestionText
                        |> Seq.toArray
                        |> Expect.equal "should use the new group's snippets and search setting" [| "Write-Host new" |])
                }

                test "Changed publishes an empty snapshot when configuration is missing" {
                    use tmpDir = new TempDirectory("SnippetPredictor.Test.")
                    let fileName = ".snippet-predictor.json"
                    let filePath = Path.Combine(tmpDir.Path, fileName)

                    File.WriteAllText(
                        filePath,
                        """{"Snippets":[{"Snippet":"Write-Host old","Tooltip":"old","Group":"old"}]}"""
                    )

                    let mutable watcher: TestWatcher option = None

                    let cache =
                        new CacheForTest(
                            (fun _ ->
                                let w = new TestWatcher(tmpDir.Path, fileName)
                                watcher <- Some w
                                w),
                            ignore
                        )

                    try
                        cache.load (fun () -> tmpDir.Path, filePath)

                        let w = watcher |> Expect.wantSome "watcher should be created"

                        waitUntil 2000 20 (fun () -> cache.getCompletionTexts ":" = [| ":snp"; ":old" |])
                        |> Expect.isTrue "should load the initial snapshot"

                        File.Delete(filePath)
                        w.TriggerChanged(tmpDir.Path, fileName)

                        waitUntil 2000 20 (fun () ->
                            cache.getCompletionTexts ":" = [| ":snp" |]
                            && (cache.getCompletionTexts ":old" |> Array.isEmpty)
                            && cache.getPredictiveSuggestions("Write-Host old").Count = 0)
                        |> Expect.isTrue "should clear snippets and groups for a missing configuration"

                        cache.getExactIdentifierSnippetTexts ":snp"
                        |> Expect.isEmpty "should not accept snippets from the previous snapshot"
                    finally
                        watcher |> Option.iter (fun w -> w.ReleaseHandles())
                        (cache :> IDisposable).Dispose()
                }

                test "Changed restores valid snippets after a read error" {
                    use tmpDir = new TempDirectory("SnippetPredictor.Test.")
                    let fileName = ".snippet-predictor.json"
                    let filePath = Path.Combine(tmpDir.Path, fileName)

                    File.WriteAllText(
                        filePath,
                        """{"Snippets":[{"Snippet":"Write-Host original","Tooltip":"original","Group":"original"}]}"""
                    )

                    let mutable watcher: TestWatcher option = None

                    let cache =
                        new CacheForTest(
                            (fun _ ->
                                let w = new TestWatcher(tmpDir.Path, fileName)
                                watcher <- Some w
                                w),
                            ignore
                        )

                    cache.load (fun () -> tmpDir.Path, filePath)
                    let w = watcher |> Expect.wantSome "watcher should be created"

                    testWithRelease w cache filePath (fun () ->
                        waitUntil 2000 20 (fun () -> cache.getCompletionTexts ":" = [| ":snp"; ":original" |])
                        |> Expect.isTrue "should load the original snippet"

                        File.Delete(filePath)
                        Directory.CreateDirectory(filePath) |> ignore
                        w.TriggerChanged(tmpDir.Path, fileName)

                        waitUntil 2000 20 (fun () ->
                            cache.getCompletionTexts ":" = [| ":snp" |]
                            && cache.getPredictiveSuggestions("An error").Count > 0)
                        |> Expect.isTrue "should replace the original snippet with a read error diagnostic"

                        Directory.Delete(filePath)

                        File.WriteAllText(
                            filePath,
                            """{"Snippets":[{"Snippet":"Write-Host recovered","Tooltip":"recovered","Group":"recovered"}]}"""
                        )

                        w.TriggerChanged(tmpDir.Path, fileName)

                        waitUntil 2000 20 (fun () ->
                            cache.getCompletionTexts ":" = [| ":snp"; ":recovered" |]
                            && cache.getPredictiveSuggestions("Write-Host recovered").Count > 0)
                        |> Expect.isTrue "should restore snippets after the configuration is repaired"

                        cache.getPredictiveSuggestions "An error"
                        |> Expect.isEmpty "should remove the read error diagnostic after recovery")
                }

                test "Debounced callback swallows ObjectDisposedException" {
                    use tmpDir = new TempDirectory("SnippetPredictor.Test.")
                    let fileName = ".snippet-predictor.json"
                    let filePath = Path.Combine(tmpDir.Path, fileName)
                    File.WriteAllText(filePath, """{"Snippets": []}""")

                    let mutable called = false
                    let mutable watcher: TestWatcher option = None

                    let cache =
                        new CacheForTest(
                            (fun _ ->
                                let w = new TestWatcher(tmpDir.Path, fileName)
                                watcher <- Some w
                                w),
                            (fun _ ->
                                called <- true
                                raise (ObjectDisposedException("boom")))
                        )

                    cache.load (fun () -> tmpDir.Path, filePath)
                    let w = watcher |> Expect.wantSome "watcher should be created"
                    testTriggerAndRelease w cache (fun () -> called) tmpDir.Path fileName filePath
                }

                test "Debounced callback swallows OperationCanceledException" {
                    use tmpDir = new TempDirectory("SnippetPredictor.Test.")
                    let fileName = ".snippet-predictor.json"
                    let filePath = Path.Combine(tmpDir.Path, fileName)
                    File.WriteAllText(filePath, """{"Snippets": []}""")

                    let mutable called = false
                    let mutable watcher: TestWatcher option = None

                    let cache =
                        new CacheForTest(
                            (fun _ ->
                                let w = new TestWatcher(tmpDir.Path, fileName)
                                watcher <- Some w
                                w),
                            (fun _ ->
                                called <- true
                                raise (OperationCanceledException("boom")))
                        )

                    cache.load (fun () -> tmpDir.Path, filePath)
                    let w = watcher |> Expect.wantSome "watcher should be created"
                    testTriggerAndRelease w cache (fun () -> called) tmpDir.Path fileName filePath
                }

                test "Debounced callback swallows unexpected exceptions" {
                    use tmpDir = new TempDirectory("SnippetPredictor.Test.")
                    let fileName = ".snippet-predictor.json"
                    let filePath = Path.Combine(tmpDir.Path, fileName)
                    File.WriteAllText(filePath, """{"Snippets": []}""")

                    let mutable called = false
                    let mutable watcher: TestWatcher option = None

                    let cache =
                        new CacheForTest(
                            (fun _ ->
                                let w = new TestWatcher(tmpDir.Path, fileName)
                                watcher <- Some w
                                w),
                            (fun _ ->
                                called <- true
                                raise (InvalidOperationException("boom")))
                        )

                    cache.load (fun () -> tmpDir.Path, filePath)
                    let w = watcher |> Expect.wantSome "watcher should be created"
                    testTriggerAndRelease w cache (fun () -> called) tmpDir.Path fileName filePath
                }

            ]

[<Tests>]
let tests_loadSnippets =

    testList
        "loadSnippets"
        [

            test "when snippet file is not found" {
                Store.loadSnippets (fun () -> "./not-found.json")
                |> Expect.wantOk "should return Ok"
                |> Expect.isEmpty "should return Empty"
            }

            test "when snippet path is a directory" {
                use tmpDir = new TempDirectory("SnippetPredictor.Test.")

                Store.loadSnippets (fun () -> tmpDir.Path)
                |> Expect.wantError "should return Error"
                |> fun error ->
                    error.Contains("'An error occurred while reading .snippet-predictor.json'")
                    |> Expect.isTrue "should report a file read error"
            }

            test "when snippet file is invalid" {
                Store.loadSnippets (fun () -> testAssetPath ".snippet-predictor-invalid.json")
                |> Expect.wantError "should return Error"
                |> Expect.equal
                    "should return Error entry"
                    "'An error occurred while parsing .snippet-predictor.json': Expected depth to be zero at the end of the JSON payload. There is an open JSON object or array that should be closed. Path: $ | LineNumber: 1 | BytePositionInLine: 15."
            }

            test "when snippet file is valid and null" {
                Store.loadSnippets (fun () -> testAssetPath ".snippet-predictor-null.json")
                |> Expect.wantError "should return Error"
                |> Expect.equal "should return Error entry" "'.snippet-predictor.json is null or invalid format.'"
            }

            test "when snippet file is valid and snippets is null" {
                Store.loadSnippets (fun () -> testAssetPath ".snippet-predictor-snippet-null.json")
                |> Expect.wantOk "should return Ok"
                |> Expect.isEmpty "should return Empty"
            }

            test "when snippet file is valid" {
                let expected =
                    [|

                        {
                            SnippetEntry.Snippet = "echo 'example'"
                            SnippetEntry.Tooltip = "example  tooltip"
                            SnippetEntry.Group = [| "group" |]
                            SnippetEntry.PredictionContexts = PredictionContexts.Command
                        }
                        {
                            SnippetEntry.Snippet = "touch sample.txt"
                            SnippetEntry.Tooltip = "new file"
                            SnippetEntry.Group = null
                            SnippetEntry.PredictionContexts = PredictionContexts.Command
                        }
                        {
                            SnippetEntry.Snippet = "Write-Host gr"
                            SnippetEntry.Tooltip = "example 2"
                            SnippetEntry.Group = [| "gr" |]
                            SnippetEntry.PredictionContexts = PredictionContexts.Command
                        }

                    |]

                Store.loadSnippets (fun () -> testAssetPath ".snippet-predictor-valid.json")
                |> Expect.wantOk "should return Ok"
                |> Expect.equal "should return snippets" expected
            }

        ]

module addAndRemoveSnippets =

    [<Tests>]
    let tests_addSnippets =
        testList
            "addSnippets"
            [

                test "when snippet file directory is not found" {
                    let tmpDir =
                        Path.Combine(Path.GetTempPath(), $"SnippetPredictor.Test.{Guid.NewGuid().ToString()}")

                    let path = Path.Combine(tmpDir, "not-found.json")

                    [
                        {
                            SnippetEntry.Snippet = "echo '1'"
                            SnippetEntry.Tooltip = "1 tooltip"
                            SnippetEntry.Group = null
                            SnippetEntry.PredictionContexts = PredictionContexts.Command
                        }
                    ]
                    |> Store.addSnippets (fun () -> path)
                    |> Expect.wantError "should return Error"
                    |> fun error ->
                        error.Contains("'An error occurred while reading .snippet-predictor.json'")
                        |> Expect.isTrue "should report a configuration read error"

                    Directory.Exists(tmpDir)
                    |> Expect.isFalse "should not create the snippet file directory"
                }

                test "when snippet file is not found" {
                    use tmp = new TempDirectory("SnippetPredictor.Test.")
                    let path = Path.Combine(tmp.Path, "not-found.json")

                    [
                        {
                            SnippetEntry.Snippet = "echo '1'"
                            SnippetEntry.Tooltip = "1 tooltip"
                            SnippetEntry.Group = null
                            SnippetEntry.PredictionContexts = PredictionContexts.Command
                        }
                    ]
                    |> Store.addSnippets (fun () -> path)
                    |> Expect.wantOk "should return Ok"
                    |> Expect.equal "should return Ok" ()

                    let expected =
                        """{
  "SearchCaseSensitive": false,
  "PredictOnlyWithIdentifier": false,
  "Snippets": [
    {
      "Snippet": "echo '1'",
      "Tooltip": "1 tooltip",
      "PredictionContexts": [
        "Command"
      ]
    }
  ]
}"""
                        |> normalizeNewlines

                    File.ReadAllText(path)
                    |> normalizeNewlines
                    |> Expect.equal "should create the snippet file" expected
                }

                test "when snippet file is invalid" {
                    use tmp = new TempFile(".snippet-predictor-invalid.json", """{"Snippets":[}""")

                    [
                        {
                            SnippetEntry.Snippet = "echo '2'"
                            SnippetEntry.Tooltip = "2 tooltip"
                            SnippetEntry.Group = null
                            SnippetEntry.PredictionContexts = PredictionContexts.Command
                        }
                    ]
                    |> Store.addSnippets tmp.GetSnippetPath
                    |> Expect.wantError "should return Error"
                    |> Expect.equal
                        "should return Error entry"
                        "'An error occurred while parsing .snippet-predictor.json': '}' is an invalid start of a value. Path: $ | LineNumber: 0 | BytePositionInLine: 13."
                }

                test "when snippet file is valid" {
                    use tmp = new TempFile(".snippet-predictor-valid.json", """{"Snippets": []}""")

                    [|
                        {
                            SnippetEntry.Snippet = "echo '3'"
                            SnippetEntry.Tooltip = "3 tooltip"
                            SnippetEntry.Group = null
                            SnippetEntry.PredictionContexts = PredictionContexts.Command
                        }
                    |]
                    |> Store.addSnippets tmp.GetSnippetPath
                    |> Expect.wantOk "should return Ok"
                    |> Expect.equal "should return snippets" ()

                    let expected =
                        """{
  "SearchCaseSensitive": false,
  "PredictOnlyWithIdentifier": false,
  "Snippets": [
    {
      "Snippet": "echo '3'",
      "Tooltip": "3 tooltip",
      "PredictionContexts": [
        "Command"
      ]
    }
  ]
}"""
                        |> normalizeNewlines

                    tmp.GetSnippetContent()
                    |> Expect.equal "should add the snippet to snippet file" expected

                }

                test "when snippet file is valid and omitted group" {
                    use tmp = new TempFile(".snippet-predictor-valid.json", """{"Snippets": null}""")

                    [|
                        {
                            SnippetEntry.Snippet = "echo '3'"
                            SnippetEntry.Tooltip = "3 tooltip"
                            SnippetEntry.Group = null
                            SnippetEntry.PredictionContexts = PredictionContexts.Command
                        }
                    |]
                    |> Store.addSnippets tmp.GetSnippetPath
                    |> Expect.wantOk "should return Ok"
                    |> Expect.equal "should return snippets" ()

                    let expected =
                        """{
  "SearchCaseSensitive": false,
  "PredictOnlyWithIdentifier": false,
  "Snippets": [
    {
      "Snippet": "echo '3'",
      "Tooltip": "3 tooltip",
      "PredictionContexts": [
        "Command"
      ]
    }
  ]
}"""
                        |> normalizeNewlines

                    tmp.GetSnippetContent()
                    |> Expect.equal "should add the snippet to snippet file" expected

                }

                test "when snippet file is valid and has group" {
                    use tmp = new TempFile(".snippet-predictor-valid.json", """{"Snippets": null}""")

                    [|
                        {
                            SnippetEntry.Snippet = "echo '4'"
                            SnippetEntry.Tooltip = "4 tooltip"
                            SnippetEntry.Group = [| "group4" |]
                            SnippetEntry.PredictionContexts = PredictionContexts.Command
                        }
                    |]
                    |> Store.addSnippets tmp.GetSnippetPath
                    |> Expect.wantOk "should return Ok"
                    |> Expect.equal "should return snippets" ()

                    let expected =
                        """{
  "SearchCaseSensitive": false,
  "PredictOnlyWithIdentifier": false,
  "Snippets": [
    {
      "Snippet": "echo '4'",
      "Tooltip": "4 tooltip",
      "Group": "group4",
      "PredictionContexts": [
        "Command"
      ]
    }
  ]
}"""
                        |> normalizeNewlines

                    tmp.GetSnippetContent()
                    |> Expect.equal "should add the snippet to snippet file" expected

                }

            ]

    [<Tests>]
    let tests_removeSnippets =
        testList
            "removeSnippets"
            [

                test "when snippet file is not found" {
                    use tmp = new TempDirectory("SnippetPredictor.Test.")
                    let path = Path.Combine(tmp.Path, "not-found.json")

                    [ "echo '1'" ]
                    |> Store.removeSnippets (fun () -> path)
                    |> Expect.wantOk "should return Ok"
                    |> Expect.equal "should return Ok" ()

                    Directory.GetFiles(tmp.Path)
                    |> Expect.isEmpty "should not create the snippet file"
                }

                test "when snippet file is invalid" {
                    use tmp = new TempFile(".snippet-predictor-invalid.json", """{"Snippets":[}""")

                    [ "echo '2'" ]
                    |> Store.removeSnippets tmp.GetSnippetPath
                    |> Expect.wantError "should return Error"
                    |> Expect.equal
                        "should return Error entry"
                        "'An error occurred while parsing .snippet-predictor.json': '}' is an invalid start of a value. Path: $ | LineNumber: 0 | BytePositionInLine: 13."
                }

                test "when snippet file is valid" {
                    use tmp =
                        new TempFile(
                            ".snippet-predictor-valid.json",
                            """{"Snippet": "echo '3'", "Tooltip": "3 tooltip"}"""
                        )

                    [ "echo '1'"; "echo '3'"; "echo '3'" ]
                    |> Store.removeSnippets tmp.GetSnippetPath
                    |> Expect.wantOk "should return Ok"
                    |> Expect.equal "should return snippets" ()

                    let expected =
                        """{
  "SearchCaseSensitive": false,
  "PredictOnlyWithIdentifier": false,
  "Snippets": []
}"""
                        |> normalizeNewlines

                    tmp.GetSnippetContent()
                    |> Expect.equal "should remove the snippet from snippet file" expected
                }

            ]

#if DEBUG

module GroupJsonConverter =
    open System.Text.Json

    [<Tests>]
    let test_GroupJsonConverter =
        testList
            "GroupJsonConverter"
            [

                test "when the value is null" {
                    let json = """{"key": null}"""
                    let mutable reader = new Utf8JsonReader(System.Text.Encoding.UTF8.GetBytes(json))

                    reader.Read() |> ignore // {
                    reader.Read() |> ignore // "key"
                    reader.Read() |> ignore // null

                    let result: string array | null =
                        GroupJsonConverter().Read(&reader, typeof<string array>, JsonSerializerOptions())

                    match result with
                    | null -> ()
                    | _ -> failtest "Expected null"
                }

            ]

#endif
