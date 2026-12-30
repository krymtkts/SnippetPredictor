namespace SnippetPredictor

open System
open System.Collections.Generic
open System.Text.Json
open System.Text.Json.Serialization
open System.Text.RegularExpressions

module Noun =
    [<Literal>]
    let snippet = "Snippet"

module Nullable =
    let dispose (d: 'a | null when 'a :> IDisposable) =
        d
        |> function
            | null -> ()
            | p -> (p :> IDisposable).Dispose()

type internal SnippetConfigValidationException(message: string) =
    inherit JsonException(message)

    member _.Detail = message

module internal JsonProperties =
    let add (names: HashSet<string>) (name: string) =
        if not (names.Add name) then
            raise (SnippetConfigValidationException($"Duplicate property: {name}"))

// NOTE: A static let generates unreachable code, so this module is used instead for coverage.
module Group =
    [<Literal>]
    let pattern = @"\A[A-Za-z0-9]{1,12}\z"

    [<Literal>]
    // NOTE: Nine memberships keep the longest summarized tooltip prefix within 16 characters.
    let maxGroupsPerSnippet = 9

    let regex = Regex(pattern)

    let validate (value: string | null) : string | null =
        match value with
        | null -> null
        | value when regex.IsMatch(value) -> value
        | value ->
            SnippetConfigValidationException(sprintf "Group ID must contain 1 to 12 ASCII letters or digits: %s" value)
            |> raise

    let internal validateMembership (groups: string array | null) : string array | null =
        match groups with
        | null -> null
        | groups when groups.Length = 0 ->
            SnippetConfigValidationException("Group must contain at least one ID.") |> raise
        | groups when groups.Length > maxGroupsPerSnippet ->
            SnippetConfigValidationException($"A snippet cannot belong to more than {maxGroupsPerSnippet} groups.")
            |> raise
        | groups ->
            let identifiers = HashSet<string>(StringComparer.Ordinal)

            groups
            |> Array.iter (fun groupId ->
                if String.IsNullOrEmpty groupId then
                    SnippetConfigValidationException("Group IDs cannot be null or empty.") |> raise
                else
                    groupId |> validate |> ignore

                if not (identifiers.Add groupId) then
                    SnippetConfigValidationException($"Duplicate Group ID: {groupId}") |> raise)

            groups

    let private readJsonId (element: JsonElement) =
        element.GetString()
        |> function
            | null ->
                // NOTE: This branch narrows GetString's nullable result for the compiler.
                // NOTE: readJson checks ValueKind.String before calling this function.
                SnippetConfigValidationException("Group IDs cannot be null.") |> raise
            | groupId ->
                groupId |> validate |> ignore
                groupId

    let internal readJson (element: JsonElement) : string array | null =
        match element.ValueKind with
        | JsonValueKind.Null -> null
        | JsonValueKind.String -> [| readJsonId element |]
        | JsonValueKind.Array ->
            let groups = Array.zeroCreate<string>(element.GetArrayLength())
            let mutable index = 0

            for item in element.EnumerateArray() do
                if item.ValueKind <> JsonValueKind.String then
                    SnippetConfigValidationException("Group arrays can contain only string IDs.")
                    |> raise

                groups[index] <- readJsonId item
                index <- index + 1

            groups |> validateMembership
        | _ ->
            SnippetConfigValidationException("Group must be a string, an array of strings, or null.")
            |> raise

type GroupJsonConverter() =
    // NOTE: Nullable matches the Group property type; JsonIgnore omits null before Write.
    inherit JsonConverter<string array | null>()

    override _.Read(reader: byref<Utf8JsonReader>, _typeToConvert: Type, _options: JsonSerializerOptions) =
        use document = JsonDocument.ParseValue(&reader)
        document.RootElement |> Group.readJson

    override _.Write(writer: Utf8JsonWriter, value: string array | null, _options: JsonSerializerOptions) =
        match value |> Group.validateMembership with
        | null -> writer.WriteNullValue()
        | [| groupId |] -> writer.WriteStringValue groupId
        | groups ->
            writer.WriteStartArray()
            groups |> Array.iter (fun groupId -> writer.WriteStringValue groupId)
            writer.WriteEndArray()

[<Flags>]
type PredictionContexts =
    | IdentifierOnly = 0
    | Command = 1
    | Pipeline = 2

