module SnippetPredictorTest.ConfigReading

open System.IO
open System.Text.Json
open Expecto
open Expecto.Flip
open SnippetPredictor
open SnippetPredictorTest.Utility

let private load path =
    Config.parseSnippetFile(path).GetAwaiter().GetResult()

let private expectEmpty =
    function
    | Config.ConfigState.Empty -> ()
    | _ -> failtest "Expected an empty configuration"

let private expectInvalid message =
    function
    | Config.ConfigState.Invalid entry ->
        entry.Snippet |> Expect.equal "should identify the failure" message
        entry.Tooltip |> Expect.isNotEmpty "should include diagnostic details"
    | _ -> failtest "Expected an invalid configuration"

[<Tests>]
let tests =
    testList
        "asynchronous configuration reading"
        [
            test "reads a valid snippet" {
                use file =
                    new TempFile(
                        Config.snippetFilesName,
                        """{"Snippets":[{"Snippet":"git status","Tooltip":"status","Group":"git","PredictionContexts":["Command","Pipeline"]}]}"""
                    )

                let expected =
                    {
                        SnippetEntry.Snippet = "git status"
                        Tooltip = "status"
                        Group = [| "git" |]
                        PredictionContexts = PredictionContexts.Command ||| PredictionContexts.Pipeline
                    }

                match load (file.GetSnippetPath()) with
                | Config.ConfigState.Valid config ->
                    match config.Snippets with
                    | null -> failtest "Expected snippets"
                    | entries -> entries |> Expect.equal "should preserve snippet values" [| expected |]
                | _ -> failtest "Expected a valid configuration"
            }

            test "treats empty and whitespace files as empty configurations" {
                for content in [| ""; " \t\r\n" |] do
                    use file = new TempFile(Config.snippetFilesName, content)
                    file.GetSnippetPath() |> load |> expectEmpty
            }

            test "treats a missing file as an empty configuration" {
                use directory = new TempDirectory("SnippetPredictor.Test.")
                Path.Combine(directory.Path, Config.snippetFilesName) |> load |> expectEmpty
            }

            test "reports malformed JSON as an invalid configuration" {
                use file = new TempFile(Config.snippetFilesName, "{")

                file.GetSnippetPath()
                |> load
                |> expectInvalid "'An error occurred while parsing .snippet-predictor.json'"
            }

            test "reports file read failures as an invalid configuration" {
                use directory = new TempDirectory("SnippetPredictor.Test.")

                directory.Path
                |> load
                |> expectInvalid "'An error occurred while reading .snippet-predictor.json'"
            }
        ]

