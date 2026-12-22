<#
.SYNOPSIS
    Bounded agent loop over the tasks of one OpenSpec change: one new agent process per iteration, one task per
    iteration, and this script, not the agent, decides whether a task is done.
.DESCRIPTION
    Per iteration:
      1. take the first open task of openspec/changes/<Change>/tasks.md;
      2. start a new agent process (claude or copilot, non-interactive) with only that task, and the failed checks of the
         previous attempt if there was one;
      3. run the checks: guard rails untouched, build, unit tests, arch tests, golden master;
      4. the agent ticked the task and every check is green: keep the tick and commit locally. Otherwise undo the tick;
         the next iteration gets the same task and the failures.

    The loop is finished only when every task is ticked and every check is green. It stops earlier when a limit is
    reached (iterations, budget), when an iteration changes nothing, when a person has to accept a golden master
    snapshot, or on an error of the agent or the script. It never pushes and never accepts a snapshot.

    The checks also run once before the first agent starts, so a red branch or a stopped Docker costs nothing.

    Cost: every iteration uses your subscription or credits. -DryRun shows the plan and starts nothing.

    Exit code: 0 finished, 1 error, 2 a limit or no progress, 3 a person has to accept a snapshot.
.PARAMETER Change
    Folder name under openspec/changes/.
.PARAMETER AgentHost
    claude or copilot.
.PARAMETER Model
    Model for the agent; default the host's own.
.PARAMETER MaxIterations
    Hard limit on agent processes.
.PARAMETER MaxBudgetUsd
    Claude: budget for the whole loop. Each iteration gets what is left as --max-budget-usd. Claude checks that limit
    between steps, so the last step can go slightly over it.
.PARAMETER MaxPremiumRequests
    Copilot: no new iteration starts once this many premium requests are used.
.PARAMETER MaxTurns
    Claude: turns per iteration.
.PARAMETER TimeoutSeconds
    Time limit per agent process.
.PARAMETER PluginDir
    Plugin folders to load, for a toolkit checkout that is not installed as a plugin.
.PARAMETER Checks
    Checks to run after an iteration, in order: @{ name = '...'; run = '<PowerShell command>' }. When the check named
    build fails, the rest is skipped.
.PARAMETER AgentScript
    A PowerShell script to run instead of a host CLI; it gets the prompt as its argument and prints one JSON line with
    costUsd. Used by the tests.
.PARAMETER DryRun
    Show the open tasks, limits and checks, and stop.
.EXAMPLE
    pwsh -File scripts/ralph.ps1 -Change add-cancel-after-payment -DryRun
.EXAMPLE
    pwsh -File scripts/ralph.ps1 -Change add-cancel-after-payment -MaxIterations 5 -MaxBudgetUsd 5
#>
#requires -Version 7
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]*$')][string]$Change,
    [ValidateSet('claude', 'copilot')][string]$AgentHost = 'claude',
    [string]$Model,
    [ValidateRange(1, 20)][int]$MaxIterations = 5,
    [ValidateRange(0.1, 50)][double]$MaxBudgetUsd = 5,
    [ValidateRange(1, 50)][int]$MaxPremiumRequests = 5,
    [ValidateRange(1, 200)][int]$MaxTurns = 60,
    [ValidateRange(10, 7200)][int]$TimeoutSeconds = 1800,
    [string[]]$PluginDir = @(),
    [hashtable[]]$Checks = @(
        @{ name = 'build'; run = 'dotnet build src/Ordering.API/Ordering.API.csproj' }
        @{ name = 'unit-tests'; run = 'dotnet test --project tests/Ordering.UnitTests' }
        @{ name = 'arch-tests'; run = 'dotnet test --project tests/Ordering.ArchTests' }
        @{ name = 'golden-master'; run = 'dotnet test --project tests/Ordering.GoldenMaster' }
    ),
    [string]$AgentScript,
    [switch]$DryRun
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

# Relative to the current folder: --show-toplevel resolves a mapped drive to its long path, and then builds can fail on Windows.
$up = & git rev-parse --show-cdup 2>$null
if ($LASTEXITCODE -ne 0) { throw 'Run this inside the repository.' }
$root = (Resolve-Path -LiteralPath (Join-Path (Get-Location).Path "$up")).Path.TrimEnd('\', '/')
$tasksFile = Join-Path $root "openspec/changes/$Change/tasks.md"
if (-not (Test-Path -LiteralPath $tasksFile)) { throw "No tasks.md for change '$Change': $tasksFile" }

# Files the checks and the contract depend on. An agent that may change them can make its own work look right.
# New test files are fine; a changed or deleted committed file here fails the iteration.
$guardRails = @('tests', 'openspec', 'scripts', 'AGENTS.md', 'CLAUDE.md', '.claude', '.github', '.ai-toolkit', '.editorconfig',
    'Directory.Build.props', 'Directory.Build.targets', 'global.json')
$tasksPath = "openspec/changes/$Change/tasks.md"

function Invoke-Git([string[]]$Arguments) {
    $out = & git -C $root @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' '): $($out -join ' ')" }
    return @($out | Where-Object { $_ -isnot [System.Management.Automation.ErrorRecord] })
}

