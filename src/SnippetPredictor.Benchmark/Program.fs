namespace SnippetPredictorBenchmark

open System
open System.Diagnostics
open System.IO
open System.Management.Automation.Subsystem.Prediction
open System.Text.Json
open System.Threading
open BenchmarkDotNet.Attributes
open BenchmarkDotNet.Configs
open BenchmarkDotNet.Filters
open BenchmarkDotNet.Running
open SnippetPredictor

type Scenario =
    | Mixed = 0
    | NoMatch = 1
    | Long = 2
    | Repeated = 3
    | Unicode = 4
    | EmptyQuery = 5
    | Snp = 6
    | Group = 7
    | Tooltip = 8
    | Sparse = 9
    | InternalTail = 10
    | MiddleInternalTail = 11
    | InitialTail = 12
    | AlternatingRepeated = 13
    | AlternatingInternalTail = 14
    | AlternatingMiddleTail = 15
    | DistinctMatches = 21
    | MultiMembership = 22
    | LiteralKeywords = 16
    | DistributedKeywords = 17
    | MissingLastKeyword = 18
    | MissingFirstKeyword = 19
    | DistinctDistributedKeywords = 20

module private KeywordQuery =
    let tryGet =
        function
        | Scenario.LiteralKeywords
        | Scenario.DistributedKeywords
        | Scenario.DistinctDistributedKeywords -> Some "log graph"
        | Scenario.MissingLastKeyword -> Some "log graph missing"
        | Scenario.MissingFirstKeyword -> Some "missing log graph"
        | _ -> None

    let expectedCount count =
        function
        | Scenario.LiteralKeywords -> count / 5
        | Scenario.DistributedKeywords
        | Scenario.DistinctDistributedKeywords -> count * 4 / 5
        | _ -> 0