[<Tests>]
let tests_groupIdentifiers =
    let makeEntry group =
        Store.makeSnippetEntry [| PredictionContexts.Command |] "git status" "status" [| group |]

    let isRejected (action: unit -> unit) =
        try
            action ()
            false
        with :? SnippetConfigValidationException ->
            true

    let readGroup json =
        use file = new TempFile(Config.snippetFilesName, json)

        match load (file.GetSnippetPath()) with
        | Config.ConfigState.Valid config ->
            match config.Snippets with
            | null -> failtest "Expected a snippet entry"
            | snippets -> snippets[0].Group
        | _ -> failtest "Expected a valid configuration"

    let isInvalidGroupJson json =
        use file = new TempFile(Config.snippetFilesName, json)

        match load (file.GetSnippetPath()) with
        | Config.ConfigState.Invalid _ -> true
        | _ -> false

    testList
        "Group identifier validation"
        [
            test "accepts one- and twelve-character identifiers" {
                [| "a"; "abcdefghijkl" |]
                |> Array.iter (fun group ->
                    (makeEntry group).Group
                    |> Expect.equal "should preserve a valid Group identifier" [| group |])
            }

            test "accepts case-distinct memberships and preserves their order" {
                let entry =
                    Store.makeSnippetEntry [| PredictionContexts.Command |] "git status" "status" [| "Git"; "git" |]

                entry.Group
                |> Expect.equal "should retain distinct group IDs in order" [| "Git"; "git" |]
            }

            test "rejects empty, duplicate, and over-limit memberships" {
                let invalidGroups =
                    [|
                        [||]
                        [| "git"; "git" |]
                        Array.init (Group.maxGroupsPerSnippet + 1) (fun index -> $"g{index}")
                    |]

                invalidGroups
                |> Array.iter (fun groups ->
                    (fun () ->
                        Store.makeSnippetEntry [| PredictionContexts.Command |] "git status" "status" groups
                        |> ignore)
                    |> isRejected
                    |> Expect.isTrue "should reject an invalid group membership array")
            }

            test "reads a scalar group as a singleton array" {
                readGroup """{"Snippets":[{"Snippet":"git status","Group":"git"}]}"""
                |> Expect.equal "should preserve the legacy group value" [| "git" |]
            }

            test "reads an ordered group array" {
                readGroup """{"Snippets":[{"Snippet":"git status","Group":["work","git"]}]}"""
                |> Expect.equal "should preserve group order" [| "work"; "git" |]
            }

            test "rejects invalid group arrays while reading configuration" {
                let duplicate = """{"Snippets":[{"Snippet":"git status","Group":["git","git"]}]}"""
                let empty = """{"Snippets":[{"Snippet":"git status","Group":[]}]}"""
                let nullMember = """{"Snippets":[{"Snippet":"git status","Group":["git",null]}]}"""

                let tooMany =
                    Array.init (Group.maxGroupsPerSnippet + 1) (fun index -> $"\"g{index}\"")
                    |> String.concat ","
                    |> fun groups -> $"{{\"Snippets\":[{{\"Snippet\":\"git status\",\"Group\":[{groups}]}}]}}"

                [| duplicate; empty; nullMember; tooMany |]
                |> Array.iter (fun json ->
                    isInvalidGroupJson json
                    |> Expect.isTrue "should reject invalid group membership JSON")
            }

            test "writes one group as a string and multiple groups as an ordered array" {
                use file = new TempFile(Config.snippetFilesName, "{}")

                let config =
                    {
                        SearchCaseSensitive = false
                        PredictOnlyWithIdentifier = false
                        Snippets =
                            [|
                                Store.makeSnippetEntry
                                    [| PredictionContexts.Command |]
                                    "git status"
                                    "status"
                                    [| "git" |]
                                Store.makeSnippetEntry
                                    [| PredictionContexts.Command |]
                                    "git log"
                                    "log"
                                    [| "work"; "git" |]
                            |]
                    }

                Config.storeConfig file.GetSnippetPath config
                |> Expect.wantOk "should save group values"
                |> ignore

                use document = JsonDocument.Parse(file.GetSnippetContent())

                let entries =
                    document.RootElement.GetProperty("Snippets").EnumerateArray() |> Seq.toArray

                entries[0].GetProperty("Group").ValueKind
                |> Expect.equal "should keep one group in the scalar form" JsonValueKind.String

                entries[1].GetProperty("Group").EnumerateArray()
                |> Seq.map (fun element ->
                    let groupId: string | null = element.GetString()

                    match groupId with
                    | null -> failtest "Expected a string Group ID"
                    | groupId -> groupId)
                |> Seq.toArray
                |> Expect.equal "should preserve multiple group order" [| "work"; "git" |]
            }

            test "rejects identifiers outside the supported format" {
                [| ""; "abcdefghijklm"; "git\n"; "git\r"; "git\r\n"; "é" |]
                |> Array.iter (fun group ->
                    (fun () -> makeEntry group |> ignore)
                    |> isRejected
                    |> Expect.isTrue $"should reject Group identifier {group}")
            }

            test "does not serialize invalid Group identifiers from direct records" {
                use file = new TempFile(Config.snippetFilesName, "{}")

                let config =
                    {
                        SearchCaseSensitive = false
                        PredictOnlyWithIdentifier = false
                        Snippets =
                            [|
                                {
                                    SnippetEntry.Snippet = "git status"
                                    Tooltip = "status"
                                    Group = [| "abcdefghijklm" |]
                                    PredictionContexts = PredictionContexts.Command
                                }
                            |]
                    }

                (fun () -> Config.storeConfig file.GetSnippetPath config |> ignore)
                |> isRejected
                |> Expect.isTrue "should reject an invalid Group identifier while writing"

                file.GetSnippetContent()
                |> Expect.equal "should leave the configuration unchanged" "{}"
            }
        ]
