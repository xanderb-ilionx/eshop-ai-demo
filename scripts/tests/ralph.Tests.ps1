#requires -Version 7
# The bounded loop with a fake agent and fake checks in a throwaway repository: no model, no credits, no Docker.

BeforeAll {
    $script:ralph = (Resolve-Path (Join-Path $PSScriptRoot '..' 'ralph.ps1')).Path

    function New-Repo {
        $repo = Join-Path ([System.IO.Path]::GetTempPath()) ('ralph-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
        $files = @{
            'openspec/changes/demo/tasks.md' = "# Tasks`n`n- [ ] 1.1 First`n  - **AC-1.1.1** GIVEN a WHEN b THEN c`n- [ ] 1.2 Second`n"
            'src/a.txt'                      = 'x'
            'tests/OldTests.cs'              = 'old'
            '.gitignore'                     = "artifacts/`n*.received.json`n"
        }
        foreach ($name in $files.Keys) {
            $full = Join-Path $repo $name
            $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $full)
            Set-Content -LiteralPath $full -Value $files[$name] -NoNewline
        }
        git -C $repo init -q -b work
        git -C $repo config user.email t@example.invalid
        git -C $repo config user.name t
        git -C $repo config core.autocrlf false
        git -C $repo add -A
        git -C $repo commit -q -m init
        return $repo
    }

    # $Agent runs in the repository with $prompt and $n (which call this is). 'tick <id>' ticks a task.
    function Invoke-Ralph([string]$Agent, [string]$Options = '') {
        $fake = Join-Path $script:work 'agent.ps1'
        Set-Content -LiteralPath $fake -Encoding utf8 -Value @"
param([string]`$prompt)
`$count = Join-Path '$script:work' 'calls'
Add-Content -LiteralPath `$count -Value 'call'
`$n = @(Get-Content -LiteralPath `$count).Count
Set-Content -LiteralPath (Join-Path '$script:work' "prompt-`$n.txt") -Value `$prompt
function tick([string]`$id) { `$f = 'openspec/changes/demo/tasks.md'; (Get-Content `$f -Raw).Replace("- [ ] `$id", "- [x] `$id") | Set-Content `$f -NoNewline }
`$cost = 0.5
$Agent
"{```"costUsd```": `$(`$cost.ToString([cultureinfo]::InvariantCulture))}"
"@
        $checks = "@(@{ name = 'build'; run = 'if (Test-Path src/broken.txt) { ''does not compile''; exit 1 }' }, " +
            "@{ name = 'golden-master'; run = 'if (Test-Path tests/S.received.json) { exit 1 }' })"
        Push-Location $script:repo
        try { $out = pwsh -NoProfile -NonInteractive -Command "& '$script:ralph' -Change demo -AgentScript '$fake' -Checks $checks $Options; exit `$LASTEXITCODE" 2>&1 }
        finally { Pop-Location }
        $code = $LASTEXITCODE
        $file = Get-ChildItem -Path (Join-Path $script:repo 'artifacts/ralph/*/summary.json') -ErrorAction SilentlyContinue | Select-Object -First 1
        [pscustomobject]@{ Code = $code; Out = ($out | Out-String); Summary = $(if ($file) { Get-Content $file -Raw | ConvertFrom-Json }); Calls = @(Get-Content (Join-Path $script:work 'calls') -ErrorAction SilentlyContinue).Count }
    }

    function Get-Prompt([int]$n) { Get-Content -LiteralPath (Join-Path $script:work "prompt-$n.txt") -Raw }
    function Get-Tasks { Get-Content -LiteralPath (Join-Path $script:repo 'openspec/changes/demo/tasks.md') -Raw }
}

Describe 'ralph.ps1' {
    BeforeEach {
        $script:repo = New-Repo
        $script:work = Join-Path ([System.IO.Path]::GetTempPath()) ('ralph-work-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
        $null = New-Item -ItemType Directory -Path $script:work
    }
    AfterEach { Remove-Item -LiteralPath $script:repo, $script:work -Recurse -Force -ErrorAction SilentlyContinue }

    It 'does one task per agent process and finishes when all are ticked and green' {
        $r = Invoke-Ralph 'Set-Content "src/$n.txt" $n; tick "1.$n"'
        $r.Code | Should -Be 0 -Because $r.Out
        $r.Summary.status | Should -Be 'finished'
        $r.Summary.iterations | Should -Be 2
        $r.Summary.costUsd | Should -Be 1
        @(git -C $script:repo log --format=%s).Count | Should -Be 3
        git -C $script:repo status --porcelain | Should -BeNullOrEmpty
        Get-Prompt 1 | Should -Match 'AC-1.1.1'
        Get-Prompt 1 | Should -Not -Match '1\.2 Second'
    }

    It 'does not believe a tick while a check is red, and gives the failure to the next attempt' {
        $r = Invoke-Ralph 'if ($n -eq 1) { Set-Content src/broken.txt 1; tick 1.1 } elseif ($n -eq 2) { Remove-Item src/broken.txt; Set-Content src/ok.txt 1; tick 1.1 } else { Set-Content src/b.txt 1; tick 1.2 }'
        $r.Code | Should -Be 0 -Because $r.Out
        $r.Summary.log[0].passed | Should -BeFalse
        $r.Summary.log[0].ticked | Should -BeTrue
        $r.Summary.log[1].task | Should -Be '1.1'
        Get-Prompt 2 | Should -Match 'does not compile'
        Get-Prompt 3 | Should -Not -Match 'does not compile'
    }

    It 'stops at the iteration limit and leaves the tick off' {
        $r = Invoke-Ralph 'Set-Content src/broken.txt $n; tick 1.1' '-MaxIterations 2'
        $r.Code | Should -Be 2
        $r.Calls | Should -Be 2
        $r.Summary.reason | Should -Match '2 iterations'
        Get-Tasks | Should -Not -Match '\[x\]'
    }

    It 'stops when the budget is used' {
        $r = Invoke-Ralph 'Set-Content src/broken.txt $n' '-MaxBudgetUsd 1'
        $r.Code | Should -Be 2
        $r.Calls | Should -Be 2
        $r.Summary.reason | Should -Match 'budget'
    }

    It 'stops when an iteration changes nothing' {
        $r = Invoke-Ralph '"I am done"'
        $r.Code | Should -Be 2
        $r.Calls | Should -Be 1
        $r.Summary.reason | Should -Match 'changed nothing'
    }

    It 'does not accept work that is not ticked' {
        $r = Invoke-Ralph 'Set-Content src/$n.txt $n' '-MaxIterations 1'
        $r.Code | Should -Be 2
        $r.Summary.log[0].failedChecks | Should -Be 'not-ticked'
    }

    It 'refuses a changed test: <Name>' -ForEach @(
        @{ Name = 'committed test'; Agent = 'Set-Content tests/OldTests.cs weaker; tick 1.1'; File = 'tests/OldTests.cs' }
        @{ Name = 'deleted test'; Agent = 'Remove-Item tests/OldTests.cs; tick 1.1'; File = 'tests/OldTests.cs' }
        @{ Name = 'accepted snapshot'; Agent = 'Set-Content tests/S.verified.json 1; tick 1.1'; File = 'tests/S.verified.json' }
    ) {
        $r = Invoke-Ralph $Agent '-MaxIterations 1'
        $r.Code | Should -Be 2
        $r.Summary.log[0].failedChecks | Should -Be 'guard-rails'
        Get-Tasks | Should -Not -Match '\[x\]'
    }

    It 'allows a new test file' {
        $r = Invoke-Ralph 'Set-Content "tests/New$n.cs" 1; tick "1.$n"'
        $r.Code | Should -Be 0 -Because $r.Out
    }

    It 'keeps the contract: other ticks and rewritten criteria are put back' {
        $r = Invoke-Ralph 'Set-Content src/b.txt 1; tick 1.1; tick 1.2; $f = "openspec/changes/demo/tasks.md"; (Get-Content $f -Raw).Replace("THEN c", "THEN anything") | Set-Content $f -NoNewline' '-MaxIterations 1'
        $r.Code | Should -Be 2
        $r.Summary.log[0].failedChecks | Should -Be 'guard-rails'
        Get-Tasks | Should -Match 'THEN c'
        Get-Tasks | Should -Not -Match '\[x\]'
    }

    It 'keeps only the tick of its own task' {
        $r = Invoke-Ralph 'Set-Content src/b.txt 1; tick 1.1; tick 1.2' '-MaxIterations 1'
        $r.Summary.log[0].passed | Should -BeTrue
        Get-Tasks | Should -Match '\[x\] 1\.1'
        Get-Tasks | Should -Match '\[ \] 1\.2'
    }

    It 'stops for a person when only the golden master is red' {
        $r = Invoke-Ralph 'Set-Content src/b.txt 1; Set-Content tests/S.received.json 1; tick 1.1'
        $r.Code | Should -Be 3
        $r.Calls | Should -Be 1
        $r.Summary.reason | Should -Match 'S\.received\.json'
    }

    It 'stops when the agent commits' {
        $r = Invoke-Ralph 'Set-Content src/b.txt 1; git add -A; git commit -q -m sneaky; tick 1.1'
        $r.Code | Should -Be 1
        $r.Summary.reason | Should -Match 'committed'
    }

    It 'ends an agent that runs too long' {
        $r = Invoke-Ralph 'Start-Sleep 60' '-TimeoutSeconds 10'
        $r.Code | Should -Be 1
        $r.Summary.reason | Should -Match 'longer than 10s'
    }

    It 'starts no agent when <Name>' -ForEach @(
        @{ Name = 'a check is already red'; Prepare = { Set-Content src/broken.txt 1; git add -A; git commit -q -m red } }
        @{ Name = 'the working tree has changes'; Prepare = { Set-Content src/a.txt changed } }
        @{ Name = 'the branch is main'; Prepare = { git branch -m main } }
    ) {
        Push-Location $script:repo
        try { & $Prepare } finally { Pop-Location }
        $r = Invoke-Ralph 'tick 1.1'
        $r.Code | Should -Be 1
        $r.Calls | Should -Be 0
    }

    It 'keeps the short path of a mapped drive' -Skip:(-not $IsWindows) {
        $letter = 'Z', 'Y', 'X', 'W', 'V' | Where-Object { -not (Test-Path "${_}:\") } | Select-Object -First 1
        subst "${letter}:" $script:repo
        $real = $script:repo
        try {
            $script:repo = "${letter}:\"
            $r = Invoke-Ralph 'Set-Content src/dir.txt (Get-Location).Path; tick 1.1' '-MaxIterations 1'
            $r.Summary.log[0].passed | Should -BeTrue -Because $r.Out
            Get-Content (Join-Path $real 'src/dir.txt') | Should -BeLike "${letter}:*"
        }
        finally { $script:repo = $real; subst "${letter}:" /d }
    }

    It 'runs from a subfolder' {
        Push-Location (Join-Path $script:repo 'src')
        try { $out = pwsh -NoProfile -File $script:ralph -Change demo -DryRun | Out-String } finally { Pop-Location }
        $LASTEXITCODE | Should -Be 0
        $out | Should -Match '1\.1 First'
    }

    It 'starts nothing with -DryRun' {
        $r = Invoke-Ralph 'tick 1.1' '-DryRun'
        $r.Code | Should -Be 0
        $r.Calls | Should -Be 0
        $r.Out | Should -Match '1\.1 First'
    }
}