# Tasks are '- [ ] 1.1 text'; the lines under a task, up to the next task or heading, are its acceptance criteria.
function Get-Task([string]$Text) {
    $tasks = [System.Collections.Generic.List[object]]::new()
    $current = $null
    foreach ($line in ($Text -split '\r?\n')) {
        if ($line -match '^- \[([ xX])\] (\d+(?:\.\d+)*)\s+(.+)$') {
            $current = [pscustomobject]@{ Id = $Matches[2]; Title = $Matches[3].Trim(); Done = $Matches[1] -ne ' '; Body = $line }
            $tasks.Add($current)
        }
        elseif ($line -match '^#') { $current = $null }
        elseif ($current) { $current.Body += "`n$line" }
    }
    $double = @($tasks | Group-Object Id | Where-Object Count -GT 1)
    if ($double.Count -gt 0) { throw "Task id used twice in tasks.md: $($double[0].Name)" }
    return $tasks.ToArray()
}

function Get-TextWithoutTick([string]$Text) { return (($Text -replace '\r\n', "`n") -replace '(?m)^- \[[xX]\]', '- [ ]').TrimEnd() }

# The state of the working tree as one hash, without touching the real index.
function Get-TreeHash {
    $index = Join-Path ([System.IO.Path]::GetTempPath()) "ralph-$([guid]::NewGuid().ToString('N')).index"
    $env:GIT_INDEX_FILE = $index
    try {
        $null = & git -C $root read-tree HEAD 2>$null
        $null = & git -C $root add -A 2>$null
        $hash = & git -C $root write-tree 2>$null
        if (-not $hash) { throw 'git could not hash the working tree.' }
        return $hash
    }
    finally {
        $env:GIT_INDEX_FILE = $null
        Remove-Item -LiteralPath $index -Force -ErrorAction SilentlyContinue
    }
}

function Get-GuardRailChange {
    $changed = @(Invoke-Git (@('diff', '--name-only', '--no-renames', '--diff-filter=MDT', 'HEAD', '--') + $guardRails) | Where-Object { $_ -ne $tasksPath })
    $new = @(Invoke-Git @('ls-files', '--others', '--exclude-standard')) + @(Invoke-Git @('diff', '--name-only', '--diff-filter=A', 'HEAD'))
    return @($changed + @($new | Where-Object { $_ -match '\.(verified|approved)\.[^/]+$' }) | Sort-Object -Unique)
}

function Invoke-Check([string]$Dir) {
    $results = [System.Collections.Generic.List[object]]::new()
    foreach ($check in $Checks) {
        $log = Join-Path $Dir "$($check.name).log"
        $watch = [System.Diagnostics.Stopwatch]::StartNew()
        Push-Location -LiteralPath $root
        try {
            & pwsh -NoProfile -NonInteractive -Command "$($check.run); exit `$LASTEXITCODE" *> $log
            $passed = $LASTEXITCODE -eq 0
        }
        finally { Pop-Location }
        Write-Host "    $($check.name): $(if ($passed) { 'green' } else { 'RED' }) ($([math]::Round($watch.Elapsed.TotalSeconds))s)"
        $results.Add([pscustomobject]@{ name = $check.name; passed = $passed; tail = (@(Get-Content -LiteralPath $log -Tail 40 -ErrorAction SilentlyContinue) -join "`n") })
        if (-not $passed -and $check.name -eq 'build') { break }
    }
    return $results.ToArray()
}