type Fixture(count: int, scenario: Scenario, groupPercent: int option) =
    let directory = Directory.CreateTempSubdirectory("SnippetPredictor.Benchmark.")
    let path = Path.Combine(directory.FullName, ".snippet-predictor.json")
    let client = PredictionClient("benchmark", PredictionClientKind.Terminal)

    let input =
        match scenario with
        | Scenario.NoMatch -> "missing"
        | Scenario.EmptyQuery -> ":snp"
        | Scenario.Snp -> ":snp git"
        | Scenario.Group -> ":git git"
        | Scenario.MultiMembership -> ":git git"
        | Scenario.Tooltip -> ":tip git"
        | _ ->
            match KeywordQuery.tryGet scenario with
            | Some query -> $":snp {query}"
            | None -> "git"

    let context = PredictionContext.Create(input)

    let multiMembershipGroupIds =
        [| "git"; "g1"; "g2"; "g3"; "g4"; "g5"; "g6"; "g7"; "g8" |]

    let otherGroupIds = [| "other" |]

    let entries, cache, predictor =
        try
            let samples =
                match scenario with
                | Scenario.Long -> [| String.replicate 1000 "x" + " git" |]
                | Scenario.Repeated -> [| String.replicate 100 "digit " + "git" |]
                | Scenario.InternalTail -> [| "digit" + String.replicate 10000 "x" |]
                | Scenario.MiddleInternalTail -> [| "digit digit digit" + String.replicate 10000 "x" |]
                | Scenario.InitialTail -> [| "digit digit digit" + String.replicate 10000 "g" |]
                | Scenario.AlternatingRepeated -> [| String.replicate 50 "digit DIGIT " + "GIT" |]
                | Scenario.AlternatingInternalTail ->
                    [| String.replicate 50 "digit DIGIT " + String.replicate 10000 "x" |]
                | Scenario.AlternatingMiddleTail ->
                    [|
                        String.replicate 25 "digit DIGIT "
                        + "GIT "
                        + String.replicate 25 "digit DIGIT "
                        + String.replicate 10000 "x"
                    |]
                | Scenario.Unicode -> [| "égit"; "\U00010400git"; "a\u0301git"; "\U0001F600git"; "git" |]
                | Scenario.LiteralKeywords -> [| "git log graph"; "unrelated"; "git status"; "git diff"; "git show" |]
                | Scenario.DistributedKeywords
                | Scenario.DistinctDistributedKeywords
                | Scenario.MissingFirstKeyword
                | Scenario.MissingLastKeyword ->
                    [|
                        "git log graph"
                        "git log --graph"
                        "graph log"
                        "git log --oneline --graph"
                        "unrelated"
                    |]
                | _ -> [| "git"; "git status"; "Write-Host git"; "digit"; "unrelated" |]

            let entries
                : {|
                    Snippet: string
                    Tooltip: string
                    Group: string array | null
                |} array =
                Array.init count (fun index ->
                    let text =
                        if scenario = Scenario.Sparse then
                            if index = count - 1 then "git" else "unrelated"
                        else
                            samples[index % samples.Length]

                    {|
                        Snippet = $"{text} # {index}"
                        Tooltip =
                            if
                                scenario = Scenario.InternalTail
                                || scenario = Scenario.MiddleInternalTail
                                || scenario = Scenario.InitialTail
                                || scenario = Scenario.AlternatingInternalTail
                                || scenario = Scenario.AlternatingMiddleTail
                            then
                                "internal match"
                            else
                                samples[(index + 1) % samples.Length]
                        Group =
                            match scenario, groupPercent with
                            | Scenario.Group, Some percent ->
                                if index < count * percent / 100 then [| "git" |] else null
                            | Scenario.MultiMembership, _ ->
                                if index % 2 = 0 then
                                    multiMembershipGroupIds
                                else
                                    otherGroupIds
                            | _ -> if index % 2 = 0 then [| "git" |] else [| "other" |]
                    |})

            File.WriteAllText(path, JsonSerializer.Serialize({| Snippets = entries |}))
            let cache = new Suggestion.Cache()

            try
                let predictor =
                    new SnippetPredictor(Guid.NewGuid().ToString(), fun () -> directory.FullName, path)

                entries, cache, predictor
            with _ ->
                (cache :> IDisposable).Dispose()
                reraise ()
        with _ ->
            directory.Delete(true)
            reraise ()

    let dispose () =
        try
            (predictor :> IDisposable).Dispose()
        finally
            try
                (cache :> IDisposable).Dispose()
            finally
                directory.Delete(true)

    let ready () =
        cache.getCompletionTexts(":snp").Length = count
        && predictor.GetCompletionTexts(":snp").Length = count

    let waitUntilReady () =
        let stopwatch = Stopwatch.StartNew()

        while not (ready ()) && stopwatch.ElapsedMilliseconds < 10000L do
            Thread.Sleep 20

        if not (ready ()) then
            invalidOp "Benchmark configuration did not finish loading."

    let validateMemberships () =
        if scenario = Scenario.MultiMembership then
            let expectedGroupIds = Array.append multiMembershipGroupIds otherGroupIds

            let hasExpectedMemberships =
                entries
                |> Array.mapi (fun index entry ->
                    let expectedMembershipCount =
                        if index % 2 = 0 then multiMembershipGroupIds.Length else 1

                    match entry.Group with
                    | null -> false
                    | groupIds ->
                        groupIds.Length = expectedMembershipCount
                        && (groupIds |> Array.distinct |> Array.length) = groupIds.Length
                        && Array.contains "git" groupIds = (index % 2 = 0))
                |> Array.forall id

            let actualGroupIds =
                entries
                |> Array.collect (fun entry ->
                    match entry.Group with
                    | null -> Array.empty
                    | groupIds -> groupIds)
                |> Array.distinct

            let hasExpectedGroupIds =
                actualGroupIds.Length = expectedGroupIds.Length
                && (expectedGroupIds
                    |> Array.forall (fun groupId -> Array.contains groupId actualGroupIds))

            if not hasExpectedMemberships || not hasExpectedGroupIds then
                invalidOp "Multi-membership fixture has unexpected Group assignments."

    let getPredictedCount candidateInput =
        let candidateContext = PredictionContext.Create(candidateInput)

        let predicted =
            (predictor :> ICommandPredictor).GetSuggestion(client, candidateContext, CancellationToken.None)

        match predicted.SuggestionEntries with
        | null -> 0
        | entries -> entries.Count

    let validateCandidates () =
        let query =
            if scenario = Scenario.EmptyQuery then
                ""
            elif scenario = Scenario.NoMatch then
                "missing"
            else
                KeywordQuery.tryGet scenario |> Option.defaultValue "git"

        let groupFiltered = scenario = Scenario.Group || scenario = Scenario.MultiMembership

        let expected =
            match KeywordQuery.tryGet scenario with
            | Some _ -> KeywordQuery.expectedCount count scenario
            | None ->
                entries
                |> Array.filter (fun entry ->
                    let text =
                        if scenario = Scenario.Tooltip then
                            entry.Tooltip
                        else
                            entry.Snippet

                    let belongsToGroup =
                        match entry.Group with
                        | null -> false
                        | groups -> Array.contains "git" groups

                    (not groupFiltered || belongsToGroup)
                    && text.Contains(query, StringComparison.OrdinalIgnoreCase))
                |> Array.length

        let cached = cache.getPredictiveSuggestions input
        let predictedCount = getPredictedCount input

        let expectedPredictions = min expected 50

        if cached.Count <> expectedPredictions || predictedCount <> expectedPredictions then
            invalidOp "Benchmark fixture returned an unexpected number of candidates."

    let validateAdditionalGroupQuery () =
        if scenario = Scenario.MultiMembership then
            let additionalGroupInput = ":g8 git"
            let cached = cache.getPredictiveSuggestions additionalGroupInput
            let predictedCount = getPredictedCount additionalGroupInput

            if cached.Count <> 50 || predictedCount <> 50 then
                invalidOp "Multi-membership fixture did not return candidates for every Group."

    do
        try
            cache.load (fun () -> directory.FullName, path)
            waitUntilReady ()
            validateMemberships ()
            validateCandidates ()
            validateAdditionalGroupQuery ()
        with _ ->
            dispose ()
            reraise ()

    member _.CacheSuggestions() = cache.getPredictiveSuggestions input

    member _.CacheSuggestions(input: string) = cache.getPredictiveSuggestions input

    member _.CompletionTexts(query: string) = cache.getCompletionTexts query

    member _.PredictorCompletionTexts(query: string) = predictor.GetCompletionTexts query

    member _.ExactIdentifierSnippetTexts(input: string) =
        cache.getExactIdentifierSnippetTexts input

    member _.PredictorSuggestions() =
        (predictor :> ICommandPredictor).GetSuggestion(client, context, CancellationToken.None)

    interface IDisposable with
        member _.Dispose() = dispose ()

