namespace SnippetPredictor

open System
open System.Diagnostics
open System.IO

[<AutoOpen>]
module internal Debug =
    open System.Runtime.CompilerServices
    open System.Runtime.InteropServices

    let private lockObj = new obj ()

    let private logPath =
        match Environment.GetEnvironmentVariable("SNIPPET_PREDICTOR_DEBUG_LOG") with
        | null -> None
        | path when Path.IsPathFullyQualified(path) -> Some path
        | _ -> None

    [<AbstractClass; Sealed>]
    type Logger =
        [<Conditional("DEBUG")>]
        static member LogFile
            (
                res: string list,
                [<Optional; DefaultParameterValue(""); CallerMemberName>] caller: string,
                [<CallerFilePath; Optional; DefaultParameterValue("")>] path: string,
                [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
            ) =

            match logPath with
            | None -> ()
            | Some logPath ->
                try
                    lock lockObj (fun () ->
                        use sw = new StreamWriter(logPath, true)

                        res
                        |> List.iter (
                            fprintfn
                                sw
                                "[%s] %s at %d %s <%A>"
                                (DateTimeOffset.Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz"))
                                path
                                line
                                caller
                        ))
                with
                | :? IOException
                | :? UnauthorizedAccessException
                | :? ArgumentException
                | :? NotSupportedException -> ()
