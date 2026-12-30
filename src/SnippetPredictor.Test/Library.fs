module SnippetPredictorTest.Library

open Expecto
open Expecto.Flip

open SnippetPredictor
open SnippetPredictorTest.Utility

open System
open System.IO
open System.Management.Automation

module Mock =
    type CommandRuntime() =
        let mutable output: obj list = List.empty
        let mutable errors: ErrorRecord list = List.empty
        let mutable warnings: string list = List.empty

        let write (obj: obj | null) =
            match obj with
            | null -> failwith "null"
            | obj -> output <- (nullArgCheck "obj" obj) :: output

        member __.Output = output
        member __.Errors = errors
        member __.Warnings = warnings

        interface ICommandRuntime with
            member __.Host = null
            member __.CurrentPSTransaction = null
            member __.WriteDebug(_) = ()
            member __.WriteError(errorRecord: ErrorRecord) = errors <- errorRecord :: errors

            member __.WriteObject(obj: obj) = write obj

            member __.WriteObject(obj: obj, _) = write obj

            member __.WriteProgress _ = ()
            member __.WriteProgress(_, _) = ()
            member __.WriteVerbose(_) = ()
            member __.WriteWarning(warning: string) = warnings <- warning :: warnings

            member __.WriteCommandDetail(_) = ()
            member __.ShouldProcess(_) = true
            member __.ShouldProcess(_, _) = true
            member __.ShouldProcess(_, _, _) = true
            member __.ShouldProcess(_, _, _, _) = true
            member __.ShouldContinue(_, _) = true
            member __.ShouldContinue(_, _, _, _) = true
            member __.TransactionAvailable() = true
            member __.ThrowTerminatingError(errorRecord: ErrorRecord) = errors <- errorRecord :: errors

let assertErrorRecord (expected: ErrorRecord) (e: ErrorRecord) =
    e.Exception.Message = expected.Exception.Message
    && e.CategoryInfo.Category = expected.CategoryInfo.Category
    && e.TargetObject = expected.TargetObject

