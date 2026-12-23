# AGENTS.md

A map for coding agents working on this fork of eShop. The team owns the **Ordering** service; other services are
upstream code we do not change unless a task says so. Team conventions and facts: `.ai-toolkit/profile.md`.

## Where things are

| What | Where |
| --- | --- |
| Order and buyer aggregates, domain events, domain exceptions | `src/Ordering.Domain/` |
| Commands, queries, domain event handlers, integration events, validators | `src/Ordering.API/Application/` |
| Minimal API endpoints | `src/Ordering.API/Apis/OrdersApi.cs` |
| EF Core context, entity configurations, repositories | `src/Ordering.Infrastructure/` |
| Background process that moves orders on (grace period) | `src/OrderProcessor/` |
| Unit tests (MSTest, NSubstitute) | `tests/Ordering.UnitTests/` |
| API tests (xUnit v3, Aspire, needs Docker) | `tests/Ordering.FunctionalTests/` |
| Golden master: recorded API responses and integration events per scenario | `tests/Ordering.GoldenMaster/` |
| Who gets which role in the access token (xUnit v3, needs Docker) | `tests/Identity.FunctionalTests/`, `openspec/specs/identity/` |
| Architecture rules (layers, who may use the event bus) | `tests/Ordering.ArchTests/` |
| Spec of current behaviour; proposed changes with tasks | `openspec/specs/ordering/`, `openspec/changes/` |
| Local orchestration (Postgres, RabbitMQ, all services) | `src/eShop.AppHost/` |
| Sensors in CI, report only: mutation score of the domain tests, duplication | `.github/workflows/sensors.yml` |

## Rules that are easy to get wrong

- Business rules live in the aggregates (`Order`, `Buyer`). Handlers call aggregate methods; they never set
  `OrderStatus` or other state directly.
- An order moves Submitted → AwaitingValidation → StockConfirmed → Paid → Shipped. It can be cancelled until it is
  shipped; a customer who cancels a Paid order gets a refund request. A status change that is not allowed throws `OrderingDomainException`.
- Status changes raise a domain event; other services learn about them through integration events saved in the
  integration event log (same transaction as the order) and published after the commit.
- Publish integration events through `IOrderingIntegrationEventService`, never `IEventBus` directly.
- Working on a change in `openspec/changes/<id>/`: follow its `tasks.md` and tick tasks off as you finish them. The
  `AC-` lines under a task are the contract: tick a task when they hold, and never change them. If one is wrong, say so.
- When every task of a change is done and reviewed, archive it in the same pull request, as the last commit:
  `npx -y @fission-ai/openspec@2.4.2 archive <id> --yes`. CI fails on a finished change that is not archived.
- Warnings are errors (`Directory.Build.props`). Fix the warning; do not suppress it.

## Done means

1. `dotnet build src/Ordering.API/Ordering.API.csproj` succeeds with no warnings.
2. `dotnet test --project tests/Ordering.UnitTests` is green, with a test that fails without your change.
3. `dotnet test --project tests/Ordering.ArchTests` is green.
4. If you changed an endpoint or persistence: `dotnet test --project tests/Ordering.FunctionalTests` (Docker must run).
5. `dotnet test --project tests/Ordering.GoldenMaster` (Docker must run) is green. It records current behaviour; if a snapshot
   changes, the `.received.json` diff is a behaviour change: make it only when the task asks for it, and say why. Leave the
   `.received.json` file; a person reviews it and accepts the snapshot.

Report what you ran and its result. Do not claim a check passed that you did not run.