[<MemoryDiagnoser>]
type GroupQueryBenchmarks() =
    let mutable fixture: Fixture option = None

    let getFixture () =
        match fixture with
        | Some value -> value
        | None -> invalidOp "Group benchmark fixture has not been initialized."

    [<Params(1000, 10000)>]
    member val Count = 1000 with get, set

    [<Params(10, 50, 100)>]
    member val GroupPercent = 10 with get, set

    [<GlobalSetup>]
    member this.Setup() =
        let value = new Fixture(this.Count, Scenario.Group, Some this.GroupPercent)
        let expected = this.Count * this.GroupPercent / 100 * 4 / 5
        let expectedGroupCount = this.Count * this.GroupPercent / 100

        if
            value.PredictorCompletionTexts(":git git").Length <> expected
            || value.PredictorCompletionTexts(":git").Length <> expectedGroupCount
            || value.ExactIdentifierSnippetTexts(":git").Length <> expectedGroupCount
        then
            (value :> IDisposable).Dispose()
            invalidOp "Group benchmark fixture returned an unexpected number of completions."

        fixture <- Some value

    [<GlobalCleanup>]
    member _.Cleanup() =
        fixture |> Option.iter (fun value -> (value :> IDisposable).Dispose())
        fixture <- None

    [<Benchmark>]
    member _.GetSuggestion() = (getFixture ()).PredictorSuggestions()

    [<Benchmark>]
    member _.GetCompletionTexts() =
        (getFixture ()).PredictorCompletionTexts(":git git")

    [<Benchmark>]
    member _.GetUnrankedSuggestions() =
        (getFixture ()).CacheSuggestions(":git")

    [<Benchmark>]
    member _.GetUnrankedCompletionTexts() =
        (getFixture ()).PredictorCompletionTexts(":git")

    [<Benchmark>]
    member _.GetExactIdentifierSnippetTexts() =
        (getFixture ()).ExactIdentifierSnippetTexts(":git")

