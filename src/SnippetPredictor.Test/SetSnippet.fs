module SnippetPredictorTest.SetSnippet

open Expecto
open Expecto.Flip

open SnippetPredictor
open SnippetPredictorTest.Utility

open System.IO

let private initialConfig =
    """{
  "SearchCaseSensitive": true,
  "PredictOnlyWithIdentifier": true,
  "Snippets": [
    {
      "Snippet": "git status",
      "Tooltip": "status",
      "Group": ["git", "work"],
      "PredictionContexts": ["Command"]
    },
    {
      "Snippet": "git log",
      "Tooltip": "log",
      "Group": "git",
      "PredictionContexts": ["Pipeline"]
    }
  ]
}"""

let private emptyPatch: Store.SnippetPatch =
    {
        NewSnippet = None
        Tooltip = None
        Group = None
        PredictionContexts = None
    }

[<Tests>]
let tests =
    testList
        "Set-Snippet Store"
        [
            test "updates selected snippets once and preserves order and config settings" {
                use file = new TempFile(Config.snippetFilesName, initialConfig)

                Store.setSnippets
                    file.GetSnippetPath
                    [ "git status"; "git log"; "git status" ]
                    { emptyPatch with
                        Tooltip = Some "updated"
                        Group = Some(Store.GroupPatch.ReplaceMemberships [| "shared"; "work" |])
                    }
                |> Expect.wantOk "should update all selected snippets"

                match Store.loadConfig file.GetSnippetPath with
                | Config.ConfigState.Valid config ->
                    let entries =
                        config.Snippets
                        |> Option.ofObj
                        |> Expect.wantSome "should contain the updated snippets"

                    config.SearchCaseSensitive
                    |> Expect.isTrue "should preserve SearchCaseSensitive"

                    config.PredictOnlyWithIdentifier
                    |> Expect.isTrue "should preserve PredictOnlyWithIdentifier"

                    entries
                    |> Array.map _.Snippet
                    |> Expect.equal "should preserve entry order" [| "git status"; "git log" |]

                    entries
                    |> Array.iter (fun entry ->
                        entry.Tooltip |> Expect.equal "should update the tooltip" "updated"

                        entry.Group
                        |> Expect.equal "should replace all group memberships" [| "shared"; "work" |])

                    entries[0].PredictionContexts
                    |> Expect.equal "should preserve the first prediction context" PredictionContexts.Command

                    entries[1].PredictionContexts
                    |> Expect.equal "should preserve the second prediction context" PredictionContexts.Pipeline
                | _ -> failtest "should load the updated configuration"
            }
            test "updates selected fields and clears an explicitly null group" {
                use file = new TempFile(Config.snippetFilesName, initialConfig)

                Store.setSnippets
                    file.GetSnippetPath
                    [ "git status" ]
                    {
                        NewSnippet = Some "git status --short"
                        Tooltip = Some ""
                        Group = Some Store.GroupPatch.ClearMemberships
                        PredictionContexts = Some [| PredictionContexts.Command; PredictionContexts.Pipeline |]
                    }
                |> Expect.wantOk "should update selected fields"

                match Store.loadConfig file.GetSnippetPath with
                | Config.ConfigState.Valid config ->
                    let entry =
                        config.Snippets
                        |> Option.ofObj
                        |> Expect.wantSome "should contain the updated snippet"
                        |> Array.head

                    entry.Snippet
                    |> Expect.equal "should update the snippet text" "git status --short"

                    entry.Tooltip |> Expect.equal "should allow an empty tooltip" ""
                    entry.Group |> Expect.isNull "should clear explicitly selected groups"

                    entry.PredictionContexts
                    |> Expect.equal
                        "should update prediction contexts"
                        (PredictionContexts.Command ||| PredictionContexts.Pipeline)
                | _ -> failtest "should load the updated configuration"
            }
            test "rejects an empty update without changing the config" {
                use file = new TempFile(Config.snippetFilesName, initialConfig)
                let original = file.GetSnippetContent()

                Store.setSnippets file.GetSnippetPath [ "git status" ] emptyPatch
                |> Expect.wantError "should require an update field"
                |> ignore

                file.GetSnippetContent()
                |> Expect.equal "should not write the configuration" original
            }
            test "rejects a missing target in a batch without changing the config" {
                use file = new TempFile(Config.snippetFilesName, initialConfig)
                let original = file.GetSnippetContent()

                Store.setSnippets
                    file.GetSnippetPath
                    [ "git status"; "missing" ]
                    { emptyPatch with
                        Tooltip = Some "updated"
                    }
                |> Expect.wantError "should reject the missing target"
                |> ignore

                file.GetSnippetContent()
                |> Expect.equal "should not partially update the configuration" original
            }
            test "rejects blank snippet text without changing the config" {
                use file = new TempFile(Config.snippetFilesName, initialConfig)
                let original = file.GetSnippetContent()

                Store.setSnippets
                    file.GetSnippetPath
                    [ "git status" ]
                    { emptyPatch with
                        NewSnippet = Some "   "
                    }
                |> Expect.wantError "should reject blank snippet text"
                |> ignore

                file.GetSnippetContent()
                |> Expect.equal "should not write the configuration" original
            }
            test "rejects a duplicate final snippet text without changing the config" {
                use file = new TempFile(Config.snippetFilesName, initialConfig)
                let original = file.GetSnippetContent()

                Store.setSnippets
                    file.GetSnippetPath
                    [ "git status" ]
                    { emptyPatch with
                        NewSnippet = Some "git log"
                    }
                |> Expect.wantError "should reject duplicate final snippet text"
                |> ignore

                file.GetSnippetContent()
                |> Expect.equal "should not write the configuration" original
            }
            test "does not create a missing config file" {
                use directory = new TempDirectory("SnippetPredictor.Test.")
                let path = Path.Combine(directory.Path, Config.snippetFilesName)

                Store.setSnippets
                    (fun () -> path)
                    [ "git status" ]
                    { emptyPatch with
                        Tooltip = Some "updated"
                    }
                |> Expect.wantError "should reject a missing target"
                |> ignore

                File.Exists path |> Expect.isFalse "should not create the configuration file"
            }
        ]