# Runs the agent in its own process tree, so a timeout can end all of it.
function Invoke-Agent([string]$Prompt, [double]$BudgetLeft, [string]$Dir) {
    if ($AgentScript) { $command = (Resolve-Path -LiteralPath $AgentScript).Path; $arguments = @($Prompt) }
    elseif ($AgentHost -eq 'claude') {
        $command = 'claude'
        $arguments = @('-p', $Prompt, '--output-format', 'json', '--max-turns', "$MaxTurns",
            '--max-budget-usd', $BudgetLeft.ToString('0.00', [cultureinfo]::InvariantCulture),
            '--setting-sources', 'project,local', '--strict-mcp-config',
            '--disallowedTools', 'Bash(git commit *)', 'Bash(git push *)',
            '--allowedTools', 'Read', 'Glob', 'Grep', 'Edit', 'Write', 'Skill', 'Bash(dotnet *)', 'Bash(git status *)',
            'Bash(git diff *)', 'Bash(git log *)', 'Bash(git show *)', 'Bash(git checkout -- *)')
    }
    else {
        $command = 'copilot'
        $arguments = @('-p', $Prompt, '--output-format', 'json', '--no-ask-user', '--no-auto-update', '-s',
            '--deny-tool', 'shell(git commit)', 'shell(git push)',
            '--allow-tool', 'write', 'shell(dotnet:*)', 'shell(git status)', 'shell(git diff)', 'shell(git log)', 'shell(git show)')
    }
    if (-not $AgentScript) {
        foreach ($plugin in $PluginDir) { $arguments += @('--plugin-dir', (Resolve-Path -LiteralPath $plugin).Path) }
        if ($Model) { $arguments += @('--model', $Model) }
    }

    $call = Join-Path $Dir 'agent-call.json'
    $log = Join-Path $Dir 'agent.log'
    @{ command = $command; arguments = $arguments; log = $log } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $call -Encoding utf8NoBOM
    $start = [System.Diagnostics.ProcessStartInfo]@{ FileName = 'pwsh'; WorkingDirectory = $root; UseShellExecute = $false; RedirectStandardInput = $true }
    foreach ($a in '-NoProfile', '-NonInteractive', '-Command',
        '[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; $c = Get-Content -LiteralPath $env:RALPH_CALL -Raw | ConvertFrom-Json; $a = @($c.arguments); & $c.command @a *> $c.log; exit $LASTEXITCODE') { $start.ArgumentList.Add($a) }
    $start.Environment['RALPH_CALL'] = $call
    $process = [System.Diagnostics.Process]::Start($start)
    try {
        $process.StandardInput.Close()
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Kill($true)
            return [pscustomobject]@{ error = "the agent ran longer than ${TimeoutSeconds}s; its cost is unknown"; costUsd = $null; premiumRequests = $null }
        }
    }
    finally {
        # Also on Ctrl+C: never leave an agent running that nobody watches.
        if (-not $process.HasExited) { $process.Kill($true) }
    }

    $events = @(foreach ($line in @(Get-Content -LiteralPath $log -ErrorAction SilentlyContinue)) {
            if ($line.StartsWith('{')) { try { $line | ConvertFrom-Json -AsHashtable -Depth 50 } catch { Write-Verbose "not JSON: $line" } }
        })
    $answer = [pscustomobject]@{ error = $null; costUsd = $null; premiumRequests = $null }
    $last = $events | Select-Object -Last 1
    if ($AgentScript) {
        if ($last) { $answer.costUsd = [double]$last['costUsd'] } else { $answer.error = 'the agent script printed no result' }
    }
    elseif ($AgentHost -eq 'claude') {
        if (-not $last -or -not $last.Contains('total_cost_usd')) { $answer.error = "claude printed no result; see $log" }
        else {
            $answer.costUsd = [double]$last['total_cost_usd']
            # Reaching the turn or budget limit is an outcome the checks judge. Anything else, such as a usage limit,
            # would only repeat itself.
            if ($last['is_error'] -and $last['subtype'] -notin 'error_max_turns', 'error_max_budget_usd') { $answer.error = "claude: $($last['subtype']) $($last['result'])" }
        }
    }
    else {
        $result = $events | Where-Object { $_['type'] -eq 'result' } | Select-Object -Last 1
        if (-not $result) { $answer.error = "copilot printed no result; see $log" }
        else {
            if ($result.Contains('usage') -and $result['usage'].Contains('premiumRequests')) { $answer.premiumRequests = [double]$result['usage']['premiumRequests'] }
            if ($result.Contains('exitCode') -and $result['exitCode'] -ne 0) { $answer.error = "copilot exited $($result['exitCode'])" }
            elseif ($null -eq $answer.premiumRequests) { $answer.error = 'copilot reported no premium requests, so the limit cannot be kept' }
        }
    }
    return $answer
}