module PredictionContexts =
    let overlaps context contexts =
        contexts &&& context <> PredictionContexts.IdentifierOnly

    let isValid contexts =
        let supported = PredictionContexts.Command ||| PredictionContexts.Pipeline
        contexts &&& supported = contexts

module internal PredictionContextsJson =
    let invalid () =
        SnippetConfigValidationException(
            "PredictionContexts must be null, \"IdentifierOnly\", or a non-empty array containing only \"Command\" and \"Pipeline\"."
        )
        |> raise

    let read (element: JsonElement) =
        match element.ValueKind with
        | JsonValueKind.Null -> PredictionContexts.Command
        | JsonValueKind.String when
            String.Equals(element.GetString(), "IdentifierOnly", StringComparison.OrdinalIgnoreCase)
            ->
            PredictionContexts.IdentifierOnly
        | JsonValueKind.Array when element.GetArrayLength() > 0 ->
            let mutable contexts = PredictionContexts.IdentifierOnly

            for item in element.EnumerateArray() do
                let context =
                    match item.ValueKind with
                    | JsonValueKind.String ->
                        let name = item.GetString()

                        if String.Equals(name, "Command", StringComparison.OrdinalIgnoreCase) then
                            PredictionContexts.Command
                        elif String.Equals(name, "Pipeline", StringComparison.OrdinalIgnoreCase) then
                            PredictionContexts.Pipeline
                        else
                            invalid ()
                    | _ -> invalid ()

                if contexts |> PredictionContexts.overlaps context then
                    raise (SnippetConfigValidationException($"Duplicate value in PredictionContexts: {context}"))

                contexts <- contexts ||| context

            contexts
        | _ -> invalid ()

type PredictionContextsJsonConverter() =
    inherit JsonConverter<PredictionContexts>()

    override _.HandleNull = true

    override _.Read(reader: byref<Utf8JsonReader>, _typeToConvert: Type, _options: JsonSerializerOptions) =
        use document = JsonDocument.ParseValue(&reader)
        PredictionContextsJson.read document.RootElement

    override _.Write(writer: Utf8JsonWriter, value: PredictionContexts, _options: JsonSerializerOptions) =
        if value = PredictionContexts.IdentifierOnly then
            writer.WriteStringValue("IdentifierOnly")
        elif value |> PredictionContexts.isValid then
            writer.WriteStartArray()

            if value |> PredictionContexts.overlaps PredictionContexts.Command then
                writer.WriteStringValue("Command")

            if value |> PredictionContexts.overlaps PredictionContexts.Pipeline then
                writer.WriteStringValue("Pipeline")

            writer.WriteEndArray()
        else
            PredictionContextsJson.invalid ()

type SnippetEntry =
    {
        Snippet: string
        Tooltip: string
        [<JsonConverter(typeof<GroupJsonConverter>)>]
        [<JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)>]
        Group: string array | null
        [<JsonConverter(typeof<PredictionContextsJsonConverter>)>]
        PredictionContexts: PredictionContexts
    }

module internal SnippetEntries =
    let tryFindDuplicateText (entries: SnippetEntry seq) =
        let seen = HashSet<string>(StringComparer.Ordinal)

        entries
        |> Seq.tryPick (fun entry -> if seen.Add entry.Snippet then None else Some entry.Snippet)

