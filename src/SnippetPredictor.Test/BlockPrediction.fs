module SnippetPredictorTest.BlockPrediction

open System.Text.Json
open Expecto
open Expecto.Flip
open SnippetPredictor
open SnippetPredictorTest.Utility.PredictionFixture

let private entries =
    [|
        Store.makeSnippetEntry [| PredictionContexts.Command |] "git status" "command" null
        Store.makeSnippetEntry [| PredictionContexts.Pipeline |] "git show" "pipeline" null
        Store.makeSnippetEntry [| PredictionContexts.IdentifierOnly |] "git log" "private" null
    |]

[<Tests>]
let tests =
    testList
        "script block predictions"
        [
            test "does not expand unsupported ancestors or completed blocks" {
                [|
                    "& { git }"
                    "& { :snp"
                    "& { git 'unfinished"
                    "& { git > output"
                    "& { & git"
                    "if (git"
                    "for { git"
                    "foreach { git"
                    "while { git"
                    "switch { git"
                    "data { if ($true) { git"
                    "@{ Value = if ($true) { git"
                    "data { & { git"
                    "class Test { [void] Run() { git"
                    "@{ Value = { git"
                    "$( & { git"
                |]
                |> Array.iter (fun input ->
                    context input
                    |> PredictionInput.tryCommandRange
                    |> Expect.equal "should retain the existing whole-line fallback" ValueNone)
            }

            test "preserves script bodies and filters by the innermost pipeline" {
                withPredictor (JsonSerializer.Serialize {| Snippets = entries |}) entries.Length (fun _ suggest ->
                    [|
                        "& { ", PredictionContexts.Command, "git status", "command"
                        "Write-Host x; git { ", PredictionContexts.Command, "git status", "command"
                        "Get-Process | ForEach-Object { ", PredictionContexts.Command, "git status", "command"
                        "function Test-Work { ", PredictionContexts.Command, "git status", "command"
                        "filter Test-Work { ", PredictionContexts.Command, "git status", "command"
                        "& { Write-Host x; ", PredictionContexts.Command, "git status", "command"
                        "& { Get-Process | ", PredictionContexts.Pipeline, "git show", "pipeline"
                        "Get-Process | ForEach-Object { Get-Process | ",
                        PredictionContexts.Pipeline,
                        "git show",
                        "pipeline"
                        "& { & { ", PredictionContexts.Command, "git status", "command"
                    |]
                    |> Array.iter (fun (leadingInput, permission, snippet, tooltip) ->
                        let input = leadingInput + "git"

                        context input
                        |> PredictionInput.tryCommandRange
                        |> Expect.equal
                            "should select the terminal command in the inner body"
                            (ValueSome(struct (leadingInput.Length, 3, permission)))

                        suggest input
                        |> Expect.equal
                            "should preserve leading input and context permissions"
                            [| leadingInput + snippet, tooltip |]))
            }

            test "supports control-flow bodies without allowing header expressions" {
                withPredictor (JsonSerializer.Serialize {| Snippets = entries |}) entries.Length (fun _ suggest ->
                    [|
                        "if ($true) { "
                        "if ($false) {} elseif ($true) { "
                        "if ($false) {} else { "
                        "foreach ($item in $items) { "
                        "for (;;) { "
                        "while ($true) { "
                        "do { "
                        "try { "
                        "try {} catch { "
                        "try {} finally { "
                        "trap { "
                        "switch ($value) { default { "
                        "switch ($value) { 'x' { "
                        "& { if ($true) { "
                        "if ($true) { & { "
                    |]
                    |> Array.iter (fun prefix ->
                        [|
                            "", PredictionContexts.Command, "git status", "command"
                            "Get-Process | ", PredictionContexts.Pipeline, "git show", "pipeline"
                        |]
                        |> Array.iter (fun (pipeline, permission, snippet, tooltip) ->
                            let leadingInput = prefix + pipeline

                            context (leadingInput + "git")
                            |> PredictionInput.tryCommandRange
                            |> Expect.equal
                                "should select only the body command"
                                (ValueSome(struct (leadingInput.Length, 3, permission)))

                            suggest (leadingInput + "git")
                            |> Expect.equal
                                "should preserve the control-flow body"
                                [| leadingInput + snippet, tooltip |])))
            }

            test "supports named blocks using their own pipeline context" {
                withPredictor (JsonSerializer.Serialize {| Snippets = entries |}) entries.Length (fun _ suggest ->
                    [|
                        "begin { "
                        "process { "
                        "end { "
                        "dynamicparam { "
                        "function Test-Work { begin { "
                        "function Test-Work { process { "
                        "function Test-Work { end { "
                        "function Test-Work { dynamicparam { "
                        "function Test-Work { clean { "
                        "function Test-Work { begin { Write-Host x } process { "
                        "Get-Process | ForEach-Object { begin { "
                    |]
                    |> Array.iter (fun prefix ->
                        [|
                            "", PredictionContexts.Command, "git status", "command"
                            "Get-Process | ", PredictionContexts.Pipeline, "git show", "pipeline"
                        |]
                        |> Array.iter (fun (pipeline, permission, snippet, tooltip) ->
                            let leadingInput = prefix + pipeline
                            let input = leadingInput + "git"

                            context input
                            |> PredictionInput.tryCommandRange
                            |> Expect.equal
                                "should select the terminal command in the named body"
                                (ValueSome(struct (leadingInput.Length, 3, permission)))

                            suggest input
                            |> Expect.equal
                                "should preserve named bodies and filter permissions"
                                [| leadingInput + snippet, tooltip |])))
            }
        ]
