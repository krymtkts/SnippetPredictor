namespace SnippetPredictor

module Config =
    open System.Threading.Tasks

    [<Literal>]
    val snippetFilesName: string = ".snippet-predictor.json"

    [<Literal>]
    val environmentVariable: string = "SNIPPET_PREDICTOR_CONFIG"

    [<RequireQualifiedAccess; NoEquality; NoComparison>]
    type ConfigState =
        | Empty
        | Valid of config: SnippetConfig
        | Invalid of errorEntry: ErrorEntry

    val internal parseSnippets: (string -> ConfigState)

    val parseSnippetFile: path: string -> Task<ConfigState>

    val internal parseSnippetFileSync: path: string -> ConfigState

    val internal getSnippetPathWith:
        getEnvironmentVariable: (string -> string | null) -> getUserProfilePath: (unit -> string) -> string * string

    val getSnippetPath: unit -> string * string

    val storeConfig: getSnippetPath: (unit -> string) -> SnippetConfig -> Result<unit, string>
