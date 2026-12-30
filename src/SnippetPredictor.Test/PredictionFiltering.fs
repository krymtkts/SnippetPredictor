module SnippetPredictorTest.PredictionFiltering

open System
open System.IO
open System.Text.Json
open Expecto
open Expecto.Flip
open SnippetPredictor
open SnippetPredictorTest.Utility
open SnippetPredictorTest.Utility.PredictionFixture
open SnippetPredictorTest.Snippet.CacheDisposeBehavior

let private both = PredictionContexts.Command ||| PredictionContexts.Pipeline

let private entries =
    [|
        Store.makeSnippetEntry [| PredictionContexts.Command |] "git status" "command prefix" [| "command" |]
        Store.makeSnippetEntry [| PredictionContexts.Pipeline |] "git diff" "pipeline prefix" [| "pipeline" |]
        Store.makeSnippetEntry [| both |] "digit" "both substring" [| "both" |]
        Store.makeSnippetEntry [| PredictionContexts.IdentifierOnly |] "git commit" "identifier prefix" [| "private" |]
        Store.makeSnippetEntry [| both |] "Write-Host git" "both word" [| "both" |]
        Store.makeSnippetEntry [| both |] "git" "both exact" [| "both" |]
        Store.makeSnippetEntry [| both |] "git log" "prefix" [| "both" |]
        Store.makeSnippetEntry [| PredictionContexts.Pipeline |] "Write-Host ':'" "pipeline colon" [| "pipeline" |]
        Store.makeSnippetEntry
            [| PredictionContexts.IdentifierOnly |]
            "Write-Host '::'"
            "identifier colon"
            [| "private" |]
    |]

let private configuration snippets restricted sensitive =
    JsonSerializer.Serialize(
        {|
            Snippets = snippets
            PredictOnlyWithIdentifier = restricted
            SearchCaseSensitive = sensitive
        |}
    )

let private expected leadingInput indices =
    indices
    |> Array.map (fun index ->
        let entry = entries[index]

        let tooltip =
            match entry.Group with
            | null -> entry.Tooltip
            | groups ->
                let groupLabel = String.Join(",", groups)
                $"[{groupLabel}]{entry.Tooltip}"

        leadingInput + entry.Snippet, tooltip)

