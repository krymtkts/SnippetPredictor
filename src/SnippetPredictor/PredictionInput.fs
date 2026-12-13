namespace SnippetPredictor

module PredictionInput =
    open System
    open System.Management.Automation.Language
    open System.Management.Automation.Subsystem.Prediction

    [<TailCall>]
    let rec private isWhitespace (input: string) position finish =
        if position >= finish then
            true
        elif Char.IsWhiteSpace(input[position]) then
            isWhitespace input (position + 1) finish
        else
            false

    [<TailCall>]
    let rec private containsBody
        (clauses: Collections.ObjectModel.ReadOnlyCollection<'condition * StatementBlockAst>)
        body
        index
        =
        if index >= clauses.Count then
            false
        else
            let _, candidate = clauses[index]
            candidate = body || containsBody clauses body (index + 1)

    [<TailCall>]
    let rec private firstToken (context: PredictionContext) (error: ErrorStatementAst) index =
        if index >= context.InputTokens.Count then
            TokenKind.Unknown
        elif context.InputTokens[index].Extent.StartOffset = error.Extent.StartOffset then
            context.InputTokens[index].Kind
        else
            firstToken context error (index + 1)

    [<TailCall>]
    let rec private containsAst (nodes: Collections.Generic.IReadOnlyList<Ast>) (body: Ast) index =
        index < nodes.Count
        && (nodes[index] = body || containsAst nodes body (index + 1))

    let private recoveryBody (context: PredictionContext) (error: ErrorStatementAst) body =
        let kind =
            match error.Kind with
            | null -> firstToken context error 0
            | token -> token.Kind

        let contains (nodes: Collections.Generic.IReadOnlyList<Ast> | null) =
            match nodes with
            | null -> false
            | nodes -> containsAst nodes body 0

        match kind with
        | TokenKind.Try
        | TokenKind.Do -> contains error.NestedAst
        | TokenKind.Switch -> contains error.Bodies
        | _ -> false

    let private isStatementBody context (body: StatementBlockAst) =
        match body.Parent with
        | :? IfStatementAst as statement -> statement.ElseClause = body || containsBody statement.Clauses body 0
        | :? LoopStatementAst as statement -> statement.Body = body
        | :? TryStatementAst as statement -> statement.Body = body || statement.Finally = body
        | :? CatchClauseAst as clause -> clause.Body = body
        | :? TrapStatementAst as statement -> statement.Body = body
        | :? SwitchStatementAst as statement -> statement.Default = body || containsBody statement.Clauses body 0
        | :? ErrorStatementAst as error -> recoveryBody context error body
        | _ -> false

    [<TailCall>]
    let rec private previousToken
        (tokens: Collections.Generic.IReadOnlyList<Token>)
        (expression: ScriptBlockExpressionAst)
        index
        kind
        =
        if
            index >= tokens.Count
            || tokens[index].Extent.StartOffset >= expression.Extent.StartOffset
        then
            kind
        else
            let next =
                match tokens[index].Kind with
                | TokenKind.Comment
                | TokenKind.NewLine -> kind
                | next -> next

            previousToken tokens expression (index + 1) next

    let private isScriptExpression (context: PredictionContext) (expression: ScriptBlockExpressionAst) =
        match expression.Parent with
        | :? CommandAst -> true
        | :? CommandExpressionAst ->
            let tokens = context.InputTokens

            match previousToken tokens expression 0 TokenKind.Unknown with
            | TokenKind.If
            | TokenKind.For
            | TokenKind.Foreach
            | TokenKind.While
            | TokenKind.Switch -> false
            | _ -> true
        | _ -> false

    [<TailCall>]
    let rec private hasScriptParents (context: PredictionContext) (node: Ast | null) =
        match node with
        | null -> false
        | node when node = context.InputAst -> true
        | node ->
            match node with
            | :? ScriptBlockAst ->
                match node.Parent with
                | :? ScriptBlockExpressionAst
                | :? FunctionDefinitionAst -> hasScriptParents context node.Parent
                | _ -> false
            | :? ScriptBlockExpressionAst as expression ->
                isScriptExpression context expression && hasScriptParents context node.Parent
            | :? StatementBlockAst as body -> isStatementBody context body && hasScriptParents context node.Parent
            | :? NamedBlockAst -> hasScriptParents context node.Parent
            | :? PipelineAst
            | :? CommandAst -> hasScriptParents context node.Parent
            | :? FunctionDefinitionAst as definition when not definition.IsWorkflow ->
                hasScriptParents context node.Parent
            | :? CommandExpressionAst ->
                match node.Parent with
                | :? PipelineAst
                | :? AssignmentStatementAst -> hasScriptParents context node.Parent
                | _ -> false
            | :? AssignmentStatementAst
            | :? IfStatementAst
            | :? LoopStatementAst
            | :? TryStatementAst
            | :? CatchClauseAst
            | :? TrapStatementAst
            | :? SwitchStatementAst
            | :? ErrorStatementAst -> hasScriptParents context node.Parent
            | _ -> false

    let private isTerminalCommand (context: PredictionContext) (command: CommandAst) =
        let isSupportedBlock (block: NamedBlockAst) =
            match block.Parent with
            | :? ScriptBlockAst as script -> hasScriptParents context script
            | _ -> false

        match command.Parent with
        | :? PipelineAst as pipeline ->
            match pipeline.Parent with
            | :? NamedBlockAst as block ->
                isSupportedBlock block
                && block.Statements.Count > 0
                && block.Statements[block.Statements.Count - 1] = pipeline
                && pipeline.PipelineElements[pipeline.PipelineElements.Count - 1] = command
            | :? StatementBlockAst as block ->
                block.Statements.Count > 0
                && block.Statements[block.Statements.Count - 1] = pipeline
                && pipeline.PipelineElements[pipeline.PipelineElements.Count - 1] = command
                && hasScriptParents context block
            | _ -> false
        | _ -> false

    [<TailCall>]
    let rec private hasNestedExpression
        (elements: Collections.ObjectModel.ReadOnlyCollection<CommandElementAst>)
        index
        =
        if index >= elements.Count then
            false
        else
            match elements[index] with
            | :? ScriptBlockExpressionAst
            | :? SubExpressionAst -> true
            | _ -> hasNestedExpression elements (index + 1)

    [<TailCall>]
    let rec private findLastCommand (relatedAsts: Collections.Generic.IReadOnlyList<Ast>) index candidate =
        if index >= relatedAsts.Count then
            candidate
        else
            let next =
                match relatedAsts[index] with
                | :? CommandAst as command ->
                    match candidate with
                    | ValueSome(previous: CommandAst) when previous.Extent.StartOffset >= command.Extent.StartOffset ->
                        candidate
                    | _ -> ValueSome command
                | _ -> candidate

            findLastCommand relatedAsts (index + 1) next

    let tryCommandRange (context: PredictionContext) =
        let candidate = findLastCommand context.RelatedAsts 0 ValueNone
        let input = context.InputAst.Extent.Text

        match candidate with
        | ValueSome command when
            not (isWhitespace input 0 command.Extent.StartOffset)
            && isTerminalCommand context command
            && command.Redirections.Count = 0
            && command.InvocationOperator = TokenKind.Unknown
            && not (hasNestedExpression command.CommandElements 0)
            && (match context.TokenAtCursor with
                | null -> true
                | token -> token.TokenFlags &&& TokenFlags.TokenInError = TokenFlags.None)
            && isWhitespace input command.Extent.EndOffset input.Length
            ->
            match command.CommandElements[0] with
            | :? StringConstantExpressionAst as name when name.StringConstantType = StringConstantType.BareWord ->
                if name.Value.StartsWith(":", StringComparison.Ordinal) then
                    ValueNone
                else
                    let predictionContext =
                        match command.Parent with
                        | :? PipelineAst as pipeline when pipeline.PipelineElements.Count > 1 ->
                            PredictionContexts.Pipeline
                        | _ -> PredictionContexts.Command

                    ValueSome(
                        struct (command.Extent.StartOffset, input.Length - command.Extent.StartOffset, predictionContext)
                    )
            | _ -> ValueNone
        | _ -> ValueNone