module Cmdlets =
    type AddSnippetCommandForTest(getSnippetPath: (unit -> string) option) =
        inherit AddSnippetCommand()

        override __.GetSnippetPath() =
            match getSnippetPath with
            | Some f -> f ()
            | None -> base.GetSnippetPath()

        member val Runtime = Mock.CommandRuntime()

        // NOTE: PSCmdlet cannot invoke directly. So, use this method for testing.
        member __.Test() =
            __.CommandRuntime <- __.Runtime
            __.BeginProcessing()
            __.ProcessRecord()
            __.EndProcessing()

    [<Tests>]
    let tests_AddSnippet =

        testList
            "AddSnippet"
            [

                test "declares group count validation" {
                    let attributes =
                        match typeof<AddSnippetCommand>.GetProperty("Group") with
                        | null -> [||]
                        | property -> property.GetCustomAttributes(typeof<ValidateCountAttribute>, false)

                    attributes |> Expect.hasLength "should have one ValidateCount attribute" 1

                    let attribute = attributes[0] :?> ValidateCountAttribute
                    attribute.MinLength |> Expect.equal "should require at least one group" 1

                    attribute.MaxLength
                    |> Expect.equal "should allow up to the configured maximum groups" Group.maxGroupsPerSnippet
                }

                test "when snippet file is valid" {
                    use tmp = new TempFile(".snippet-predictor.json", """{"Snippets": []}""")

                    let cmdlet = AddSnippetCommandForTest(tmp.GetSnippetPath |> Some)
                    cmdlet.Snippet <- "Add-Snippet 'echo test'"
                    cmdlet.Tooltip <- "add snippet"
                    cmdlet.Group <- [| "test" |]
                    cmdlet.Test() |> ignore

                    let expected =
                        """{
  "SearchCaseSensitive": false,
  "PredictOnlyWithIdentifier": false,
  "Snippets": [
    {
      "Snippet": "Add-Snippet 'echo test'",
      "Tooltip": "add snippet",
      "Group": "test",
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

                for contexts in
                    [|
                        [| PredictionContexts.Command |]
                        [| PredictionContexts.Pipeline |]
                        [| PredictionContexts.Command; PredictionContexts.Pipeline |]
                        [| PredictionContexts.IdentifierOnly |]
                    |] do
                    let name = contexts |> Array.map string |> String.concat ","

                    testCase $"saves prediction contexts {name}" (fun () ->
                        use tmp = new TempFile(Config.snippetFilesName, """{"Snippets":[]}""")
                        let cmdlet = AddSnippetCommandForTest(Some tmp.GetSnippetPath)
                        cmdlet.Snippet <- "git status"
                        cmdlet.Tooltip <- "status"
                        cmdlet.Group <- [| "git" |]
                        cmdlet.PredictionContexts <- contexts
                        cmdlet.Test()

                        cmdlet.Runtime.Errors |> Expect.isEmpty "should not report an error"

                        Store.loadSnippets tmp.GetSnippetPath
                        |> Expect.wantOk "should load the added snippet"
                        |> Expect.equal
                            "should save the selected contexts"
                            [| Store.makeSnippetEntry contexts "git status" "status" [| "git" |] |])

                test "when snippet file is invalid" {
                    use tmp = new TempFile(".snippet-predictor.json", """{"Snippets": [}""")

                    let cmdlet = AddSnippetCommandForTest(tmp.GetSnippetPath |> Some)
                    cmdlet.Snippet <- "Add-Snippet 'echo test'"
                    cmdlet.Tooltip <- "add snippet"
                    cmdlet.Group <- [| "test" |]
                    cmdlet.Test() |> ignore

                    let expected = """{"Snippets": [}""" |> normalizeNewlines

                    tmp.GetSnippetContent()
                    |> Expect.equal "shouldn't add the snippet to snippet file" expected

                    cmdlet.Runtime.Errors |> Expect.isNonEmpty "should have error"

                    let expected =
                        ErrorRecord(
                            Exception(
                                "'An error occurred while parsing .snippet-predictor.json': '}' is an invalid start of a value. Path: $ | LineNumber: 0 | BytePositionInLine: 14."
                            ),
                            "",
                            ErrorCategory.InvalidData,
                            null
                        )

                    cmdlet.Runtime.Errors
                    |> Expect.all "should have error" (assertErrorRecord expected)
                }

            ]

    type GetSnippetCommandForTest(getSnippetPath) =
        inherit GetSnippetCommand()

        override __.GetSnippetPath() =
            match getSnippetPath with
            | Some f -> f ()
            | None -> base.GetSnippetPath()

        member val Runtime = Mock.CommandRuntime()

        // NOTE: PSCmdlet cannot invoke directly. So, use this method for testing.
        member __.Test() =
            __.CommandRuntime <- __.Runtime
            __.BeginProcessing()
            __.ProcessRecord()
            __.EndProcessing()

    [<Tests>]
    let tests_GetSnippet =
        testList
            "GetSnippet"
            [

                test "when snippet file is valid" {
                    use tmp =
                        new TempFile(
                            ".snippet-predictor.json",
                            """{"Snippets": [{"Snippet": "Get-Snippet", "Tooltip": "get snippet", "Group": "test"}]}"""
                        )

                    let cmdlet = GetSnippetCommandForTest(tmp.GetSnippetPath |> Some)
                    cmdlet.Test() |> ignore

                    let expected: SnippetEntry =
                        {
                            Snippet = "Get-Snippet"
                            Tooltip = "get snippet"
                            Group = [| "test" |]
                            PredictionContexts = PredictionContexts.Command
                        }

                    cmdlet.Runtime.Output
                    |> Expect.all "should have snippet" (fun output ->
                        let actual = output :?> SnippetEntry
                        actual = expected)
                }

                test "when snippet file is invalid" {
                    use tmp = new TempFile(".snippet-predictor.json", """{"Snippets": [}""")

                    let cmdlet = GetSnippetCommandForTest(tmp.GetSnippetPath |> Some)
                    cmdlet.Test() |> ignore

                    let expected = """{"Snippets": [}""" |> normalizeNewlines

                    tmp.GetSnippetContent()
                    |> Expect.equal "shouldn't add the snippet to snippet file" expected

                    cmdlet.Runtime.Errors |> Expect.isNonEmpty "should have error"

                    let expected =
                        ErrorRecord(
                            Exception(
                                "'An error occurred while parsing .snippet-predictor.json': '}' is an invalid start of a value. Path: $ | LineNumber: 0 | BytePositionInLine: 14."
                            ),
                            "",
                            ErrorCategory.InvalidData,
                            null
                        )

                    cmdlet.Runtime.Errors
                    |> Expect.all "should have error" (assertErrorRecord expected)
                }
            ]

    type RemoveSnippetCommandForTest(getSnippetPath) =
        inherit RemoveSnippetCommand()

        override __.GetSnippetPath() =
            match getSnippetPath with
            | Some f -> f ()
            | None -> base.GetSnippetPath()

        member val Runtime = Mock.CommandRuntime()

        // NOTE: PSCmdlet cannot invoke directly. So, use this method for testing.
        member __.Test() =
            __.CommandRuntime <- __.Runtime
            __.BeginProcessing()
            __.ProcessRecord()
            __.EndProcessing()

    [<Tests>]
    let tests_RemoveSnippet =
        testList
            "RemoveSnippet"
            [

                test "when snippet file is valid" {
                    use tmp =
                        new TempFile(
                            ".snippet-predictor.json",
                            """{"Snippets": [{"Snippet": "Remove-Snippet", "Tooltip": "remove snippet", "Group": "test"}]}"""
                        )

                    let cmdlet = RemoveSnippetCommandForTest(tmp.GetSnippetPath |> Some)
                    cmdlet.Snippet <- "Remove-Snippet"
                    cmdlet.Test() |> ignore

                    let expected =
                        """{
  "SearchCaseSensitive": false,
  "PredictOnlyWithIdentifier": false,
  "Snippets": []
}"""
                        |> normalizeNewlines

                    tmp.GetSnippetContent()
                    |> normalizeNewlines
                    |> Expect.equal "should remove the snippet from snippet file" expected
                }

                test "when snippet file is invalid" {
                    use tmp = new TempFile(".snippet-predictor.json", """{"Snippets": [}""")

                    let cmdlet = RemoveSnippetCommandForTest(tmp.GetSnippetPath |> Some)
                    cmdlet.Test() |> ignore

                    let expected = """{"Snippets": [}""" |> normalizeNewlines

                    tmp.GetSnippetContent()
                    |> Expect.equal "shouldn't remove the snippet from snippet file" expected

                    cmdlet.Runtime.Errors |> Expect.isNonEmpty "should have error"

                    let expected =
                        ErrorRecord(
                            Exception(
                                "'An error occurred while parsing .snippet-predictor.json': '}' is an invalid start of a value. Path: $ | LineNumber: 0 | BytePositionInLine: 14."
                            ),
                            "",
                            ErrorCategory.InvalidData,
                            null
                        )

                    cmdlet.Runtime.Errors
                    |> Expect.all "should have error" (assertErrorRecord expected)
                }
            ]

    [<Tests>]
    let tests_defaultMethods =
        testList
            "call default methods"
            [

                test "run successfully" {
                    use tmp = new TempFile(".snippet-predictor.json", """{"Snippets": []}""")
                    use _ = new EnvironmentVariable(tmp.GetSnippetDirectoryPath())

                    let snippet = "Add-Snippet 'echo test'"
                    let cmdlet = AddSnippetCommandForTest(None)
                    cmdlet.Snippet <- snippet
                    cmdlet.Tooltip <- "add snippet"
                    cmdlet.Group <- [| "test" |]
                    cmdlet.Test() |> ignore

                    let cmdlet = GetSnippetCommandForTest(None)
                    cmdlet.Test() |> ignore
                    cmdlet.Runtime.Errors |> Expect.isEmpty "get should have no error"
                    cmdlet.Runtime.Output |> Expect.hasLength "should have one snippet" 1
                    let actual = cmdlet.Runtime.Output |> List.head :?> SnippetEntry

                    actual.Snippet |> Expect.equal "should have correct snippet" snippet
                    actual.Tooltip |> Expect.equal "should have correct tooltip" "add snippet"
                    actual.Group |> Expect.equal "should have correct group" [| "test" |]

                    let cmdlet = RemoveSnippetCommandForTest(None)
                    cmdlet.Snippet <- snippet
                    cmdlet.Test() |> ignore

                    let cmdlet = GetSnippetCommandForTest(None)
                    cmdlet.Test() |> ignore
                    cmdlet.Runtime.Errors |> Expect.isEmpty "get should have no error"
                    cmdlet.Runtime.Output |> Expect.hasLength "should have no snippet" 0
                }

            ]


module SnippetPredictorInitialization =
    open System.Management.Automation.Subsystem

    let createMockModule () =
        use ps =
            PowerShell.Create().AddScript("New-Module -Name MockModule -ScriptBlock { function TestFunc {} }")

        let results = ps.Invoke<PSModuleInfo>()

        if results.Count = 0 then
            failwith "No module created"
        else
            results[0]

    let getSnippetPredictorSubsystem () =
        SubsystemManager.GetAllSubsystemInfo()
        |> Seq.filter (fun x -> x.Kind = SubsystemKind.CommandPredictor)
        |> Seq.collect _.Implementations
        |> Seq.filter (fun x -> x.Name = Noun.snippet)
        |> Seq.tryHead

    [<Tests>]
    let tests_Init =
        testList
            "Init"
            [

                test "run" {
                    use tmp =
                        new TempFile(".snippet-predictor.json", """{"Snippets": [{"Snippet":"echo history"}]}""")

                    use _ = new EnvironmentVariable(tmp.GetSnippetDirectoryPath())
                    let subsystem = Init()

                    Integration.isRegisteredSnippet "echo history"
                    |> Expect.isFalse "should not match before import"

                    (subsystem :> IModuleAssemblyInitializer).OnImport()

                    (fun () -> Integration.isRegisteredSnippet "echo history")
                    |> expectEventually "should load config before checking registered predictor integration"

                    Integration.isRegisteredSnippet "echo history"
                    |> Expect.isTrue "should match a registered snippet"

                    Integration.isRegisteredSnippet "ECHO history"
                    |> Expect.isFalse "should use ordinal case-sensitive matching"

                    let predictor = getSnippetPredictorSubsystem ()
                    let predictor = predictor |> Expect.wantSome "should have Snippet predictor"

                    predictor.Description
                    |> Expect.equal "Description" "A predictor that suggests a snippet based on the input."

                    predictor.Id
                    |> Expect.equal "Id" (Guid.Parse("f6dbcf05-2f90-4c47-b40e-6a4cec337cc1"))

                    Integration.getCompletionTexts ":unsupported"
                    |> Expect.isEmpty "should use the registered predictor integration"

                    Integration.getExactIdentifierSnippetTexts ":unsupported"
                    |> Expect.isEmpty "should use the registered predictor integration"

                    Integration.isUnknownGroupIdentifier ":unsupported"
                    |> Expect.isTrue "should use the registered predictor integration"

                    (subsystem :> IModuleAssemblyCleanup).OnRemove(createMockModule ())

                    let predictor = getSnippetPredictorSubsystem ()
                    predictor |> Expect.isNone "should remove Snippet predictor"

                    Integration.getCompletionTexts ":snp Echo"
                    |> Expect.isEmpty "should clear the predictor integration"

                    Integration.getExactIdentifierSnippetTexts ":snp"
                    |> Expect.isEmpty "should clear the predictor integration"

                    Integration.isUnknownGroupIdentifier ":unsupported"
                    |> Expect.isFalse "should clear the predictor integration"

                    Integration.isRegisteredSnippet "echo history"
                    |> Expect.isFalse "should clear registered snippet matching"
                }

            ]

module SnippetPredictor =
    open System.Management.Automation.Subsystem.Prediction
    open System.Threading

    let getSnippetPath (path: string) =
        let directory = Path.GetDirectoryName(path)

        (nullArgCheck "directory" directory, path)

    type SnippetPredictorForTest(path) =
        inherit SnippetPredictor("f6dbcf05-2f90-4c47-b40e-6a4cec337cc1", fun () -> getSnippetPath path)

    [<Tests>]
    let tests_SnippetPredictor =
        testList
            "SnippetPredictor"
            [

                test "GetSuggestion" {
                    use predictorForTest =
                        new SnippetPredictorForTest(testAssetPath ".snippet-predictor-valid.json")

                    let predictor = predictorForTest :> ICommandPredictor

                    let client = PredictionClient("test", PredictionClientKind.Terminal)

                    (fun () -> predictorForTest.GetCompletionTexts(":group Ex").Length > 0)
                    |> expectEventually "should load fixture before requesting suggestions"

                    let suggestionEntries =
                        predictor.GetSuggestion(client, PredictionContext.Create(":group Ex"), CancellationToken.None)
                        |> _.SuggestionEntries
                        |> Option.ofObj
                        |> Expect.wantSome "should provide suggestions for matching input"


                    suggestionEntries
                    |> Expect.isNonEmpty "should provide suggestions for matching input"

                    suggestionEntries
                    |> Expect.all "should provide suggestions for matching input" (fun entry ->
                        entry.SuggestionText = "echo 'example'"
                        && entry.ToolTip = "[group]example  tooltip")

                    predictor.GetSuggestion(client, PredictionContext.Create(":test"), CancellationToken.None)
                    |> _.SuggestionEntries
                    |> Expect.isNull "should not provide suggestions when no match is found"

                }

                test "GetSuggestion with case sensitivity" {
                    use predictorForTest =
                        new SnippetPredictorForTest(testAssetPath ".snippet-predictor-valid-case-sensitive.json")

                    let predictor = predictorForTest :> ICommandPredictor

                    let client = PredictionClient("test", PredictionClientKind.Terminal)

                    (fun () -> predictorForTest.GetExactIdentifierSnippetTexts(":snp").Length = 2)
                    |> expectEventually "should load fixture before requesting suggestions"

                    let suggestionEntries =
                        predictor.GetSuggestion(client, PredictionContext.Create("ex"), CancellationToken.None)
                        |> _.SuggestionEntries
                        |> Option.ofObj
                        |> Expect.wantSome "should provide suggestions for matching input"

                    suggestionEntries
                    |> Expect.isNonEmpty "should provide suggestions for matching input"

                    suggestionEntries
                    |> Expect.all "should provide suggestions for matching input" (fun entry ->
                        entry.SuggestionText = "echo 'example'"
                        && entry.ToolTip = "[group]example  tooltip")

                    predictor.GetSuggestion(client, PredictionContext.Create(" Ex"), CancellationToken.None)
                    |> _.SuggestionEntries
                    |> Expect.isNull "should not provide suggestions when no match is found"

                }

                test "GetCompletionTexts" {
                    use predictor =
                        new SnippetPredictorForTest(testAssetPath ".snippet-predictor-valid.json")

                    (fun () -> predictor.GetCompletionTexts("    :snp Echo    ") = [| "echo 'example'" |])
                    |> expectEventually "should load fixture before checking completion texts"

                    predictor.GetCompletionTexts("    :snp Echo    ")
                    |> Expect.equal "should provide matching completion texts" [| "echo 'example'" |]

                    predictor.GetCompletionTexts("ls -")
                    |> Expect.isEmpty "should exclude ordinary command completion"

                    predictor.GetCompletionTexts(":tip example")
                    |> Expect.isEmpty "should exclude tooltip completion"

                    predictor.GetCompletionTexts(":group Echo")
                    |> Expect.equal "should provide matching group completion texts" [| "echo 'example'" |]

                    predictor.GetCompletionTexts(":g")
                    |> Expect.equal "should provide matching group identifiers" [| ":gr"; ":group" |]

                    predictor.GetCompletionTexts("x :")
                    |> Expect.isEmpty "should exclude a non-whitespace prefix"
                }

                test "GetExactIdentifierSnippetTexts" {
                    use predictor =
                        new SnippetPredictorForTest(testAssetPath ".snippet-predictor-valid.json")

                    (fun () -> predictor.GetExactIdentifierSnippetTexts("    :snp").Length = 3)
                    |> expectEventually "should load fixture before checking identifier snippets"

                    predictor.GetExactIdentifierSnippetTexts("    :snp")
                    |> Expect.equal
                        "should provide all snippets for the exact snippet identifier"
                        [| "echo 'example'"; "touch sample.txt"; "Write-Host gr" |]

                    predictor.GetExactIdentifierSnippetTexts(":group")
                    |> Expect.equal "should provide snippets for the exact group identifier" [| "echo 'example'" |]

                    predictor.GetExactIdentifierSnippetTexts(":group Echo")
                    |> Expect.isEmpty "should exclude snippet search input"
                }

                test "IsUnknownGroupIdentifier" {
                    use predictor =
                        new SnippetPredictorForTest(testAssetPath ".snippet-predictor-valid.json")

                    (fun () -> predictor.GetCompletionTexts(":g") = [| ":gr"; ":group" |])
                    |> expectEventually "should load fixture before checking unknown groups"

                    predictor.IsUnknownGroupIdentifier(":unknown")
                    |> Expect.isTrue "should identify an unknown group identifier"

                    predictor.IsUnknownGroupIdentifier(":group")
                    |> Expect.isFalse "should identify a configured group identifier"

                    predictor.IsUnknownGroupIdentifier(":group Echo")
                    |> Expect.isFalse "should exclude group-scoped input"
                }

                test "for coverage" {
                    use predictorForTest =
                        new SnippetPredictorForTest(testAssetPath ".snippet-predictor-valid.json")

                    let predictor = predictorForTest :> ICommandPredictor

                    let client = PredictionClient("test", PredictionClientKind.Terminal)

                    predictor.CanAcceptFeedback(client, PredictorFeedbackKind.SuggestionDisplayed)
                    |> Expect.isFalse "should not accept feedback"

                    predictor.OnSuggestionDisplayed(client, 0u, 0)
                    predictor.OnSuggestionAccepted(client, 0u, "test")
                    predictor.OnCommandLineAccepted(client, [||])
                    predictor.OnCommandLineExecuted(client, "tes", true)
                }

                test "snippet file is not found" {
                    use predictorForTest =
                        new SnippetPredictorForTest(testAssetPath ".snippet-predictor-not-found.json")

                    let predictor = predictorForTest :> ICommandPredictor

                    let client = PredictionClient("", PredictionClientKind.Terminal)

                    let result =
                        predictor.GetSuggestion(client, PredictionContext.Create(":group"), CancellationToken.None)

                    result.SuggestionEntries |> Expect.isNull "should provide no suggestions"

                }

            ]