[<MemoryDiagnoser>]
type PredictionBenchmarks() =
    let mutable fixture: Fixture option = None

    let getFixture () =
        match fixture with
        | Some value -> value
        | None -> invalidOp "Benchmark fixture has not been initialized."

    [<Params(1000, 10000)>]
    member val Count = 1000 with get, set

    [<ParamsAllValues>]
    member val Scenario = Scenario.Mixed with get, set

    [<GlobalSetup>]
    member this.Setup() =
        fixture <- Some(new Fixture(this.Count, this.Scenario, None))

    [<GlobalCleanup>]
    member _.Cleanup() =
        fixture |> Option.iter (fun value -> (value :> IDisposable).Dispose())
        fixture <- None

    [<Benchmark>]
    member _.CacheSuggestions() = (getFixture ()).CacheSuggestions()

    [<Benchmark>]
    member _.GetSuggestion() = (getFixture ()).PredictorSuggestions()

[<MemoryDiagnoser>]
type CompletionBenchmarks() =
    let mutable fixture: Fixture option = None
    let mutable input = ""

    [<Params(1000, 10000)>]
    member val Count = 1000 with get, set

    [<Params(":snp", ":other")>]
    member val Identifier = ":snp" with get, set

    [<Params(Scenario.EmptyQuery,
             Scenario.Mixed,
             Scenario.Sparse,
             Scenario.NoMatch,
             Scenario.LiteralKeywords,
             Scenario.DistributedKeywords,
             Scenario.MissingFirstKeyword,
             Scenario.MissingLastKeyword)>]
    member val Scenario = Scenario.Mixed with get, set

    [<GlobalSetup>]
    member this.Setup() =
        let count =
            if this.Identifier = ":snp" then
                this.Count
            else
                this.Count / 2

        let query, expected =
            match this.Scenario with
            | Scenario.EmptyQuery -> "", count
            | Scenario.Mixed -> " git", count * 4 / 5
            | Scenario.Sparse -> " git", 1
            | Scenario.NoMatch -> " missing", 0
            | scenario ->
                match KeywordQuery.tryGet scenario with
                | Some query -> $" {query}", KeywordQuery.expectedCount count scenario
                | None -> invalidOp "Unsupported completion scenario."

        input <- this.Identifier + query
        let value = new Fixture(this.Count, this.Scenario, None)

        if (value.CompletionTexts input).Length <> expected then
            (value :> IDisposable).Dispose()
            invalidOp "Unexpected completion count."

        fixture <- Some value

    [<GlobalCleanup>]
    member _.Cleanup() =
        fixture |> Option.iter (fun value -> (value :> IDisposable).Dispose())
        fixture <- None

    [<Benchmark>]
    member _.GetCompletionTexts() =
        match fixture with
        | Some value -> value.CompletionTexts input
        | None -> invalidOp "Benchmark fixture has not been initialized."

module Program =
    let private isRepresentative (benchmark: BenchmarkCase) =
        benchmark.Descriptor.WorkloadMethod.Name = "GetSuggestion"
        && benchmark.Parameters.Items
           |> Seq.exists (fun parameter -> parameter.Name = "Count" && unbox<int> parameter.Value = 10000)
        && benchmark.Parameters.Items
           |> Seq.exists (fun parameter ->
               parameter.Name = "Scenario"
               && match unbox<Scenario> parameter.Value with
                  | Scenario.Mixed
                  | Scenario.NoMatch
                  | Scenario.EmptyQuery
                  | Scenario.Group
                  | Scenario.MultiMembership
                  | Scenario.Repeated -> true
                  | _ -> false)

    [<EntryPoint>]
    let main args =
        let config = ManualConfig.Create(DefaultConfig.Instance)

        if args |> Array.contains "--representative" then
            config.AddFilter(SimpleFilter(isRepresentative)) |> ignore

        let args = args |> Array.filter (fun argument -> argument <> "--representative")

        let summaries =
            BenchmarkSwitcher.FromAssembly(typeof<PredictionBenchmarks>.Assembly).Run(args, config)
            |> Seq.toArray

        if
            summaries.Length = 0
            || summaries
               |> Array.exists (fun summary ->
                   summary.HasCriticalValidationErrors
                   || summary.Reports |> Seq.exists (fun report -> not report.Success))
        then
            1
        else
            0
