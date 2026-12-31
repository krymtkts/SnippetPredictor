[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseDeclaredVarsMoreThanAssignments', 'rankingConfigBytes',
    Justification = 'BeforeAll saves the fixture bytes that AfterAll restores.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseDeclaredVarsMoreThanAssignments', 'historyConfigBytes',
    Justification = 'BeforeAll saves the fixture bytes that AfterAll restores.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseDeclaredVarsMoreThanAssignments', 'historySetter',
    Justification = 'BeforeAll resolves the command that AfterEach uses to restore the history handler.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseDeclaredVarsMoreThanAssignments', 'originalHistoryHandler',
    Justification = 'BeforeEach captures the handler that It and AfterEach use.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseDeclaredVarsMoreThanAssignments', 'originalConfigPath',
    Justification = 'BeforeAll saves the configuration path that AfterAll restores.')]
[Diagnostics.CodeAnalysis.SuppressMessageAttribute('PSUseDeclaredVarsMoreThanAssignments', 'originalConfigBytes',
    Justification = 'BeforeAll saves the fixture bytes that AfterAll restores.')]
param ()

Describe 'SnippetPredictor' {
    Context 'SnippetPredictor module' {
        It 'Given the SnippetPredictor module, it should have a nonzero version' {
            $m = Get-Module 'SnippetPredictor'
            $m.Version | Should -Not -Be $null
        }
        It 'Given the SnippetPredictor module, it should have <Expected> commands' -TestCases @(
            @{ Expected = @('Add-Snippet', 'Get-Snippet', 'Remove-Snippet', 'Set-Snippet') }
        ) {
            $m = Get-Module 'SnippetPredictor'
            ($m.ExportedCmdlets).Values | Select-Object -ExpandProperty Name | Should -Eq $Expected
        }
        It 'Given the SnippetPredictor module, it should have <Expected> functions' -TestCases @(
            @{ Expected = @('Disable-SnippetPredictorKeyHandler', 'Enable-SnippetPredictorKeyHandler', 'New-SnippetPredictorKeyHandler') }
        ) {
            $m = Get-Module 'SnippetPredictor'
            ($m.ExportedFunctions).Values | Select-Object -ExpandProperty Name | Should -Eq $Expected
        }
        It 'Given <Action>, New-SnippetPredictorKeyHandler should return a scriptblock' -TestCases @(
            @{ Action = 'TabCompleteNext' }
            @{ Action = 'TabCompletePrevious' }
            @{ Action = 'NextSuggestion' }
            @{ Action = 'PreviousSuggestion' }
        ) {
            New-SnippetPredictorKeyHandler -Action $Action | Should -BeOfType ([scriptblock])
        }
        It 'Given <Action>, New-SnippetPredictorKeyHandler should return the fixed scriptblock' -TestCases @(
            @{ Action = 'TabCompleteNext' }
            @{ Action = 'TabCompletePrevious' }
            @{ Action = 'NextSuggestion' }
            @{ Action = 'PreviousSuggestion' }
        ) {
            $first = New-SnippetPredictorKeyHandler -Action $Action
            $second = New-SnippetPredictorKeyHandler -Action $Action

            [object]::ReferenceEquals($first, $second) | Should -BeTrue
        }
        It 'New-SnippetPredictorKeyHandler should return a different scriptblock for every action' {
            $actions = @(
                'TabCompleteNext'
                'TabCompletePrevious'
                'NextSuggestion'
                'PreviousSuggestion'
            )
            $handlers = $actions | ForEach-Object { New-SnippetPredictorKeyHandler -Action $_ }

            for ($left = 0; $left -lt $handlers.Count; $left++) {
                for ($right = $left + 1; $right -lt $handlers.Count; $right++) {
                    [object]::ReferenceEquals($handlers[$left], $handlers[$right]) | Should -BeFalse
                }
            }
        }
        It 'should emit a terminal bell for Visual BellStyle' {
            InModuleScope SnippetPredictor.PSReadLine {
                Mock Get-PSReadLineOption {
                    [pscustomobject]@{ BellStyle = 'Visual' }
                }

                $writer = [System.IO.StringWriter]::new()
                $originalWriter = [Console]::Out
                $output = $null
                try {
                    [Console]::SetOut($writer)
                    Invoke-SnippetPredictorDing
                    $output = $writer.ToString()
                }
                finally {
                    [Console]::SetOut($originalWriter)
                    $writer.Dispose()
                }

                $output | Should -Be ([string][char]7)
            }
        }
        It 'Given <Action>, the completion handler should return <CoreResult>' -TestCases @(
            @{ Action = 'TabCompleteNext'; ExpectedDirection = 1; CoreResult = $true }
            @{ Action = 'TabCompleteNext'; ExpectedDirection = 1; CoreResult = $false }
            @{ Action = 'TabCompletePrevious'; ExpectedDirection = -1; CoreResult = $true }
            @{ Action = 'TabCompletePrevious'; ExpectedDirection = -1; CoreResult = $false }
        ) {
            InModuleScope SnippetPredictor.PSReadLine -Parameters @{
                Action = $Action
                ExpectedDirection = $ExpectedDirection
                CoreResult = $CoreResult
            } {
                Mock Invoke-SnippetPredictorKeyHandler { $CoreResult }

                $handler = New-SnippetPredictorKeyHandler -Action $Action
                & $handler $null $null | Should -Be $CoreResult

                Should -Invoke Invoke-SnippetPredictorKeyHandler -Times 1 -Exactly -ParameterFilter {
                    $Direction -eq $ExpectedDirection
                }
            }
        }
        It 'Given <Action>, the prediction handler should return <CoreResult>' -TestCases @(
            @{ Action = 'NextSuggestion'; ExpectedDirection = 1; CoreResult = $true }
            @{ Action = 'NextSuggestion'; ExpectedDirection = 1; CoreResult = $false }
            @{ Action = 'PreviousSuggestion'; ExpectedDirection = -1; CoreResult = $true }
            @{ Action = 'PreviousSuggestion'; ExpectedDirection = -1; CoreResult = $false }
        ) {
            InModuleScope SnippetPredictor.PSReadLine -Parameters @{
                Action = $Action
                ExpectedDirection = $ExpectedDirection
                CoreResult = $CoreResult
            } {
                Mock Invoke-SnippetPredictorPredictionKeyHandler { $CoreResult }

                $handler = New-SnippetPredictorKeyHandler -Action $Action
                & $handler 'key' 'arg' | Should -Be $CoreResult

                Should -Invoke Invoke-SnippetPredictorPredictionKeyHandler -Times 1 -Exactly -ParameterFilter {
                    $Key -eq 'key' -and $Arg -eq 'arg' -and $Direction -eq $ExpectedDirection
                }
            }
        }
        Context 'Accept handler' {
            It 'should replace a complete identifier with its only matching snippet without accepting the line' {
                InModuleScope SnippetPredictor.PSReadLine {
                    Mock Get-SnippetPredictorBufferState {
                        [pscustomobject]@{ Line = ':fs'; Cursor = 3 }
                    }
                    Mock Get-SnippetPredictorAcceptCandidate {
                        [pscustomobject]@{
                            IsExactIdentifier = $true
                            Texts = @('Get-ChildItem')
                        }
                    }
                    Mock Invoke-SnippetPredictorReplace
                    Mock Invoke-SnippetPredictorNextSuggestion
                    Mock Invoke-SnippetPredictorAcceptLine

                    & $script:SnippetPredictorAcceptHandler 'accept-key' 'accept-arg'

                    Should -Invoke Get-SnippetPredictorAcceptCandidate -Times 1 -Exactly -ParameterFilter {
                        $Line -ceq ':fs'
                    }
                    Should -Invoke Invoke-SnippetPredictorReplace -Times 1 -Exactly -ParameterFilter {
                        $Start -eq 0 -and
                        $Length -eq 3 -and
                        $Replacement -ceq 'Get-ChildItem'
                    }
                    Should -Not -Invoke Invoke-SnippetPredictorNextSuggestion
                    Should -Not -Invoke Invoke-SnippetPredictorAcceptLine
                }
            }
            It 'should select the first prediction for a complete <Identifier> with multiple matching snippets' -TestCases @(
                @{ Identifier = ':snp' }
                @{ Identifier = ':group' }
            ) {
                InModuleScope SnippetPredictor.PSReadLine -Parameters @{ Identifier = $Identifier } {
                    Mock Get-SnippetPredictorBufferState {
                        [pscustomobject]@{ Line = $Identifier; Cursor = $Identifier.Length }
                    }
                    Mock Get-SnippetPredictorAcceptCandidate {
                        [pscustomobject]@{
                            IsExactIdentifier = $true
                            Texts = @('Get-ChildItem', 'Set-Location')
                        }
                    }
                    Mock Invoke-SnippetPredictorReplace
                    Mock Invoke-SnippetPredictorNextSuggestion
                    Mock Invoke-SnippetPredictorAcceptLine

                    & $script:SnippetPredictorAcceptHandler 'accept-key' 'accept-arg'

                    Should -Invoke Invoke-SnippetPredictorNextSuggestion -Times 1 -Exactly -ParameterFilter {
                        $Key -ceq 'accept-key' -and $Arg -ceq 'accept-arg'
                    }
                    Should -Not -Invoke Invoke-SnippetPredictorReplace
                    Should -Not -Invoke Invoke-SnippetPredictorAcceptLine
                }
            }
            It 'should replace an incomplete identifier with its only matching identifier without accepting the line' {
                InModuleScope SnippetPredictor.PSReadLine {
                    Mock Get-SnippetPredictorBufferState {
                        [pscustomobject]@{ Line = ':sn'; Cursor = 3 }
                    }
                    Mock Get-SnippetPredictorAcceptCandidate {
                        [pscustomobject]@{
                            IsExactIdentifier = $false
                            Texts = @(':snp')
                        }
                    }
                    Mock Invoke-SnippetPredictorReplace
                    Mock Invoke-SnippetPredictorNextSuggestion
                    Mock Invoke-SnippetPredictorAcceptLine

                    & $script:SnippetPredictorAcceptHandler 'accept-key' 'accept-arg'

                    Should -Invoke Invoke-SnippetPredictorReplace -Times 1 -Exactly -ParameterFilter {
                        $Start -eq 0 -and
                        $Length -eq 3 -and
                        $Replacement -ceq ':snp'
                    }
                    Should -Not -Invoke Invoke-SnippetPredictorNextSuggestion
                    Should -Not -Invoke Invoke-SnippetPredictorAcceptLine
                }
            }
            It 'should replace an incomplete identifier with the first matching identifier without accepting the line' {
                InModuleScope SnippetPredictor.PSReadLine {
                    Mock Get-SnippetPredictorBufferState {
                        [pscustomobject]@{ Line = ':s'; Cursor = 2 }
                    }
                    Mock Get-SnippetPredictorAcceptCandidate {
                        [pscustomobject]@{
                            IsExactIdentifier = $false
                            Texts = @(':shell', ':snp')
                        }
                    }
                    Mock Invoke-SnippetPredictorReplace
                    Mock Invoke-SnippetPredictorNextSuggestion
                    Mock Invoke-SnippetPredictorAcceptLine

                    & $script:SnippetPredictorAcceptHandler 'accept-key' 'accept-arg'

                    Should -Invoke Invoke-SnippetPredictorReplace -Times 1 -Exactly -ParameterFilter {
                        $Start -eq 0 -and
                        $Length -eq 2 -and
                        $Replacement -ceq ':shell'
                    }
                    Should -Not -Invoke Invoke-SnippetPredictorNextSuggestion
                    Should -Not -Invoke Invoke-SnippetPredictorAcceptLine
                }
            }
            It 'should accept the line when no candidate matches' {
                InModuleScope SnippetPredictor.PSReadLine {
                    Mock Get-SnippetPredictorBufferState {
                        [pscustomobject]@{ Line = ':tip'; Cursor = 4 }
                    }
                    Mock Get-SnippetPredictorAcceptCandidate {
                        [pscustomobject]@{
                            IsExactIdentifier = $false
                            Texts = @()
                        }
                    }
                    Mock Invoke-SnippetPredictorReplace
                    Mock Invoke-SnippetPredictorNextSuggestion
                    Mock Invoke-SnippetPredictorAcceptLine

                    & $script:SnippetPredictorAcceptHandler 'accept-key' 'accept-arg'

                    Should -Invoke Invoke-SnippetPredictorAcceptLine -Times 1 -Exactly -ParameterFilter {
                        $Key -ceq 'accept-key' -and $Arg -ceq 'accept-arg'
                    }
                    Should -Not -Invoke Invoke-SnippetPredictorReplace
                    Should -Not -Invoke Invoke-SnippetPredictorNextSuggestion
                }
            }
            It 'should ding and keep an unknown group identifier without accepting the line' {
                InModuleScope SnippetPredictor.PSReadLine {
                    Mock Get-SnippetPredictorBufferState {
                        [pscustomobject]@{ Line = ':unknown'; Cursor = 8 }
                    }
                    Mock Get-SnippetPredictorAcceptCandidate {
                        [pscustomobject]@{
                            IsExactIdentifier = $false
                            IsUnknownGroupIdentifier = $true
                            Texts = @()
                        }
                    }
                    Mock Invoke-SnippetPredictorDing
                    Mock Invoke-SnippetPredictorReplace
                    Mock Invoke-SnippetPredictorNextSuggestion
                    Mock Invoke-SnippetPredictorAcceptLine

                    & $script:SnippetPredictorAcceptHandler 'accept-key' 'accept-arg'

                    Should -Invoke Invoke-SnippetPredictorDing -Times 1 -Exactly
                    Should -Not -Invoke Invoke-SnippetPredictorReplace
                    Should -Not -Invoke Invoke-SnippetPredictorNextSuggestion
                    Should -Not -Invoke Invoke-SnippetPredictorAcceptLine
                }
            }
            It 'should accept an empty line without requesting candidates' {
                InModuleScope SnippetPredictor.PSReadLine {
                    Mock Get-SnippetPredictorBufferState {
                        [pscustomobject]@{ Line = ''; Cursor = 0 }
                    }
                    Mock Get-SnippetPredictorAcceptCandidate
                    Mock Invoke-SnippetPredictorReplace
                    Mock Invoke-SnippetPredictorNextSuggestion
                    Mock Invoke-SnippetPredictorAcceptLine

                    & $script:SnippetPredictorAcceptHandler 'accept-key' 'accept-arg'

                    Should -Not -Invoke Get-SnippetPredictorAcceptCandidate
                    Should -Invoke Invoke-SnippetPredictorAcceptLine -Times 1 -Exactly -ParameterFilter {
                        $Key -ceq 'accept-key' -and $Arg -ceq 'accept-arg'
                    }
                    Should -Not -Invoke Invoke-SnippetPredictorReplace
                    Should -Not -Invoke Invoke-SnippetPredictorNextSuggestion
                }
            }
            It 'should accept the line when the cursor is not at the end' {
                InModuleScope SnippetPredictor.PSReadLine {
                    Mock Get-SnippetPredictorBufferState {
                        [pscustomobject]@{ Line = ':snp'; Cursor = 2 }
                    }
                    Mock Get-SnippetPredictorAcceptCandidate
                    Mock Invoke-SnippetPredictorReplace
                    Mock Invoke-SnippetPredictorNextSuggestion
                    Mock Invoke-SnippetPredictorAcceptLine

                    & $script:SnippetPredictorAcceptHandler 'accept-key' 'accept-arg'

                    Should -Not -Invoke Get-SnippetPredictorAcceptCandidate
                    Should -Invoke Invoke-SnippetPredictorAcceptLine -Times 1 -Exactly -ParameterFilter {
                        $Key -ceq 'accept-key' -and $Arg -ceq 'accept-arg'
                    }
                    Should -Not -Invoke Invoke-SnippetPredictorReplace
                    Should -Not -Invoke Invoke-SnippetPredictorNextSuggestion
                }
            }
        }
        It 'New-SnippetPredictorKeyHandler help should contain an executable composition example' {
            $chord = 'Ctrl+Alt+d'
            $existing = Get-PSReadLineKeyHandler -Chord $chord -ErrorAction SilentlyContinue
            $existing | Should -BeNullOrEmpty
            if ($existing) {
                return
            }

            $registered = $false
            try {
                $helpPath = Join-Path $PSScriptRoot '../docs/SnippetPredictor/New-SnippetPredictorKeyHandler.md'
                $help = Import-MarkdownCommandHelp -Path $helpPath
                $examples = @($help.Examples | Where-Object Title -CEQ 'Example 2')
                $examples.Count | Should -Be 1

                $codeBlock = [regex]::Match(
                    $examples[0].Remarks,
                    '(?ms)^```powershell\r?\n(?<Code>.*?)\r?\n```'
                )
                $codeBlock.Success | Should -BeTrue

                $tokens = $null
                $parseErrors = $null
                [System.Management.Automation.Language.Parser]::ParseInput(
                    $codeBlock.Groups['Code'].Value,
                    [ref] $tokens,
                    [ref] $parseErrors
                ) | Out-Null
                $parseErrors | Should -BeNullOrEmpty

                . ([scriptblock]::Create($codeBlock.Groups['Code'].Value))
                $registered = $true

                $binding = Get-PSReadLineKeyHandler -Chord $chord
                $binding.Key | Should -Be $chord
                $binding.Function | Should -Be 'SnippetPredictorOrUserAction'
                $binding.Description | Should -Be 'Complete SnippetPredictor input or run the user action'

                $snippetCalls = [System.Collections.Generic.List[object[]]]::new()
                $userActionCalls = [System.Collections.Generic.List[object[]]]::new()
                $handlerVariables = $composedHandler.Module.SessionState.PSVariable
                $handlerVariables.Set('userAction', {
                        param($key, $arg)

                        $userActionCalls.Add(@($key, $arg))
                    }.GetNewClosure())
                $handlerVariables.Set('snippetHandler', {
                        param($key, $arg)

                        $true
                    })

                & $composedHandler 'handled-key' 'handled-arg'
                $userActionCalls.Count | Should -Be 0

                $handlerVariables.Set('snippetHandler', {
                        param($key, $arg)

                        $snippetCalls.Add(@($key, $arg))
                        $false
                    }.GetNewClosure())

                & $composedHandler 'fallback-key' 'fallback-arg'
                $snippetCalls.Count | Should -Be 1
                $snippetCalls[0][0] | Should -Be 'fallback-key'
                $snippetCalls[0][1] | Should -Be 'fallback-arg'
                $userActionCalls.Count | Should -Be 1
                $userActionCalls[0][0] | Should -Be 'fallback-key'
                $userActionCalls[0][1] | Should -Be 'fallback-arg'
            }
            finally {
                if ($registered) {
                    Remove-PSReadLineKeyHandler -Chord $chord
                    Get-PSReadLineKeyHandler -Chord $chord -ErrorAction SilentlyContinue |
                        Should -BeNullOrEmpty
                }
            }
        }
        # NOTE: Use function keys for real PSReadLine bindings. Enum-style D0-D9 chord names
        # fall back to ConsoleKey parsing with KeyChar '\0'. On non-Windows, PSKeyInfo
        # normalizes '\0' to "@", so D0-D9 alias one binding; F1-F24 remain distinct.
        It 'Enable and Disable should register and remove custom completion bindings' {
            $bindings = [ordered]@{
                'Ctrl+Alt+Shift+F21' = 'SnippetPredictorTabCompleteNext'
                'Ctrl+Alt+Shift+F22' = 'SnippetPredictorTabCompletePrevious'
            }
            $unboundChords = @()

            try {
                foreach ($chord in $bindings.Keys) {
                    $existing = Get-PSReadLineKeyHandler -Chord $chord -ErrorAction SilentlyContinue
                    $existing | Should -BeNullOrEmpty
                    $unboundChords += $chord
                }

                Enable-SnippetPredictorKeyHandler `
                    -NextChord ($bindings.Keys)[0] `
                    -PreviousChord ($bindings.Keys)[1]

                foreach ($entry in $bindings.GetEnumerator()) {
                    (Get-PSReadLineKeyHandler -Chord $entry.Key).Function | Should -Be $entry.Value
                }

                Disable-SnippetPredictorKeyHandler

                foreach ($chord in $bindings.Keys) {
                    Get-PSReadLineKeyHandler -Chord $chord -ErrorAction SilentlyContinue |
                        Where-Object Function -CLike 'SnippetPredictorTabComplete*' |
                        Should -BeNullOrEmpty
                }
            }
            finally {
                Disable-SnippetPredictorKeyHandler -ErrorAction SilentlyContinue
                if ($unboundChords.Count -gt 0) {
                    Remove-PSReadLineKeyHandler -Chord $unboundChords -ErrorAction SilentlyContinue
                }
            }
        }
        It 'Enable-SnippetPredictorKeyHandler should expose completion and accept chord parameters' {
            $parameters = (Get-Command Enable-SnippetPredictorKeyHandler).Parameters

            $parameters.Keys | Should -Contain 'NextChord'
            $parameters.Keys | Should -Contain 'PreviousChord'
            $parameters.Keys | Should -Contain 'AcceptChord'
            $parameters.Keys | Should -Not -Contain 'EnableEnter'
            $parameters.Keys | Should -Not -Contain 'NextSuggestionChord'
            $parameters.Keys | Should -Not -Contain 'PreviousSuggestionChord'
        }
        It 'Enable-SnippetPredictorKeyHandler should not bind an accept chord by default' {
            InModuleScope SnippetPredictor.PSReadLine {
                $script:SnippetPredictorKeyHandlerBindings = @()

                Mock Set-PSReadLineKeyHandler
                Mock Get-PSReadLineOption

                Enable-SnippetPredictorKeyHandler

                Should -Invoke Set-PSReadLineKeyHandler -Times 2 -Exactly
                Should -Not -Invoke Set-PSReadLineKeyHandler -ParameterFilter {
                    $BriefDescription -ceq 'SnippetPredictorAccept'
                }
                Should -Not -Invoke Get-PSReadLineOption
                $script:SnippetPredictorKeyHandlerBindings.Count | Should -Be 2
            }
        }
        It 'Enable-SnippetPredictorKeyHandler should bind <AcceptChord> as an accept chord' -TestCases @(
            @{ AcceptChord = 'Enter'; RestoreFunction = 'AcceptLine' }
            @{ AcceptChord = 'Ctrl+Alt+Shift+F12'; RestoreFunction = $null }
        ) {
            InModuleScope SnippetPredictor.PSReadLine -Parameters @{
                AcceptChord = $AcceptChord
                RestoreFunction = $RestoreFunction
            } {
                $script:SnippetPredictorKeyHandlerBindings = @()

                Mock Set-PSReadLineKeyHandler
                Mock Get-PSReadLineOption { [pscustomobject]@{ EditMode = 'Windows' } }

                Enable-SnippetPredictorKeyHandler -AcceptChord $AcceptChord

                Should -Invoke Set-PSReadLineKeyHandler -Times 3 -Exactly
                Should -Invoke Set-PSReadLineKeyHandler -Times 1 -Exactly -ParameterFilter {
                    $Chord -ceq $AcceptChord -and
                    $BriefDescription -ceq 'SnippetPredictorAccept' -and
                    $null -eq $ViMode
                }
                $binding = $script:SnippetPredictorKeyHandlerBindings | Where-Object Chord -CEQ $AcceptChord
                $binding.RestoreFunction | Should -Be $RestoreFunction
            }
        }
        It 'Enable-SnippetPredictorKeyHandler should bind only the Vi insert mode accept chord' {
            InModuleScope SnippetPredictor.PSReadLine {
                $script:SnippetPredictorKeyHandlerBindings = @()
                $acceptChord = 'Ctrl+Alt+Shift+F12'

                Mock Set-PSReadLineKeyHandler
                Mock Get-PSReadLineOption { [pscustomobject]@{ EditMode = 'Vi' } }

                Enable-SnippetPredictorKeyHandler -AcceptChord $acceptChord

                Should -Invoke Set-PSReadLineKeyHandler -Times 1 -Exactly -ParameterFilter {
                    $Chord -ceq $acceptChord -and
                    $BriefDescription -ceq 'SnippetPredictorAccept' -and
                    $ViMode -ceq 'Insert'
                }
                ($script:SnippetPredictorKeyHandlerBindings | Where-Object Chord -CEQ $acceptChord).ViMode |
                    Should -Be 'Insert'
            }
        }
        It 'Enable-SnippetPredictorKeyHandler should reject an empty accept chord' -TestCases @(
            @{ AcceptChord = $null }
            @{ AcceptChord = '' }
            @{ AcceptChord = ' ' }
        ) {
            {
                Enable-SnippetPredictorKeyHandler -AcceptChord $AcceptChord
            } | Should -Throw
        }
        It 'Enable-SnippetPredictorKeyHandler should reject null or blank <ChordParameter> before changing bindings' -TestCases @(
            @{ ChordParameter = 'NextChord'; InvalidChord = $null }
            @{ ChordParameter = 'NextChord'; InvalidChord = '' }
            @{ ChordParameter = 'NextChord'; InvalidChord = ' ' }
            @{ ChordParameter = 'PreviousChord'; InvalidChord = $null }
            @{ ChordParameter = 'PreviousChord'; InvalidChord = '' }
            @{ ChordParameter = 'PreviousChord'; InvalidChord = ' ' }
        ) {
            InModuleScope SnippetPredictor.PSReadLine -Parameters @{
                ChordParameter = $ChordParameter
                InvalidChord = $InvalidChord
            } {
                $script:SnippetPredictorKeyHandlerBindings = @()

                Mock Clear-SnippetPredictorKeyHandlerBinding
                Mock Set-PSReadLineKeyHandler

                $parameters = @{}
                $parameters[$ChordParameter] = $InvalidChord
                { Enable-SnippetPredictorKeyHandler @parameters } | Should -Throw

                Should -Not -Invoke Clear-SnippetPredictorKeyHandlerBinding
                Should -Not -Invoke Set-PSReadLineKeyHandler
            }
        }
        It 'Disable-SnippetPredictorKeyHandler should be idempotent' {
            {
                Disable-SnippetPredictorKeyHandler
                Disable-SnippetPredictorKeyHandler
            } | Should -Not -Throw
        }
        It 'Enable-SnippetPredictorKeyHandler should reject the same completion chord regardless of case' {
            $chord = 'Ctrl+Alt+Shift+F23'

            try {
                Get-PSReadLineKeyHandler -Chord $chord -ErrorAction SilentlyContinue | Should -BeNullOrEmpty

                {
                    Enable-SnippetPredictorKeyHandler `
                        -NextChord $chord `
                        -PreviousChord $chord.ToLowerInvariant()
                } | Should -Throw

                Get-PSReadLineKeyHandler -Chord $chord -ErrorAction SilentlyContinue | Should -BeNullOrEmpty
            }
            finally {
                Disable-SnippetPredictorKeyHandler -ErrorAction SilentlyContinue
                Remove-PSReadLineKeyHandler -Chord $chord -ErrorAction SilentlyContinue
            }
        }
        It 'Enable-SnippetPredictorKeyHandler should reject an accept chord matching <MatchingParameter>' -TestCases @(
            @{ AcceptChord = 'ctrl+alt+shift+f23'; MatchingParameter = 'NextChord' }
            @{ AcceptChord = 'shift+tab'; MatchingParameter = 'PreviousChord' }
        ) {
            InModuleScope SnippetPredictor.PSReadLine -Parameters @{ AcceptChord = $AcceptChord } {
                $script:SnippetPredictorKeyHandlerBindings = @()

                Mock Set-PSReadLineKeyHandler

                {
                    Enable-SnippetPredictorKeyHandler `
                        -NextChord 'Ctrl+Alt+Shift+F23' `
                        -AcceptChord $AcceptChord
                } | Should -Throw

                Should -Not -Invoke Set-PSReadLineKeyHandler
            }
        }
        It 'Enable-SnippetPredictorKeyHandler should replace its previous custom bindings' {
            $firstChords = @('Ctrl+Alt+Shift+F17', 'Ctrl+Alt+Shift+F18')
            $secondChords = @('Ctrl+Alt+Shift+F19', 'Ctrl+Alt+Shift+F20')
            $allChords = $firstChords + $secondChords

            try {
                foreach ($chord in $allChords) {
                    Get-PSReadLineKeyHandler -Chord $chord -ErrorAction SilentlyContinue | Should -BeNullOrEmpty
                }

                Enable-SnippetPredictorKeyHandler -NextChord $firstChords[0] -PreviousChord $firstChords[1]
                Enable-SnippetPredictorKeyHandler -NextChord $secondChords[0] -PreviousChord $secondChords[1]

                foreach ($chord in $firstChords) {
                    Get-PSReadLineKeyHandler -Chord $chord -ErrorAction SilentlyContinue |
                        Where-Object Function -CLike 'SnippetPredictorTabComplete*' |
                        Should -BeNullOrEmpty
                }

                (Get-PSReadLineKeyHandler -Chord $secondChords[0]).Function | Should -Be 'SnippetPredictorTabCompleteNext'
                (Get-PSReadLineKeyHandler -Chord $secondChords[1]).Function | Should -Be 'SnippetPredictorTabCompletePrevious'
            }
            finally {
                Disable-SnippetPredictorKeyHandler -ErrorAction SilentlyContinue
                Remove-PSReadLineKeyHandler -Chord $allChords -ErrorAction SilentlyContinue
            }
        }
        It 'Enable-SnippetPredictorKeyHandler should replace its previous accept binding' {
            InModuleScope SnippetPredictor.PSReadLine {
                $script:SnippetPredictorKeyHandlerBindings = @()
                $acceptChord = 'Ctrl+Alt+Shift+F12'

                Mock Set-PSReadLineKeyHandler
                Mock Get-PSReadLineOption { [pscustomobject]@{ EditMode = 'Windows' } }
                Mock Get-PSReadLineKeyHandler {
                    $function = if ($Chord -ceq 'Tab') {
                        'SnippetPredictorTabCompleteNext'
                    }
                    elseif ($Chord -ceq $acceptChord) {
                        'SnippetPredictorAccept'
                    }
                    else {
                        'SnippetPredictorTabCompletePrevious'
                    }
                    [pscustomobject]@{ Function = $function }
                }
                Mock Remove-PSReadLineKeyHandler

                Enable-SnippetPredictorKeyHandler -AcceptChord $acceptChord
                Enable-SnippetPredictorKeyHandler -AcceptChord $acceptChord

                Should -Invoke Set-PSReadLineKeyHandler -Times 2 -Exactly -ParameterFilter {
                    $Chord -ceq $acceptChord -and $BriefDescription -ceq 'SnippetPredictorAccept'
                }
                Should -Invoke Remove-PSReadLineKeyHandler -Times 1 -Exactly -ParameterFilter {
                    $Chord -ceq $acceptChord
                }
                $script:SnippetPredictorKeyHandlerBindings.Count | Should -Be 3
            }
        }
        It 'Disable-SnippetPredictorKeyHandler should preserve a later user binding' {
            $nextChord = 'Ctrl+Alt+Shift+F15'
            $previousChord = 'Ctrl+Alt+Shift+F16'
            $chords = @($nextChord, $previousChord)

            try {
                foreach ($chord in $chords) {
                    Get-PSReadLineKeyHandler -Chord $chord -ErrorAction SilentlyContinue | Should -BeNullOrEmpty
                }

                Enable-SnippetPredictorKeyHandler -NextChord $nextChord -PreviousChord $previousChord
                Set-PSReadLineKeyHandler -Chord $nextChord -ScriptBlock { } -BriefDescription UserOwnedAction

                Disable-SnippetPredictorKeyHandler

                (Get-PSReadLineKeyHandler -Chord $nextChord).Function | Should -Be 'UserOwnedAction'
                Get-PSReadLineKeyHandler -Chord $previousChord -ErrorAction SilentlyContinue |
                    Where-Object Function -CLike 'SnippetPredictorTabComplete*' |
                    Should -BeNullOrEmpty
            }
            finally {
                Disable-SnippetPredictorKeyHandler -ErrorAction SilentlyContinue
                Remove-PSReadLineKeyHandler -Chord $chords -ErrorAction SilentlyContinue
            }
        }
        It 'Enable-SnippetPredictorKeyHandler should rollback a partial registration' {
            InModuleScope SnippetPredictor.PSReadLine {
                $script:SnippetPredictorKeyHandlerBindings = @()
                $acceptChord = 'Ctrl+Alt+Shift+F29'

                Mock Set-PSReadLineKeyHandler {
                    if ($Chord -eq 'Ctrl+Alt+Shift+F31') {
                        throw 'registration failure'
                    }
                }
                Mock Get-PSReadLineOption { [pscustomobject]@{ EditMode = 'Windows' } }
                Mock Get-PSReadLineKeyHandler {
                    $function = $Chord -ceq $acceptChord ? 'SnippetPredictorAccept' : 'SnippetPredictorTabCompleteNext'
                    [pscustomobject]@{ Function = $function }
                }
                Mock Remove-PSReadLineKeyHandler

                {
                    Enable-SnippetPredictorKeyHandler `
                        -NextChord 'Ctrl+Alt+Shift+F30' `
                        -PreviousChord 'Ctrl+Alt+Shift+F31' `
                        -AcceptChord $acceptChord
                } | Should -Throw

                Should -Invoke Remove-PSReadLineKeyHandler -Times 2 -Exactly
                Should -Invoke Remove-PSReadLineKeyHandler -Times 1 -Exactly -ParameterFilter {
                    $Chord -ceq $acceptChord -and $null -eq $ViMode
                }
                $script:SnippetPredictorKeyHandlerBindings | Should -BeNullOrEmpty
            }
        }
        It 'Enable-SnippetPredictorKeyHandler should retain a binding when rollback fails' {
            InModuleScope SnippetPredictor.PSReadLine {
                $script:SnippetPredictorKeyHandlerBindings = @()

                Mock Set-PSReadLineKeyHandler {
                    if ($Chord -eq 'Ctrl+Alt+Shift+D9') {
                        throw 'registration failure'
                    }
                }
                Mock Get-PSReadLineKeyHandler {
                    [pscustomobject]@{ Function = 'SnippetPredictorTabCompleteNext' }
                } -ParameterFilter { $Chord -eq 'Ctrl+Alt+Shift+D8' }
                Mock Remove-PSReadLineKeyHandler { throw 'rollback failure' }
                Mock Write-Error

                {
                    Enable-SnippetPredictorKeyHandler `
                        -NextChord 'Ctrl+Alt+Shift+D8' `
                        -PreviousChord 'Ctrl+Alt+Shift+D9'
                } | Should -Throw -ExpectedMessage 'registration failure'

                $script:SnippetPredictorKeyHandlerBindings.Chord | Should -Be 'Ctrl+Alt+Shift+D8'
                Should -Invoke Write-Error -Times 1 -Exactly
            }
        }
        It 'Disable-SnippetPredictorKeyHandler should restore default chord functions' {
            InModuleScope SnippetPredictor.PSReadLine {
                $script:SnippetPredictorKeyHandlerBindings = @()

                Mock Set-PSReadLineKeyHandler
                Mock Get-PSReadLineOption { [pscustomobject]@{ EditMode = 'Windows' } }
                Mock Get-PSReadLineKeyHandler {
                    $function = switch ($Chord) {
                        'Tab' { 'SnippetPredictorTabCompleteNext' }
                        'Enter' { 'SnippetPredictorAccept' }
                        default { 'SnippetPredictorTabCompletePrevious' }
                    }
                    [pscustomobject]@{ Function = $function }
                }
                Mock Remove-PSReadLineKeyHandler

                Enable-SnippetPredictorKeyHandler -AcceptChord Enter
                Disable-SnippetPredictorKeyHandler

                Should -Invoke Set-PSReadLineKeyHandler -Times 1 -Exactly -ParameterFilter {
                    $Chord -ceq 'Tab' -and $Function -eq 'TabCompleteNext'
                }
                Should -Invoke Set-PSReadLineKeyHandler -Times 1 -Exactly -ParameterFilter {
                    $Chord -ceq 'Shift+Tab' -and $Function -eq 'TabCompletePrevious'
                }
                Should -Invoke Set-PSReadLineKeyHandler -Times 1 -Exactly -ParameterFilter {
                    $Chord -ceq 'Enter' -and $Function -eq 'AcceptLine' -and $null -eq $ViMode
                }
                Should -Not -Invoke Remove-PSReadLineKeyHandler
                $script:SnippetPredictorKeyHandlerBindings | Should -BeNullOrEmpty
            }
        }
        It 'Disable-SnippetPredictorKeyHandler should restore functions by chord instead of handler action' {
            InModuleScope SnippetPredictor.PSReadLine {
                $script:SnippetPredictorKeyHandlerBindings = @()

                Mock Set-PSReadLineKeyHandler
                Mock Get-PSReadLineOption { [pscustomobject]@{ EditMode = 'Windows' } }
                Mock Get-PSReadLineKeyHandler {
                    $function = switch ($Chord) {
                        'ENTER' { 'SnippetPredictorTabCompleteNext' }
                        'tab' { 'SnippetPredictorAccept' }
                        default { 'SnippetPredictorTabCompletePrevious' }
                    }
                    [pscustomobject]@{ Function = $function }
                }
                Mock Remove-PSReadLineKeyHandler

                Enable-SnippetPredictorKeyHandler `
                    -NextChord 'ENTER' `
                    -PreviousChord 'shift+tab' `
                    -AcceptChord 'tab'
                Disable-SnippetPredictorKeyHandler

                Should -Invoke Set-PSReadLineKeyHandler -Times 1 -Exactly -ParameterFilter {
                    $Chord -ceq 'ENTER' -and $Function -ceq 'AcceptLine'
                }
                Should -Invoke Set-PSReadLineKeyHandler -Times 1 -Exactly -ParameterFilter {
                    $Chord -ceq 'tab' -and $Function -ceq 'TabCompleteNext'
                }
                Should -Invoke Set-PSReadLineKeyHandler -Times 1 -Exactly -ParameterFilter {
                    $Chord -ceq 'shift+tab' -and $Function -ceq 'TabCompletePrevious'
                }
                Should -Not -Invoke Remove-PSReadLineKeyHandler
                $script:SnippetPredictorKeyHandlerBindings | Should -BeNullOrEmpty
            }
        }
        It 'Disable-SnippetPredictorKeyHandler should restore Vi insert mode Enter' {
            InModuleScope SnippetPredictor.PSReadLine {
                $script:SnippetPredictorKeyHandlerBindings = @()

                Mock Set-PSReadLineKeyHandler
                Mock Get-PSReadLineOption { [pscustomobject]@{ EditMode = 'Vi' } }
                Mock Get-PSReadLineKeyHandler {
                    $function = switch ($Chord) {
                        'Tab' { 'SnippetPredictorTabCompleteNext' }
                        'Enter' { 'SnippetPredictorAccept' }
                        default { 'SnippetPredictorTabCompletePrevious' }
                    }
                    [pscustomobject]@{ Function = $function }
                }
                Mock Remove-PSReadLineKeyHandler

                Enable-SnippetPredictorKeyHandler -AcceptChord Enter
                Disable-SnippetPredictorKeyHandler

                Should -Invoke Set-PSReadLineKeyHandler -Times 1 -Exactly -ParameterFilter {
                    $Chord -ceq 'Enter' -and $Function -eq 'AcceptLine' -and $ViMode -ceq 'Insert'
                }
                $script:SnippetPredictorKeyHandlerBindings | Should -BeNullOrEmpty
            }
        }
        It 'Disable-SnippetPredictorKeyHandler should remove only the Vi insert mode custom accept chord' {
            InModuleScope SnippetPredictor.PSReadLine {
                $script:SnippetPredictorKeyHandlerBindings = @()
                $acceptChord = 'Ctrl+Alt+Shift+F12'

                Mock Set-PSReadLineKeyHandler
                Mock Get-PSReadLineOption { [pscustomobject]@{ EditMode = 'Vi' } }
                Mock Get-PSReadLineKeyHandler {
                    $function = if ($Chord -ceq $acceptChord) {
                        'SnippetPredictorAccept'
                    }
                    elseif ($Chord -ceq 'Tab') {
                        'SnippetPredictorTabCompleteNext'
                    }
                    else {
                        'SnippetPredictorTabCompletePrevious'
                    }
                    [pscustomobject]@{ Function = $function }
                }
                Mock Remove-PSReadLineKeyHandler

                Enable-SnippetPredictorKeyHandler -AcceptChord $acceptChord
                Disable-SnippetPredictorKeyHandler

                Should -Invoke Remove-PSReadLineKeyHandler -Times 1 -Exactly -ParameterFilter {
                    $Chord -ceq $acceptChord -and $ViMode -ceq 'Insert'
                }
                Should -Not -Invoke Remove-PSReadLineKeyHandler -ParameterFilter {
                    $Chord -ceq $acceptChord -and $ViMode -ceq 'Command'
                }
                $script:SnippetPredictorKeyHandlerBindings | Should -BeNullOrEmpty
            }
        }
        It 'Disable-SnippetPredictorKeyHandler should preserve a later user accept binding' {
            InModuleScope SnippetPredictor.PSReadLine {
                $script:SnippetPredictorKeyHandlerBindings = @()

                Mock Set-PSReadLineKeyHandler
                Mock Get-PSReadLineOption { [pscustomobject]@{ EditMode = 'Windows' } }
                Mock Get-PSReadLineKeyHandler {
                    $function = switch ($Chord) {
                        'Tab' { 'SnippetPredictorTabCompleteNext' }
                        'Enter' { 'UserOwnedAcceptLine' }
                        default { 'SnippetPredictorTabCompletePrevious' }
                    }
                    [pscustomobject]@{ Function = $function }
                }
                Mock Remove-PSReadLineKeyHandler

                Enable-SnippetPredictorKeyHandler -AcceptChord Enter
                Disable-SnippetPredictorKeyHandler

                Should -Not -Invoke Set-PSReadLineKeyHandler -ParameterFilter {
                    $Chord -ceq 'Enter' -and $Function -ceq 'AcceptLine'
                }
                Should -Not -Invoke Remove-PSReadLineKeyHandler -ParameterFilter { $Chord -ceq 'Enter' }
                $script:SnippetPredictorKeyHandlerBindings | Should -BeNullOrEmpty
            }
        }
        It 'Removing the module should clean up custom completion and accept bindings' {
            $modulePath = (Get-Module SnippetPredictor).Path
            $chords = @('Ctrl+Alt+Shift+F12', 'Ctrl+Alt+Shift+F13', 'Ctrl+Alt+Shift+F14')

            try {
                foreach ($chord in $chords) {
                    Get-PSReadLineKeyHandler -Chord $chord -ErrorAction SilentlyContinue | Should -BeNullOrEmpty
                }

                Enable-SnippetPredictorKeyHandler `
                    -AcceptChord $chords[0] `
                    -NextChord $chords[1] `
                    -PreviousChord $chords[2]
                Remove-Module SnippetPredictor -Force

                foreach ($chord in $chords) {
                    Get-PSReadLineKeyHandler -Chord $chord -ErrorAction SilentlyContinue |
                        Where-Object Function -CLike 'SnippetPredictor*' |
                        Should -BeNullOrEmpty
                }
            }
            finally {
                Remove-PSReadLineKeyHandler -Chord $chords -ErrorAction SilentlyContinue
                if (-not (Get-Module SnippetPredictor)) {
                    Import-Module $modulePath -Global
                }
            }
        }
    }
    Context 'ranked snippet completion' {
        BeforeAll {
            $rankingConfigBytes = [System.IO.File]::ReadAllBytes($configFilePath)
            $texts = 'git status', 'git', 'git log --oneline --graph --all', 'git graph', 'graph git', 'git   graph'
            $entries = $texts | ForEach-Object { @{ Snippet = $_; Group = 'dev' } }
            $json = @{ Snippets = $entries } | ConvertTo-Json -Depth 4
            [System.IO.File]::WriteAllText($configFilePath, $json)
            $modulePath = Join-Path (Get-Module SnippetPredictor).ModuleBase 'SnippetPredictor.psd1'
            Remove-Module SnippetPredictor -Force
            Import-Module $modulePath -Global
            $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
            while ([SnippetPredictor.Integration]::GetCompletionTexts(':dev').Length -ne $texts.Count -and $stopwatch.ElapsedMilliseconds -lt 5000) {
                Start-Sleep -Milliseconds 20
            }
            [SnippetPredictor.Integration]::GetCompletionTexts(':dev') | Should -Be $texts
        }
        AfterAll {
            [System.IO.File]::WriteAllBytes($configFilePath, $rankingConfigBytes)
        }
        It 'should replace <Line> with the highest ranked snippet without accepting the line' -ForEach @(
            @{ Line = ':snp git'; Expected = 'git' }
            @{ Line = ':dev git'; Expected = 'git' }
            @{ Line = ':snp log graph'; Expected = 'git log --oneline --graph --all' }
        ) {
            InModuleScope SnippetPredictor.PSReadLine -Parameters @{ Line = $Line; Expected = $Expected } {
                param($Line, $Expected)
                Mock Get-SnippetPredictorBufferState {
                    [pscustomobject]@{ Line = $Line; Cursor = $Line.Length }
                }
                Mock Invoke-SnippetPredictorReplace
                Mock Invoke-SnippetPredictorAcceptLine

                & $script:SnippetPredictorAcceptHandler 'accept-key' 'accept-arg'

                Should -Invoke Invoke-SnippetPredictorReplace -Times 1 -Exactly -ParameterFilter {
                    $Start -eq 0 -and $Length -eq $Line.Length -and $Replacement -ceq $Expected
                }
                Should -Not -Invoke Invoke-SnippetPredictorAcceptLine
            }
        }
    }
    Context 'history filtering' {
        BeforeAll {
            $historyConfigBytes = [System.IO.File]::ReadAllBytes($configFilePath)
            $historySnippet = "Write-Output 'history test'"
            [System.IO.File]::WriteAllText($configFilePath, (@{ Snippets = @(@{ Snippet = $historySnippet }) } | ConvertTo-Json -Depth 4))
            $historyModulePath = Join-Path (Get-Module SnippetPredictor).ModuleBase 'SnippetPredictor.psd1'
            Remove-Module SnippetPredictor -Force
            Import-Module $historyModulePath -Global
            $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
            while (-not [SnippetPredictor.Integration]::IsRegisteredSnippet($historySnippet) -and $stopwatch.ElapsedMilliseconds -lt 5000) {
                Start-Sleep -Milliseconds 20
            }
            [SnippetPredictor.Integration]::IsRegisteredSnippet($historySnippet) | Should -BeTrue
            $historySetter = Get-Command PSReadLine\Set-PSReadLineOption
        }
        AfterAll {
            Disable-SnippetPredictorKeyHandler
            [System.IO.File]::WriteAllBytes($configFilePath, $historyConfigBytes)
        }
        BeforeEach {
            Disable-SnippetPredictorKeyHandler
            $originalHistoryHandler = (Get-PSReadLineOption).AddToHistoryHandler
            Mock Set-PSReadLineKeyHandler -ModuleName SnippetPredictor.PSReadLine
            Mock Remove-PSReadLineKeyHandler -ModuleName SnippetPredictor.PSReadLine
        }
        AfterEach {
            try {
                Disable-SnippetPredictorKeyHandler
            }
            finally {
                & $historySetter -AddToHistoryHandler $originalHistoryHandler
            }
        }

        It 'should leave history unchanged without the switch' {
            Enable-SnippetPredictorKeyHandler
            [object]::ReferenceEquals((Get-PSReadLineOption).AddToHistoryHandler, $originalHistoryHandler) | Should -BeTrue
        }
        It 'should support history filtering with AcceptChord specified as <WithAccept>' -TestCases @(
            @{ WithAccept = $false }
            @{ WithAccept = $true }
        ) {
            $parameters = @{ ExcludeSnippetsFromHistory = $true }
            if ($WithAccept) { $parameters.AcceptChord = 'Enter' }
            Enable-SnippetPredictorKeyHandler @parameters
            $handler = (Get-PSReadLineOption).AddToHistoryHandler
            $handler.Invoke($historySnippet) | Should -Be ([Microsoft.PowerShell.AddToHistoryOption]::SkipAdding)
            $handler.Invoke($historySnippet.ToUpperInvariant()) | Should -Be ([Microsoft.PowerShell.AddToHistoryOption]::MemoryAndFile)
            $handler.Invoke("$historySnippet ") | Should -Be ([Microsoft.PowerShell.AddToHistoryOption]::MemoryAndFile)
            $handler.Invoke("Write-Output before; $historySnippet") | Should -Be ([Microsoft.PowerShell.AddToHistoryOption]::MemoryAndFile)
        }
        It 'should preserve custom handler result <Value>' -TestCases @(
            @{ Value = $false }
            @{ Value = $true }
            @{ Value = 'MemoryOnly' }
            @{ Value = 'SkipAdding' }
            @{ Value = 'MemoryAndFile' }
            @{ Value = 'EnumMemoryOnly' }
            @{ Value = $null }
        ) {
            if ($Value -ceq 'EnumMemoryOnly') {
                $Value = [Microsoft.PowerShell.AddToHistoryOption]::MemoryOnly
            }
            $calls = [System.Collections.Generic.List[string]]::new()
            $callback = { param($line) $calls.Add($line); $Value }.GetNewClosure()
            [System.Func[string, object]] $previous = $callback
            Set-PSReadLineOption -AddToHistoryHandler $previous
            Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory
            $handler = (Get-PSReadLineOption).AddToHistoryHandler
            $handler.Invoke($historySnippet) | Should -Be ([Microsoft.PowerShell.AddToHistoryOption]::SkipAdding)
            $calls.Count | Should -Be 0
            $handler.Invoke('other command') | Should -Be $Value
            $calls.ToArray() | Should -Be @('other command')
            Disable-SnippetPredictorKeyHandler
            [object]::ReferenceEquals((Get-PSReadLineOption).AddToHistoryHandler, $previous) | Should -BeTrue
        }
        It 'should preserve a null original handler' {
            Set-PSReadLineOption -AddToHistoryHandler $null
            Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory
            (Get-PSReadLineOption).AddToHistoryHandler.Invoke('other') | Should -Be ([Microsoft.PowerShell.AddToHistoryOption]::MemoryAndFile)
            Disable-SnippetPredictorKeyHandler
            (Get-PSReadLineOption).AddToHistoryHandler | Should -BeNullOrEmpty
        }
        It 'should propagate an exception from a previous handler' {
            Set-PSReadLineOption -AddToHistoryHandler { throw 'history failure' }
            Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory
            { (Get-PSReadLineOption).AddToHistoryHandler.Invoke('other') } | Should -Throw '*history failure*'
        }
        It 'should not carry matching state between invocations' {
            Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory
            $handler = (Get-PSReadLineOption).AddToHistoryHandler
            $handler.Invoke($historySnippet) | Should -Be ([Microsoft.PowerShell.AddToHistoryOption]::SkipAdding)
            $handler.Invoke('') | Should -Be $originalHistoryHandler.Invoke('')
            $handler.Invoke('other') | Should -Be ([Microsoft.PowerShell.AddToHistoryOption]::MemoryAndFile)
            $handler.Invoke($historySnippet) | Should -Be ([Microsoft.PowerShell.AddToHistoryOption]::SkipAdding)
        }
        It 'should disable filtering when re-enabled with <Mode>' -TestCases @(
            @{ Mode = 'omitted' }
            @{ Mode = 'false' }
        ) {
            Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory
            if ($Mode -eq 'false') { Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory:$false }
            else { Enable-SnippetPredictorKeyHandler }
            [object]::ReferenceEquals((Get-PSReadLineOption).AddToHistoryHandler, $originalHistoryHandler) | Should -BeTrue
        }
        It 'should avoid nested active registrations on repeated enable' {
            Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory
            $old = (Get-PSReadLineOption).AddToHistoryHandler
            Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory
            $old.Invoke($historySnippet) | Should -Be ([Microsoft.PowerShell.AddToHistoryOption]::MemoryAndFile)
            (Get-PSReadLineOption).AddToHistoryHandler.Invoke($historySnippet) | Should -Be ([Microsoft.PowerShell.AddToHistoryOption]::SkipAdding)
            Disable-SnippetPredictorKeyHandler
            Disable-SnippetPredictorKeyHandler
            [object]::ReferenceEquals((Get-PSReadLineOption).AddToHistoryHandler, $originalHistoryHandler) | Should -BeTrue
        }
        It 'should preserve a later user handler and deactivate retained callbacks' {
            Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory
            $old = (Get-PSReadLineOption).AddToHistoryHandler
            [System.Func[string, object]] $replacement = { param($line) $old.Invoke($line) }.GetNewClosure()
            Set-PSReadLineOption -AddToHistoryHandler $replacement
            Disable-SnippetPredictorKeyHandler
            [object]::ReferenceEquals((Get-PSReadLineOption).AddToHistoryHandler, $replacement) | Should -BeTrue
            $replacement.Invoke($historySnippet) | Should -Be ([Microsoft.PowerShell.AddToHistoryOption]::MemoryAndFile)
            Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory
            (Get-PSReadLineOption).AddToHistoryHandler.Invoke('other') | Should -Be ([Microsoft.PowerShell.AddToHistoryOption]::MemoryAndFile)
            Disable-SnippetPredictorKeyHandler
            [object]::ReferenceEquals((Get-PSReadLineOption).AddToHistoryHandler, $replacement) | Should -BeTrue
        }
        It 'should leave existing filtering intact when chord validation fails' {
            Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory
            $handler = (Get-PSReadLineOption).AddToHistoryHandler
            { Enable-SnippetPredictorKeyHandler -NextChord Tab -PreviousChord Tab } | Should -Throw
            [object]::ReferenceEquals((Get-PSReadLineOption).AddToHistoryHandler, $handler) | Should -BeTrue
            $handler.Invoke($historySnippet) | Should -Be ([Microsoft.PowerShell.AddToHistoryOption]::SkipAdding)
        }
        It 'should roll back bindings if history registration fails' {
            InModuleScope SnippetPredictor.PSReadLine {
                Mock Set-PSReadLineOption { throw 'history registration failed' }
                Mock Get-PSReadLineKeyHandler {
                    [pscustomobject]@{ Function = $Chord -eq 'Tab' ? 'SnippetPredictorTabCompleteNext' : 'SnippetPredictorTabCompletePrevious' }
                }
                { Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory } | Should -Throw '*history registration failed*'
                $script:SnippetPredictorKeyHandlerBindings | Should -BeNullOrEmpty
                $script:SnippetPredictorHistoryFilter | Should -BeNullOrEmpty
                Should -Invoke Remove-PSReadLineKeyHandler -Times 0 -Exactly
                Should -Invoke Set-PSReadLineKeyHandler -Times 4 -Exactly
            }
        }
        It 'should retain retry state when history restoration fails' {
            InModuleScope SnippetPredictor.PSReadLine {
                Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory
                $script:historyRestoreFails = $true
                Mock Set-PSReadLineOption {
                    if ($script:historyRestoreFails) { throw 'restore failed' }
                }
                { Disable-SnippetPredictorKeyHandler } | Should -Throw '*restore failed*'
                $script:SnippetPredictorHistoryFilter.Active | Should -BeFalse
                $script:SnippetPredictorHistoryFilter.Handler | Should -Not -BeNullOrEmpty
                $script:historyRestoreFails = $false
                Disable-SnippetPredictorKeyHandler
                $script:SnippetPredictorHistoryFilter | Should -BeNullOrEmpty
            }
        }
        It 'should try history cleanup even when binding cleanup fails' {
            Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory
            InModuleScope SnippetPredictor.PSReadLine {
                $script:keyCleanupFails = $true
                Mock Clear-SnippetPredictorKeyHandlerBinding {
                    if ($script:keyCleanupFails) { throw 'key cleanup failed' }
                    $script:SnippetPredictorKeyHandlerBindings = @()
                }
                { Disable-SnippetPredictorKeyHandler } | Should -Throw '*key cleanup failed*'
                $script:SnippetPredictorHistoryFilter | Should -BeNullOrEmpty
                $script:keyCleanupFails = $false
                Disable-SnippetPredictorKeyHandler
            }
            [object]::ReferenceEquals((Get-PSReadLineOption).AddToHistoryHandler, $originalHistoryHandler) | Should -BeTrue
        }
        It 'should preserve a single <Failure> error with ErrorAction <ActionPreference>' -TestCases @(
            @{ Failure = 'bindings'; ActionPreference = 'Continue' }
            @{ Failure = 'bindings'; ActionPreference = 'Stop' }
            @{ Failure = 'bindings'; ActionPreference = 'SilentlyContinue' }
            @{ Failure = 'history'; ActionPreference = 'Continue' }
            @{ Failure = 'history'; ActionPreference = 'Stop' }
            @{ Failure = 'history'; ActionPreference = 'SilentlyContinue' }
        ) {
            InModuleScope SnippetPredictor.PSReadLine -Parameters @{ Failure = $Failure; ActionPreference = $ActionPreference } {
                $script:cleanupFailure = $Failure
                $script:sourceCleanupError = [System.Management.Automation.ErrorRecord]::new(
                    [System.InvalidOperationException]::new('single cleanup failure'),
                    'OriginalCleanupError',
                    [System.Management.Automation.ErrorCategory]::InvalidOperation,
                    'original target'
                )
                Mock Clear-SnippetPredictorKeyHandlerBinding {
                    if ($script:cleanupFailure -ceq 'bindings') { throw $script:sourceCleanupError }
                }
                Mock Remove-SnippetPredictorHistoryFilter {
                    if ($script:cleanupFailure -ceq 'history') { throw $script:sourceCleanupError }
                }
                try {
                    $caught = try { Disable-SnippetPredictorKeyHandler -ErrorAction $ActionPreference } catch { $_ }
                    $caught | Should -Not -BeNullOrEmpty
                    [object]::ReferenceEquals($caught.Exception, $script:sourceCleanupError.Exception) | Should -BeTrue
                    $caught.FullyQualifiedErrorId | Should -Match '^OriginalCleanupError'
                    $caught.CategoryInfo.Category | Should -Be $script:sourceCleanupError.CategoryInfo.Category
                    $caught.TargetObject | Should -Be 'original target'
                    Should -Invoke Clear-SnippetPredictorKeyHandlerBinding -Times 1 -Exactly
                    Should -Invoke Remove-SnippetPredictorHistoryFilter -Times 1 -Exactly
                }
                finally {
                    $script:cleanupFailure = $null
                }
            }
        }
        It 'should report both cleanup errors with ErrorAction <ActionPreference>' -TestCases @(
            @{ ActionPreference = 'Continue' }
            @{ ActionPreference = 'Stop' }
            @{ ActionPreference = 'SilentlyContinue' }
        ) {
            InModuleScope SnippetPredictor.PSReadLine -Parameters @{ ActionPreference = $ActionPreference } {
                $script:cleanupFailure = 'both'
                $script:bindingCleanupError = [System.Management.Automation.ErrorRecord]::new(
                    [System.InvalidOperationException]::new('key cleanup failure'),
                    'OriginalBindingError',
                    [System.Management.Automation.ErrorCategory]::InvalidOperation,
                    'binding target'
                )
                $script:historyCleanupError = [System.Management.Automation.ErrorRecord]::new(
                    [System.ArgumentException]::new('history cleanup failure'),
                    'OriginalHistoryError',
                    [System.Management.Automation.ErrorCategory]::InvalidArgument,
                    'history target'
                )
                Mock Clear-SnippetPredictorKeyHandlerBinding {
                    if ($script:cleanupFailure -ceq 'both') { throw $script:bindingCleanupError }
                }
                Mock Remove-SnippetPredictorHistoryFilter {
                    if ($script:cleanupFailure -ceq 'both') { throw $script:historyCleanupError }
                }
                try {
                    $caught = try { Disable-SnippetPredictorKeyHandler -ErrorAction $ActionPreference } catch { $_ }
                    $caught.Exception | Should -BeOfType ([System.AggregateException])
                    $caught.FullyQualifiedErrorId | Should -Match '^SnippetPredictorCleanupFailed'
                    $caught.Exception.InnerExceptions.Count | Should -Be 2
                    [object]::ReferenceEquals($caught.Exception.InnerExceptions[0], $script:bindingCleanupError.Exception) | Should -BeTrue
                    [object]::ReferenceEquals($caught.Exception.InnerExceptions[1], $script:historyCleanupError.Exception) | Should -BeTrue
                    $caught.TargetObject.Count | Should -Be 2
                    $caught.TargetObject[0].FullyQualifiedErrorId | Should -Be 'OriginalBindingError'
                    $caught.TargetObject[1].FullyQualifiedErrorId | Should -Be 'OriginalHistoryError'
                    $caught.TargetObject[0].TargetObject | Should -Be 'binding target'
                    $caught.TargetObject[1].TargetObject | Should -Be 'history target'
                    Should -Invoke Clear-SnippetPredictorKeyHandlerBinding -Times 1 -Exactly
                    Should -Invoke Remove-SnippetPredictorHistoryFilter -Times 1 -Exactly
                }
                finally {
                    $script:cleanupFailure = $null
                }
            }
        }
        It 'should restore history when the module is removed' {
            Enable-SnippetPredictorKeyHandler -ExcludeSnippetsFromHistory
            $handler = (Get-PSReadLineOption).AddToHistoryHandler
            try {
                Remove-Module SnippetPredictor -Force
                [object]::ReferenceEquals((Get-PSReadLineOption).AddToHistoryHandler, $originalHistoryHandler) | Should -BeTrue
                $handler.Invoke($historySnippet) | Should -Be ([Microsoft.PowerShell.AddToHistoryOption]::MemoryAndFile)
            }
            finally {
                Import-Module $historyModulePath -Global
            }
        }
    }
    BeforeAll {
        $originalConfigPath = $env:SNIPPET_PREDICTOR_CONFIG
        $configFilePath = Join-Path $PSScriptRoot '.snippet-predictor.json'
        $originalConfigBytes = [System.IO.File]::ReadAllBytes($configFilePath)
        $env:SNIPPET_PREDICTOR_CONFIG = $PSScriptRoot
    }
    AfterAll {
        try {
            [System.IO.File]::WriteAllBytes($configFilePath, $originalConfigBytes)
        }
        finally {
            Remove-Item Env:SNIPPET_PREDICTOR_CONFIG -ErrorAction SilentlyContinue
            if ($originalConfigPath) {
                $env:SNIPPET_PREDICTOR_CONFIG = $originalConfigPath
            }
        }
    }
    Context 'Get-Snippet' {
        It 'Given the Get-Snippet command, it should return a snippet' {
            Get-Snippet | Should -Be $null
        }
    }
    Context 'Group identifier' {
        BeforeEach {
            [System.IO.File]::WriteAllText($configFilePath, '{"Snippets":[]}')
        }
        It 'should accept <Name> identifiers' -TestCases @(
            @{ Name = 'one-character'; Group = 'a' }
            @{ Name = 'twelve-character'; Group = 'abcdefghijkl' }
        ) {
            Add-Snippet 'git status' -Group $Group
            $entry = Get-Snippet
            $entry.Group -is [string[]] | Should -BeTrue
            $entry.Group.Count | Should -Be 1
            $entry.Group[0] | Should -Be $Group
        }
        It 'should reject <Name> without changing the configuration' -TestCases @(
            @{ Name = 'an empty identifier'; Group = '' }
            @{ Name = 'an identifier longer than twelve characters'; Group = 'abcdefghijklm' }
            @{ Name = 'an identifier ending in LF'; Group = "git`n" }
            @{ Name = 'an identifier ending in CR'; Group = "git`r" }
            @{ Name = 'an identifier ending in CRLF'; Group = "git`r`n" }
            @{ Name = 'a non-ASCII identifier'; Group = 'é' }
        ) {
            $original = [System.IO.File]::ReadAllText($configFilePath)

            { Add-Snippet 'git status' -Group $Group -ErrorAction Stop } | Should -Throw

            [System.IO.File]::ReadAllText($configFilePath) | Should -Be $original
        }
        It 'should preserve multiple group IDs in order when adding a snippet' {
            $groups = @('git', 'work')
            Add-Snippet 'git status' -Group $groups

            $entry = Get-Snippet
            $entry.Group -is [string[]] | Should -BeTrue
            $entry.Group.Count | Should -Be 2
            $entry.Group[0] | Should -Be 'git'
            $entry.Group[1] | Should -Be 'work'

            $saved = [System.IO.File]::ReadAllText($configFilePath) | ConvertFrom-Json
            ConvertTo-Json -InputObject $saved.Snippets[0].Group -Compress | Should -Be '["git","work"]'
        }
        It 'should return null for a snippet with no groups' {
            Add-Snippet 'git status'

            (Get-Snippet).Group | Should -Be $null
        }
        It 'should accept multiple group IDs positionally' {
            Add-Snippet 'git status' 'status' @('git', 'work')

            $entry = Get-Snippet
            $entry.Group.Count | Should -Be 2
            $entry.Group[0] | Should -Be 'git'
            $entry.Group[1] | Should -Be 'work'
        }
        It 'should accept multiple group IDs from pipeline properties' {
            [pscustomobject]@{
                Snippet = 'git status'
                Tooltip = 'status'
                Group   = @('git', 'work')
            } | Add-Snippet

            $entry = Get-Snippet
            $entry.Group.Count | Should -Be 2
            $entry.Group[0] | Should -Be 'git'
            $entry.Group[1] | Should -Be 'work'
        }
        It 'should accept nine case-distinct group IDs' {
            $groups = @('Git', 'git', 'work', 'ops', 'dev', 'qa', 'ci', 'db', 'docs')
            Add-Snippet 'git status' -Group $groups

            $entry = Get-Snippet
            $entry.Group.Count | Should -Be 9
            ($entry.Group -join ',') | Should -Be ($groups -join ',')
        }
        It 'should reject <Name> group memberships without changing the configuration' -TestCases @(
            @{ Name = 'an empty array'; Groups = @() }
            @{ Name = 'duplicate IDs'; Groups = @('git', 'git') }
            @{ Name = 'more than nine IDs'; Groups = @('g0', 'g1', 'g2', 'g3', 'g4', 'g5', 'g6', 'g7', 'g8', 'g9') }
        ) {
            $original = [System.IO.File]::ReadAllText($configFilePath)

            { Add-Snippet 'git status' -Group $Groups -ErrorAction Stop } | Should -Throw

            [System.IO.File]::ReadAllText($configFilePath) | Should -Be $original
        }
    }
    Context 'Group JSON schema' {
        It 'should accept <Name> group values' -TestCases @(
            @{ Name = 'a legacy scalar'; Json = '{"Snippets":[{"Snippet":"git status","Group":"git"}]}' }
            @{ Name = 'an ordered array'; Json = '{"Snippets":[{"Snippet":"git status","Group":["git","work"]}]}' }
            @{ Name = 'case-distinct IDs'; Json = '{"Snippets":[{"Snippet":"git status","Group":["Git","git"]}]}' }
        ) {
            Test-Json -Json $Json -SchemaFile (Join-Path $PSScriptRoot '..\schemas\snippet-predictor.schema.json') | Should -BeTrue
        }
        It 'should reject <Name> group values' -TestCases @(
            @{ Name = 'an empty array'; Json = '{"Snippets":[{"Snippet":"git status","Group":[]}]}' }
            @{ Name = 'duplicate IDs'; Json = '{"Snippets":[{"Snippet":"git status","Group":["git","git"]}]}' }
            @{ Name = 'more than nine IDs'; Json = '{"Snippets":[{"Snippet":"git status","Group":["g0","g1","g2","g3","g4","g5","g6","g7","g8","g9"]}]}' }
        ) {
            { Test-Json -Json $Json -SchemaFile (Join-Path $PSScriptRoot '..\schemas\snippet-predictor.schema.json') } | Should -Throw
        }
    }
    Context 'Add-Snippet' {
        BeforeEach {
            [System.IO.File]::WriteAllText($configFilePath, '{"Snippets":[]}')
        }
        AfterEach {
            [System.IO.File]::WriteAllText($configFilePath, '{"Snippets":[]}')
        }
        It 'Given the Add-Snippet command, it should add a snippet' {
            Add-Snippet 'echo Hello' 'say Hello'
            $snippets = Get-Snippet
            $snippets.Count | Should -Be 1
            $snippets[0].Snippet | Should -Be 'echo Hello'
            $snippets[0].Tooltip | Should -Be 'say Hello'
        }
        It 'should reject a snippet already registered without changing the configuration' {
            Add-Snippet 'git status' 'original' -Group git
            $original = [System.IO.File]::ReadAllText($configFilePath)

            { Add-Snippet 'git status' 'different tooltip' -Group work -ErrorAction Stop } | Should -Throw

            [System.IO.File]::ReadAllText($configFilePath) | Should -Be $original
        }
        It 'should reject duplicate snippet text in one pipeline batch without changing the configuration' {
            $original = [System.IO.File]::ReadAllText($configFilePath)
            $entries = @(
                [pscustomobject]@{ Snippet = 'git status'; Tooltip = 'first'; Group = 'git' }
                [pscustomobject]@{ Snippet = 'git status'; Tooltip = 'second'; Group = 'work' }
            )

            { $entries | Add-Snippet -ErrorAction Stop } | Should -Throw

            [System.IO.File]::ReadAllText($configFilePath) | Should -Be $original
        }
        It 'should reject an existing config with duplicate snippet text without changing it' {
            $original = '{"Snippets":[{"Snippet":"git status","Group":"git"},{"Snippet":"git status","Group":"work"}]}'
            [System.IO.File]::WriteAllText($configFilePath, $original)

            { Add-Snippet 'git log' -ErrorAction Stop } | Should -Throw

            [System.IO.File]::ReadAllText($configFilePath) | Should -Be $original
        }
        It 'should distinguish snippet text by case and whitespace' {
            Add-Snippet 'git status'
            Add-Snippet 'Git status'
            Add-Snippet 'git status '

            @(Get-Snippet).Count | Should -Be 3
        }
    }
    Context 'Remove-Snippet' {
        It 'Given the Remove-Snippet command, it should remove a snippet' {
            Remove-Snippet 'echo Hello'
            Get-Snippet | Should -Be $null
        }
    }
    Context 'Set-Snippet' {
        BeforeEach {
            [System.IO.File]::WriteAllText(
                $configFilePath,
                '{"SearchCaseSensitive":true,"PredictOnlyWithIdentifier":true,"Snippets":[{"Snippet":"git status","Tooltip":"status","Group":["git","work"],"PredictionContexts":["Command"]},{"Snippet":"git log","Tooltip":"log","Group":"git","PredictionContexts":["Pipeline"]}]}'
            )
        }
        It 'should replace the selected fields while preserving the others and config settings' {
            Set-Snippet 'git status' -NewSnippet 'git status --short' -Tooltip ''

            $entries = @(Get-Snippet)
            $entries.Count | Should -Be 2
            $entries[0].Snippet | Should -Be 'git status --short'
            $entries[0].Tooltip | Should -Be ''
            $entries[0].Group.Count | Should -Be 2
            ($entries[0].Group -join ',') | Should -Be 'git,work'
            [int]$entries[0].PredictionContexts | Should -Be 1

            $config = [System.IO.File]::ReadAllText($configFilePath) | ConvertFrom-Json
            $config.SearchCaseSensitive | Should -BeTrue
            $config.PredictOnlyWithIdentifier | Should -BeTrue
        }
        It 'should emit no output after updating snippets' {
            $output = Set-Snippet 'git status' -Tooltip 'updated'

            @($output).Count | Should -Be 0
        }
        It 'should accept a pipeline of snippet records and apply the same updates' {
            Get-Snippet | Set-Snippet -Tooltip 'updated' -Group @('shared', 'work')

            $entries = @(Get-Snippet)
            $entries.Count | Should -Be 2
            $entries[0].Tooltip | Should -Be 'updated'
            $entries[1].Tooltip | Should -Be 'updated'
            ($entries[0].Group -join ',') | Should -Be 'shared,work'
            ($entries[1].Group -join ',') | Should -Be 'shared,work'
        }
        It 'should clear groups only when Group is explicitly null' {
            Set-Snippet 'git status' -Group $null

            (Get-Snippet | Where-Object Snippet -CEQ 'git status').Group | Should -BeNullOrEmpty
            (Get-Snippet | Where-Object Snippet -CEQ 'git log').Group | Should -Be 'git'
        }
        It 'should update prediction contexts without changing other entries' {
            Set-Snippet 'git status' -PredictionContexts Command, Pipeline

            [int](Get-Snippet | Where-Object Snippet -CEQ 'git status').PredictionContexts | Should -Be 3
            [int](Get-Snippet | Where-Object Snippet -CEQ 'git log').PredictionContexts | Should -Be 2
        }
        It 'should reject update fields bound from pipeline properties' {
            $parameter = (Get-Command Set-Snippet).Parameters['Tooltip']
            $attributes = $parameter.Attributes | Where-Object { $_ -is [System.Management.Automation.ParameterAttribute] }

            $attributes.Count | Should -Be 1
            $attributes[0].ValueFromPipelineByPropertyName | Should -BeFalse
        }
        It 'should reject an invocation without update fields' {
            { Set-Snippet 'git status' -ErrorAction Stop } | Should -Throw
        }
        It 'should reject missing targets without partially changing the config' {
            $original = [System.IO.File]::ReadAllText($configFilePath)

            { @('git status', 'missing') | Set-Snippet -Tooltip 'updated' -ErrorAction Stop } | Should -Throw

            [System.IO.File]::ReadAllText($configFilePath) | Should -Be $original
        }
        It 'should reject blank replacement snippets without changing the config' {
            $original = [System.IO.File]::ReadAllText($configFilePath)

            { Set-Snippet 'git status' -NewSnippet '   ' -ErrorAction Stop } | Should -Throw

            [System.IO.File]::ReadAllText($configFilePath) | Should -Be $original
        }
        It 'should reject a replacement that duplicates another snippet without changing the config' {
            $original = [System.IO.File]::ReadAllText($configFilePath)

            { Set-Snippet 'git status' -NewSnippet 'git log' -ErrorAction Stop } | Should -Throw

            [System.IO.File]::ReadAllText($configFilePath) | Should -Be $original
        }
        It 'should reject an empty group array without changing the config' {
            $original = [System.IO.File]::ReadAllText($configFilePath)

            { Set-Snippet 'git status' -Group @() -ErrorAction Stop } | Should -Throw

            [System.IO.File]::ReadAllText($configFilePath) | Should -Be $original
        }
        It 'should reject duplicate groups without changing the config' {
            $original = [System.IO.File]::ReadAllText($configFilePath)

            { Set-Snippet 'git status' -Group @('git', 'git') -ErrorAction Stop } | Should -Throw

            [System.IO.File]::ReadAllText($configFilePath) | Should -Be $original
        }
        It 'should reject invalid prediction contexts without changing the config' {
            $original = [System.IO.File]::ReadAllText($configFilePath)

            { Set-Snippet 'git status' -PredictionContexts Command, Command -ErrorAction Stop } | Should -Throw

            [System.IO.File]::ReadAllText($configFilePath) | Should -Be $original
        }
    }
    Context 'PredictionContexts' {
        BeforeEach {
            [System.IO.File]::WriteAllText($configFilePath, '{"Snippets":[]}')
        }
        It 'should keep PredictionContexts optional and named-only' {
            $parameter = (Get-Command Add-Snippet).Parameters['PredictionContexts']
            $attributes = $parameter.Attributes | Where-Object { $_ -is [System.Management.Automation.ParameterAttribute] }

            $attributes.Count | Should -Be 1
            $attributes[0].Mandatory | Should -BeFalse
            $attributes[0].Position | Should -Be ([int]::MinValue)
            $attributes[0].ValueFromPipelineByPropertyName | Should -BeTrue
        }
        It 'should default existing positional arguments to Command' {
            Add-Snippet 'git status' 'status' 'git'
            $snippet = Get-Snippet

            $snippet.Snippet | Should -Be 'git status'
            $snippet.Tooltip | Should -Be 'status'
            $snippet.Group -is [string[]] | Should -BeTrue
            $snippet.Group[0] | Should -Be 'git'
            [int]$snippet.PredictionContexts | Should -Be 1
        }
        It 'should save <Contexts> as <ExpectedJson>' -TestCases @(
            @{ Contexts = @('Command'); Expected = 1; ExpectedJson = '["Command"]' }
            @{ Contexts = @('Pipeline'); Expected = 2; ExpectedJson = '["Pipeline"]' }
            @{ Contexts = @('Command', 'Pipeline'); Expected = 3; ExpectedJson = '["Command","Pipeline"]' }
            @{ Contexts = @('Pipeline', 'Command'); Expected = 3; ExpectedJson = '["Command","Pipeline"]' }
            @{ Contexts = @('command', 'pIpElInE'); Expected = 3; ExpectedJson = '["Command","Pipeline"]' }
            @{ Contexts = @('IdentifierOnly'); Expected = 0; ExpectedJson = '"IdentifierOnly"' }
        ) {
            Add-Snippet 'git status' -PredictionContexts $Contexts
            $snippet = Get-Snippet
            [int]$snippet.PredictionContexts | Should -Be $Expected

            $json = [System.IO.File]::ReadAllText($configFilePath) | ConvertFrom-Json
            ConvertTo-Json -InputObject $json.Snippets[0].PredictionContexts -Compress |
                Should -Be $ExpectedJson
        }
        It 'should reject <Contexts> without changing the configuration' -TestCases @(
            @{ Contexts = $null }
            @{ Contexts = @() }
            @{ Contexts = @('') }
            @{ Contexts = @(' ') }
            @{ Contexts = @('Unsupported') }
            @{ Contexts = @('IdentifierOnly', 'Command') }
            @{ Contexts = @('Pipeline', 'IdentifierOnly') }
            @{ Contexts = @('Command', 'Pipeline', 'IdentifierOnly') }
            @{ Contexts = @(4) }
            @{ Contexts = @(-1) }
            @{ Contexts = @('Command', 'Command') }
            @{ Contexts = @('Pipeline', 'Pipeline') }
            @{ Contexts = @('Command', 'command') }
            @{ Contexts = @('Command', 'Pipeline', 'Command') }
            @{ Contexts = @('IdentifierOnly', 'IdentifierOnly') }
            @{ Contexts = @(3, 1) }
            @{ Contexts = @(2, 3) }
            @{ Contexts = @(3, 3) }
        ) {
            $original = [System.IO.File]::ReadAllText($configFilePath)

            { Add-Snippet 'git status' -PredictionContexts $Contexts -ErrorAction Stop } | Should -Throw

            [System.IO.File]::ReadAllText($configFilePath) | Should -Be $original
        }
        It 'should reject repeated registration when prediction contexts differ without changing the configuration' {
            Add-Snippet 'git status' -Group git -PredictionContexts Command, Pipeline
            $original = [System.IO.File]::ReadAllText($configFilePath)

            { Add-Snippet 'git status' -Group git -PredictionContexts Pipeline -ErrorAction Stop } | Should -Throw

            [System.IO.File]::ReadAllText($configFilePath) | Should -Be $original
        }
        It 'should retain contexts from pipeline properties for every input record' {
            @(
                [pscustomobject]@{ Snippet = 'git status'; Tooltip = 'status'; PredictionContexts = @('Command') }
                [pscustomobject]@{ Snippet = 'Select-Object Name'; Tooltip = 'select'; PredictionContexts = @('Pipeline') }
                [pscustomobject]@{ Snippet = 'git log'; Tooltip = 'log'; PredictionContexts = @('Command', 'Pipeline') }
                [pscustomobject]@{ Snippet = 'git push'; Tooltip = 'push'; PredictionContexts = 'IdentifierOnly' }
                [pscustomobject]@{ Snippet = 'git diff'; Tooltip = 'diff' }
            ) | Add-Snippet

            $snippets = @(Get-Snippet)
            $snippets.Count | Should -Be 5
            [int]$snippets[0].PredictionContexts | Should -Be 1
            [int]$snippets[1].PredictionContexts | Should -Be 2
            [int]$snippets[2].PredictionContexts | Should -Be 3
            [int]$snippets[3].PredictionContexts | Should -Be 0
            [int]$snippets[4].PredictionContexts | Should -Be 1
        }
        It 'should retain Get-Snippet permissions when copying and later removing entries' {
            Add-Snippet 'git status' -Group @('test', 'work') -PredictionContexts Command
            Add-Snippet 'Select-Object Name' -Group test -PredictionContexts Pipeline
            Add-Snippet 'git log' -Group test -PredictionContexts Command, Pipeline
            Add-Snippet 'git push' -Group test -PredictionContexts IdentifierOnly
            $original = @(Get-Snippet)
            [System.IO.File]::WriteAllText($configFilePath, '{"Snippets":[]}')

            $original | Add-Snippet
            $copied = @(Get-Snippet)
            $copied.Count | Should -Be 4
            for ($index = 0; $index -lt $original.Count; $index++) {
                $copied[$index].Snippet | Should -Be $original[$index].Snippet
                $copied[$index].Tooltip | Should -Be $original[$index].Tooltip
                $copied[$index].Group -is [string[]] | Should -BeTrue
                $copied[$index].Group.Count | Should -Be $original[$index].Group.Count
                ($copied[$index].Group -join ',') | Should -Be ($original[$index].Group -join ',')
                $copied[$index].PredictionContexts | Should -Be $original[$index].PredictionContexts
            }

            Add-Snippet 'git diff'
            Remove-Snippet 'git diff'
            $retained = @(Get-Snippet)
            $retained.Count | Should -Be 4
            for ($index = 0; $index -lt $original.Count; $index++) {
                $retained[$index].PredictionContexts | Should -Be $original[$index].PredictionContexts
            }
        }
    }
}