type SnippetEntryJsonConverter() =
    inherit JsonConverter<SnippetEntry>()

    let invalid message =
        raise (SnippetConfigValidationException(message))

    let readString propertyName (element: JsonElement) =
        match element.ValueKind with
        | JsonValueKind.Null -> null
        | JsonValueKind.String -> element.GetString()
        | _ -> invalid $"The {propertyName} property must be a string or null."

    override _.HandleNull = true

    override _.Read(reader: byref<Utf8JsonReader>, _typeToConvert: Type, _options: JsonSerializerOptions) =
        match reader.TokenType with
        | JsonTokenType.Null -> invalid "Snippet entry cannot be null."
        | JsonTokenType.StartObject ->
            use document = JsonDocument.ParseValue(&reader)
            let mutable snippet: string | null = null
            let mutable tooltip = ""
            let mutable group: string array | null = null
            let mutable predictionContexts = PredictionContexts.Command
            let names = HashSet<string>(StringComparer.OrdinalIgnoreCase)

            for property in document.RootElement.EnumerateObject() do
                JsonProperties.add names property.Name

                if property.Name.Equals("Snippet", StringComparison.OrdinalIgnoreCase) then
                    snippet <- readString "Snippet" property.Value
                elif property.Name.Equals("Tooltip", StringComparison.OrdinalIgnoreCase) then
                    match readString "Tooltip" property.Value with
                    | null -> tooltip <- ""
                    | value -> tooltip <- value
                elif property.Name.Equals("Group", StringComparison.OrdinalIgnoreCase) then
                    group <- Group.readJson property.Value
                elif property.Name.Equals("PredictionContexts", StringComparison.OrdinalIgnoreCase) then
                    predictionContexts <- PredictionContextsJson.read property.Value

            match snippet with
            | null -> invalid "Snippet is required and cannot be empty or whitespace."
            | snippet when String.IsNullOrWhiteSpace snippet ->
                invalid "Snippet is required and cannot be empty or whitespace."
            | snippet ->
                {
                    Snippet = snippet
                    Tooltip = tooltip
                    Group = group
                    PredictionContexts = predictionContexts
                }
        | _ -> invalid "Snippet entry must be a JSON object."

    override _.Write(_writer: Utf8JsonWriter, _value: SnippetEntry, _options: JsonSerializerOptions) =
        NotSupportedException("SnippetEntryJsonConverter is only used for deserialization.")
        |> raise

type ErrorEntry = SnippetEntry

type SearchCaseSensitiveJsonConverter() =
    inherit JsonConverter<bool>()

    override _.Read(reader: byref<Utf8JsonReader>, _typeToConvert: Type, options: JsonSerializerOptions) =
        if reader.TokenType = JsonTokenType.Null then
            false
        else
            reader.GetBoolean()

    override _.Write(writer: Utf8JsonWriter, value: bool, options: JsonSerializerOptions) =
        value |> writer.WriteBooleanValue

type PredictOnlyWithIdentifierJsonConverter() =
    inherit JsonConverter<bool>()

    override _.Read(reader: byref<Utf8JsonReader>, _typeToConvert: Type, _options: JsonSerializerOptions) =
        if reader.TokenType = JsonTokenType.Null then
            false
        else
            reader.GetBoolean()

    override _.Write(writer: Utf8JsonWriter, value: bool, _options: JsonSerializerOptions) =
        value |> writer.WriteBooleanValue

type SnippetConfig =
    {
        [<JsonConverter(typeof<SearchCaseSensitiveJsonConverter>)>]
        SearchCaseSensitive: bool
        [<JsonConverter(typeof<PredictOnlyWithIdentifierJsonConverter>)>]
        PredictOnlyWithIdentifier: bool
        // NOTE: A property-level converter here must target the array, not one SnippetEntry item.
        // A type-level attribute would also affect serialization.
        Snippets: SnippetEntry array | null
    }

type internal SnippetConfigJsonConverter(options: JsonSerializerOptions) =
    inherit JsonConverter<SnippetConfig>()

    let readOptions = JsonSerializerOptions(options)

    do readOptions.Converters.Add(SnippetEntryJsonConverter())

    override _.Read(reader: byref<Utf8JsonReader>, _typeToConvert: Type, _options: JsonSerializerOptions) =
        use document = JsonDocument.ParseValue(&reader)
        let root = document.RootElement

        if root.ValueKind = JsonValueKind.Object then
            let names = HashSet<string>(StringComparer.OrdinalIgnoreCase)

            for property in root.EnumerateObject() do
                JsonProperties.add names property.Name

        JsonSerializer.Deserialize<SnippetConfig>(root, readOptions)
        |> function
            | null -> null
            | config ->
                match config.Snippets with
                | null -> config
                | snippets ->
                    match SnippetEntries.tryFindDuplicateText snippets with
                    | Some snippet -> raise (SnippetConfigValidationException($"Duplicate snippet text: {snippet}"))
                    | None -> config

    override _.Write(_writer: Utf8JsonWriter, _value: SnippetConfig, _options: JsonSerializerOptions) =
        NotSupportedException("SnippetConfigJsonConverter is only used for deserialization.")
        |> raise