[<Tests>]
let tests =
    testList
        "prediction context filtering"
        [
            test "filters command positions while preserving stable relevance and leading input" {
                withPredictor (configuration entries false false) entries.Length (fun cache suggest ->
                    for leadingInput in
                        [|
                            ""
                            "Write-Host x; "
                            "Write-Host x;"
                            "<# comment #> "
                            "Write-Host '; |'; "
                            "<# ; | #> "
                            "Get-Content file | Select; "
                            "Write-Host x;\n\u3000"
                        |] do
                        suggest (leadingInput + "git")
                        |> Expect.equal
                            "should include only command permissions"
                            (expected leadingInput [| 5; 0; 6; 4; 2 |])

                    cache.getPredictiveSuggestions "git"
                    |> pairs
                    |> Expect.equal "should filter the string-only prediction API" (expected "" [| 5; 0; 6; 4; 2 |])

                    suggest "  git  "
                    |> Expect.equal "should retain whitespace-only prefix trimming" (expected "" [| 5; 0; 6; 4; 2 |]))
            }

            test "filters pipeline positions and keeps command and identifier-only snippets out" {
                withPredictor (configuration entries false false) entries.Length (fun _ suggest ->
                    for leadingInput in
                        [|
                            "Get-Process | "
                            "Get-Process|"
                            "Get-Process | Select | "
                            "Write-Host x; Get-Process | "
                            "Get-Content 'a|b;c' | "
                            "<# ; | #> Get-Process | "
                        |] do
                        suggest (leadingInput + "git")
                        |> Expect.equal
                            "should include only pipeline permissions"
                            (expected leadingInput [| 5; 1; 6; 4; 2 |]))
            }

            test "requires explicit pipeline permission for omitted and null settings" {
                let json =
                    """{"Snippets":[
                        {"Snippet":"git status","Tooltip":"omitted"},
                        {"Snippet":"git log","Tooltip":"null","PredictionContexts":null}
                    ]}"""

                withPredictor json 2 (fun _ suggest ->
                    suggest "git"
                    |> Array.length
                    |> Expect.equal "should retain command predictions" 2

                    suggest "Write-Host x; git"
                    |> Array.length
                    |> Expect.equal "should retain statement predictions" 2

                    suggest "<# note #> git"
                    |> Array.length
                    |> Expect.equal "should retain comment-prefixed predictions" 2

                    suggest "Get-Process | git"
                    |> Expect.isEmpty "should not implicitly allow pipelines")
            }

            for permissions in [| PredictionContexts.Command; PredictionContexts.IdentifierOnly |] do
                testCase $"does not fall back when pipeline permissions exclude {permissions}" (fun () ->
                    let snippets =
                        [|
                            Store.makeSnippetEntry [| permissions |] "Get-Process | git" "whole input trap" null
                        |]

                    withPredictor (configuration snippets false false) 1 (fun _ suggest ->
                        suggest "Get-Process | git"
                        |> Expect.isEmpty "should not expose a whole-line fallback candidate"))

            test "does not expose pipeline-only or identifier-only snippets through unsupported input" {
                for input in [| "git > result"; "& git"; "git $(Write-Host x)"; "if ($true) { git }" |] do
                    let snippets =
                        [|
                            Store.makeSnippetEntry [| PredictionContexts.Command |] input "command" null
                            Store.makeSnippetEntry [| PredictionContexts.Pipeline |] (input + " ") "pipeline" null
                            Store.makeSnippetEntry
                                [| PredictionContexts.IdentifierOnly |]
                                (input + "  ")
                                "identifier"
                                null
                        |]

                    withPredictor (configuration snippets false false) snippets.Length (fun _ suggest ->
                        suggest input
                        |> Expect.equal
                            "should use command permissions on the existing whole-line search"
                            [| input, "command" |])
            }

            test "keeps identifier predictions completion and accept independent of context permissions" {
                withPredictor (configuration entries false false) entries.Length (fun cache suggest ->
                    let ranked = expected "" [| 5; 0; 1; 3; 6; 4; 2 |]

                    suggest ":snp git"
                    |> Expect.equal "should rank every permitted identifier candidate" ranked

                    for input in [| ":snp"; ":tip" |] do
                        suggest input
                        |> Expect.equal "should retain all snippets without a search term" (expected "" [| 0..8 |])

                    suggest ":private"
                    |> Expect.equal "should retain identifier-only group predictions" (expected "" [| 3; 8 |])

                    suggest ":tip identifier"
                    |> Expect.equal "should retain identifier-only tooltip matching" (expected "" [| 3; 8 |])

                    for input in [| ":"; "  :  " |] do
                        suggest input
                        |> Expect.equal "should retain standalone colon predictions" (expected "" [| 7; 8 |])

                    cache.getCompletionTexts ":snp git"
                    |> Expect.equal "should rank completions across contexts" (ranked |> Array.map fst)

                    cache.getCompletionTexts ":both git"
                    |> Expect.equal "should only rank group members" [| "git"; "git log"; "Write-Host git"; "digit" |]

                    cache.getCompletionTexts ":private git"
                    |> Expect.equal "should retain identifier-only completion" [| entries[3].Snippet |]

                    cache.getExactIdentifierSnippetTexts ":private"
                    |> Expect.equal
                        "should retain identifier-only accept candidates"
                        [| entries[3].Snippet; entries[8].Snippet |]

                    cache.getCompletionTexts ":p"
                    |> Expect.equal "should retain identifiers for restricted snippets" [| ":pipeline"; ":private" |]

                    suggest ":p"
                    |> Expect.equal
                        "should retain identifier predictions for restricted snippets"
                        [| ":pipeline", ""; ":private", "" |])
            }

            test "retains global prediction suppression" {
                withPredictor (configuration entries true false) entries.Length (fun cache suggest ->
                    for input in [| "git"; "Write-Host x; git"; "Get-Process | git"; "<# comment #> git" |] do
                        suggest input |> Expect.isEmpty "should suppress ordinary predictions"

                    let ranked = expected "" [| 5; 0; 1; 3; 6; 4; 2 |]

                    suggest ":snp git" |> Expect.equal "should retain explicit searches" ranked

                    cache.getCompletionTexts ":snp git"
                    |> Expect.equal "should retain ranked completions" (ranked |> Array.map fst)

                    suggest ":"
                    |> Expect.equal "should retain the colon exception" (expected "" [| 7; 8 |]))
            }

            test "retains case sensitivity when filtering pipeline candidates" {
                withPredictor (configuration entries false true) entries.Length (fun _ suggest ->
                    suggest "Get-Process | GIT"
                    |> Expect.isEmpty "should honor case-sensitive matching"

                    suggest "Get-Process | git"
                    |> Expect.equal
                        "should still filter case-sensitive candidates"
                        (expected "Get-Process | " [| 5; 1; 6; 4; 2 |]))
            }

            test "returns one snippet in every group without duplicating predictions" {
                let snippets =
                    [|
                        Store.makeSnippetEntry [| both |] "git status" "status" [| "git"; "work" |]
                        Store.makeSnippetEntry [| both |] "git branch" "branch" [| "git" |]
                    |]

                withPredictor (configuration snippets false false) snippets.Length (fun cache suggest ->
                    suggest ":snp"
                    |> Expect.equal
                        "should show each snippet once with all groups"
                        [| "git status", "[git,work]status"; "git branch", "[git]branch" |]

                    suggest ":git"
                    |> Expect.equal
                        "should find every snippet belonging to the queried group"
                        [| "git status", "[git,work]status"; "git branch", "[git]branch" |]

                    suggest ":work"
                    |> Expect.equal
                        "should find the shared snippet in its other group"
                        [| "git status", "[git,work]status" |]

                    cache.getCompletionTexts ":work"
                    |> Expect.equal "should complete the shared snippet in its other group" [| "git status" |]

                    cache.getExactIdentifierSnippetTexts ":work"
                    |> Expect.equal "should accept the shared snippet in its other group" [| "git status" |])
            }

            test "summarizes group labels at the joined-ID length boundary" {
                let snippets =
                    [|
                        Store.makeSnippetEntry [| both |] "short-label" "boundary" [| "abcdef"; "ghijk" |]
                        Store.makeSnippetEntry [| both |] "long-label" "summary" [| "abcdef"; "ghijkl" |]
                    |]

                withPredictor (configuration snippets false false) snippets.Length (fun _ suggest ->
                    suggest ":snp"
                    |> Expect.equal
                        "should show all group IDs at 12 characters and summarize 13 characters"
                        [| "short-label", "[abcdef,ghijk]boundary"; "long-label", "[abcdef+1]summary" |]

                    suggest ":ghijkl"
                    |> Expect.equal
                        "should use the queried group as the summary representative"
                        [| "long-label", "[ghijkl+1]summary" |])
            }

            test "keeps the longest group summary within 16 characters" {
                let groupIds = [| "abcdefghijkl"; "b"; "c"; "d"; "e"; "f"; "g"; "h"; "i" |]
                let snippet = Store.makeSnippetEntry [| both |] "git status" "status" groupIds

                withPredictor (configuration [| snippet |] false false) 1 (fun _ suggest ->
                    suggest ":snp"
                    |> Expect.equal
                        "should summarize using the first group"
                        [| "git status", "[abcdefghijkl+8]status" |]

                    suggest ":i"
                    |> Expect.equal "should summarize using the queried group" [| "git status", "[i+8]status" |]

                    let tooltip: string | null = suggest ":snp" |> Array.head |> snd

                    match tooltip with
                    | null -> failtest "Expected a tooltip"
                    | tooltip ->
                        tooltip[..15]
                        |> Expect.hasLength "should cap the group prefix at 16 characters" 16)
            }

            test "refreshes permissions and leaves diagnostic candidates visible" {
                let command =
                    Store.makeSnippetEntry [| PredictionContexts.Command |] "git status" "status" null

                use file =
                    new TempFile(Config.snippetFilesName, configuration [| command |] false false)

                let directory = file.GetSnippetDirectoryPath()
                let path = file.GetSnippetPath()
                let watcher = new TestWatcher(directory, Config.snippetFilesName)
                use cache = new CacheForTest((fun _ -> watcher), ignore)

                let commandCount () =
                    cache.getPredictiveSuggestions "git" |> _.Count

                let pipelineCount () =
                    cache.getContextualSuggestions (context "Get-Process | git") |> _.Count

                let refresh (content: string) =
                    File.WriteAllText(path, content)
                    watcher.TriggerChanged(directory, Config.snippetFilesName)

                try
                    cache.load (fun () -> directory, path)

                    (fun () -> commandCount () = 1 && pipelineCount () = 0)
                    |> expectEventually "should initially use command permission"

                    configuration
                        [|
                            { command with
                                PredictionContexts = PredictionContexts.Pipeline
                            }
                        |]
                        false
                        false
                    |> refresh

                    (fun () -> commandCount () = 0 && pipelineCount () = 1)
                    |> expectEventually "should refresh to pipeline permission"

                    configuration
                        [|
                            { command with
                                PredictionContexts = PredictionContexts.IdentifierOnly
                            }
                        |]
                        false
                        false
                    |> refresh

                    (fun () ->
                        commandCount () = 0
                        && pipelineCount () = 0
                        && cache.getExactIdentifierSnippetTexts ":snp" = [| command.Snippet |])
                    |> expectEventually "should refresh to identifier-only mode"

                    "{invalid" |> refresh

                    (fun () -> cache.getPredictiveSuggestions "parsing" |> _.Count = 1)
                    |> expectEventually "should expose diagnostics after restricted configuration"

                    cache.getContextualSuggestions (context "Get-Process | parsing")
                    |> Expect.isEmpty "should not prepend leading input to diagnostics"

                    configuration [| command |] false false |> refresh

                    (fun () -> commandCount () = 1 && pipelineCount () = 0)
                    |> expectEventually "should recover command permission"
                finally
                    (cache :> IDisposable).Dispose()
                    watcher.ReleaseHandles()
            }
        ]