function Get-Prompt($Task, $Failed) {
    $text = @"
Do exactly one task of the OpenSpec change in openspec/changes/$Change/. Read proposal.md, the spec delta and AGENTS.md first.

The task:

$($Task.Body)

Rules:
- Only this task. Leave the other tasks alone.
- When it is done, tick it in $tasksPath (``- [x] $($Task.Id)``). Change nothing else in that file. Do not tick it when it is not done.
- Put new tests in new files. Committed tests, snapshots, specs and build settings are read-only.
- Do not commit. A script runs the build and all tests after you, and decides whether the task is done.
- If a golden master snapshot has to change, leave the .received.json file and say so. A person accepts it.
"@
    if ($Failed) {
        $text += "`n`nAn earlier attempt at this task is in the working tree. These checks failed after it:`n"
        foreach ($f in $Failed) { $text += "`n### $($f.name)`n`n$($f.tail)`n" }
    }
    return $text
}

$open = @(Get-Task (Get-Content -LiteralPath $tasksFile -Raw) | Where-Object { -not $_.Done })
$limit = if ($AgentHost -eq 'claude' -or $AgentScript) { "`$$MaxBudgetUsd" } else { "$MaxPremiumRequests premium requests" }
Write-Host "Change ${Change}: $($open.Count) open task(s). Limits: $MaxIterations iterations, $limit, ${TimeoutSeconds}s per iteration."
$open | ForEach-Object { Write-Host "  [ ] $($_.Id) $($_.Title)" }
if ($DryRun) {
    Write-Host 'Checks after every iteration:'
    $Checks | ForEach-Object { Write-Host "  $($_.name): $($_.run)" }
    exit 0
}

$branch = Invoke-Git @('branch', '--show-current') | Select-Object -First 1
if (-not $branch -or $branch -in 'main', 'master') { throw 'Start the loop on its own branch, not on main or a detached commit: it commits every finished task.' }
if (@(Invoke-Git @('status', '--porcelain')).Count -gt 0) { throw 'The working tree has changes. Commit or remove them first, so the loop starts from a known state.' }

$logRoot = Join-Path $root "artifacts/ralph/$([datetime]::UtcNow.ToString('yyyyMMdd-HHmmss'))-$Change"
$null = New-Item -ItemType Directory -Force -Path $logRoot
$records = [System.Collections.Generic.List[object]]::new()
$spent = 0.0; $premium = 0.0; $failed = $null; $status = $null; $reason = ''

function Complete-Loop {
    $tasks = @(Get-Task (Get-Content -LiteralPath $tasksFile -Raw))
    $summary = [ordered]@{
        change = $Change; branch = $branch; agent = $(if ($AgentScript) { 'script' } else { $AgentHost }); model = $Model; status = $status; reason = $reason
        tasksDone = @($tasks | Where-Object Done).Count; tasks = $tasks.Count
        iterations = $records.Count; maxIterations = $MaxIterations
        costUsd = [math]::Round($spent, 4); premiumRequests = $premium; log = @($records)
    }
    $summary | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $logRoot 'summary.json') -Encoding utf8NoBOM
    Write-Host "`n${status}: $reason"
    if ($records.Count -gt 0) {
        $records | ForEach-Object { [pscustomobject]$_ } | Format-Table iteration, task, passed, failedChecks, costUsd, premiumRequests, seconds | Out-String | Write-Host
    }
    Write-Host "Tasks $($summary.tasksDone)/$($summary.tasks), iterations $($records.Count)/$MaxIterations, cost `$$($summary.costUsd), premium requests $premium. Log: $logRoot"
    exit @{ finished = 0; error = 1; stopped = 2; 'needs-person' = 3 }[$status]
}

Write-Host 'Checks before the first iteration:'
$dir = Join-Path $logRoot '0-before'
$null = New-Item -ItemType Directory -Force -Path $dir
$red = @(Invoke-Check $dir | Where-Object { -not $_.passed })
if ($red.Count -gt 0) {
    $status = 'error'; $reason = "red before any agent ran: $($red.name -join ', '). Fix that first (the golden master needs Docker). No credits were used."
    Complete-Loop
}

