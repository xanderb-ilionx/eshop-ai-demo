# Scripts

## ralph.ps1: a bounded agent loop

Works through the tasks of one OpenSpec change. Every iteration starts a new agent process with one task, so no long
session builds up. The script, not the agent, decides whether a task is done.

```powershell
pwsh -File scripts/ralph.ps1 -Change add-cancel-after-payment -DryRun
pwsh -File scripts/ralph.ps1 -Change add-cancel-after-payment -MaxIterations 5 -MaxBudgetUsd 5
```

A task counts as done when the agent ticked it **and** the build, unit tests, arch tests and golden master are green
**and** no committed test, snapshot, spec or build setting changed. Then the script commits it locally. Otherwise the
tick is undone and the next iteration gets the same task with the failures.

| It stops when | Exit code |
| --- | --- |
| every task is ticked and every check is green | 0 |
| something is red before the first agent, the agent fails, commits or runs too long | 1 |
| the iterations or the budget are used, or an iteration changed nothing | 2 |
| only the golden master is red: a person reviews the snapshot | 3 |

Good to know:

- **It costs credits.** Look at `-DryRun` first. The first check run is free and stops the loop when Docker is off.
- Start it in a separate clone or worktree, not in the folder you work in. The agent can run commands, and a command that
  fails halfway then does not hit your own changes. On Windows, choose a short path.
- It needs its own branch and a clean working tree, and refuses to start otherwise. It commits, and never pushes.
- Each task must be able to end green on its own. A task such as "write the failing test" can never pass.
- Green checks do not prove that the contract is met. Have the result reviewed by a model of another family, and by a
  person, before you merge.
- A task that has to change an existing test needs a person.
- Every run writes `artifacts/ralph/<time>-<change>/` (not committed): `summary.json` with cost, time and result per
  iteration, the agent's output and the check logs.

Tests, with a fake agent and without credits: `pwsh -Command "Invoke-Pester scripts/tests"`.