for ($i = 1; ; $i++) {
    $before = [System.IO.File]::ReadAllText($tasksFile)
    $task = Get-Task $before | Where-Object { -not $_.Done } | Select-Object -First 1
    # Every tick was kept only with green checks, and nothing changed after the last run of them.
    if (-not $task) { $status = 'finished'; $reason = 'every task is ticked and every check is green.'; break }
    if ($i -gt $MaxIterations) { $status = 'stopped'; $reason = "reached $MaxIterations iterations with task $($task.Id) open."; break }
    if ($MaxBudgetUsd - $spent -lt 0.01) { $status = 'stopped'; $reason = "the budget of `$$MaxBudgetUsd is used."; break }
    if ($premium -ge $MaxPremiumRequests) { $status = 'stopped'; $reason = "$premium premium requests are used."; break }

    Write-Host "`nIteration ${i}: task $($task.Id) $($task.Title)"
    $dir = Join-Path $logRoot "$i-task-$($task.Id)"
    $null = New-Item -ItemType Directory -Force -Path $dir
    $head = Invoke-Git @('rev-parse', 'HEAD') | Select-Object -First 1
    $tree = Get-TreeHash
    $started = [datetime]::UtcNow
    $agent = Invoke-Agent (Get-Prompt $task $failed) ($MaxBudgetUsd - $spent) $dir
    if ($agent.costUsd) { $spent += $agent.costUsd }
    if ($agent.premiumRequests) { $premium += $agent.premiumRequests }
    $record = [ordered]@{ iteration = $i; task = $task.Id; passed = $false; ticked = $false; changedFiles = $false; failedChecks = ''
        costUsd = $agent.costUsd; premiumRequests = $agent.premiumRequests; seconds = [math]::Round(([datetime]::UtcNow - $started).TotalSeconds, 1); error = $agent.error }
    $records.Add($record)
    if ($agent.error) { $status = 'error'; $reason = $agent.error; break }

    $nowBranch = Invoke-Git @('branch', '--show-current') | Select-Object -First 1
    if ($nowBranch -ne $branch -or (Invoke-Git @('rev-parse', 'HEAD') | Select-Object -First 1) -ne $head) {
        $status = 'error'; $reason = "the agent committed or switched branch. Look at the history since $head before you continue."; break
    }
    $unchanged = (Get-TreeHash) -eq $tree

    # The tick is the agent's claim. Everything else in tasks.md is put back, whatever the agent wrote there.
    $after = if (Test-Path -LiteralPath $tasksFile) { [System.IO.File]::ReadAllText($tasksFile) } else { '' }
    $record.ticked = $after -match "(?m)^- \[[xX]\] $([regex]::Escape($task.Id))\s"
    $touched = @(Get-GuardRailChange)
    if ((Get-TextWithoutTick $after) -ne (Get-TextWithoutTick $before)) { $touched += "$tasksPath (more than a tick)" }
    [System.IO.File]::WriteAllText($tasksFile, $before)
    $record.changedFiles = @(Invoke-Git @('status', '--porcelain')).Count -gt 0
    if ($unchanged) { $status = 'stopped'; $reason = "the agent changed nothing for task $($task.Id). Another iteration would do the same."; break }

    $failed = @(Invoke-Check $dir | Where-Object { -not $_.passed })
    if ($touched.Count -gt 0) {
        Write-Host '    guard-rails: RED'
        $failed = @([pscustomobject]@{ name = 'guard-rails'; passed = $false; tail = "These read-only files changed. Move new tests to a new file, then put these back with git checkout -- <file> (delete a new snapshot):`n$($touched -join "`n")" }) + $failed
    }
    if (-not $record.ticked) { $failed += [pscustomobject]@{ name = 'not-ticked'; passed = $false; tail = "Task $($task.Id) was not ticked in tasks.md, so it is not finished." } }
    $record.failedChecks = ($failed | ForEach-Object name) -join ', '

    # Nobody but a person accepts a snapshot, so more iterations cannot make this green.
    $others = @($failed | Where-Object { $_.name -notin 'golden-master', 'not-ticked' })
    if ($others.Count -eq 0 -and @($failed | Where-Object name -EQ 'golden-master').Count -gt 0) {
        $received = @(Get-ChildItem -LiteralPath (Join-Path $root 'tests') -Recurse -File -Filter '*.received.*' -ErrorAction SilentlyContinue |
                Where-Object { $_.LastWriteTimeUtc -ge $started -and $_.FullName -notmatch '[\\/](bin|obj)[\\/]' })
        if ($received.Count -gt 0) {
            $names = ($received | ForEach-Object { [System.IO.Path]::GetRelativePath($root, $_.FullName) }) -join ', '
            $status = 'needs-person'
            $reason = "only the golden master is red. Review ${names}. Intended: rename .received to .verified, tick task $($task.Id), commit, and start the loop again. Not intended: the change has a regression."
            break
        }
    }
    if ($failed.Count -gt 0) { continue }

    $failed = $null
    $record.passed = $true
    [System.IO.File]::WriteAllText($tasksFile, [regex]::Replace($before, "(?m)^- \[ \] $([regex]::Escape($task.Id))(?=\s)", "- [x] $($task.Id)"))
    if (-not $record.changedFiles) { Write-Host '    Note: this task was ticked without any other change.' }
    $null = Invoke-Git @('add', '-A')
    $null = Invoke-Git @('commit', '-q', '-m', "✨ feat(ordering): task $($task.Id) of $Change", '-m', $task.Title)
}
Complete-Loop
