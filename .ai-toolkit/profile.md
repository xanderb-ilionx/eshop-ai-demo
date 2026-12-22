# Profile: eShop Ordering team (demo)

Demo team for the dev-ai-toolkit: a fork of dotnet/eShop in which the team owns the Ordering service.

## Organisation

- Name: eShop demo team (fictional).
- Language: English for code, commits, PRs, docs and chat.

## Work tracking

- System: GitHub Issues in `xanderb-ilionx/eshop-ai-demo`; link a PR with `Closes #<number>`.

## Repository

- Layout: `src/` (services), `tests/` (test projects), `e2e/` (Playwright).
- Default branch: `main`, trunk based. Branches: `feature/<issue>-<slug>`, `fix/<issue>-<slug>`.
- Commit convention: gitmoji + Conventional Commits, `<gitmoji> <type>(<scope>): <description>`.
- Upstream: dotnet/eShop. Keep changes outside Ordering minimal so upstream merges stay easy.

## Architecture

- Style: DDD with aggregates in `Ordering.Domain`, CQRS with MediatR in `Ordering.API/Application`, EF Core
  (PostgreSQL) in `Ordering.Infrastructure`, minimal APIs.
- Layers: `Ordering.Domain` → `Ordering.Infrastructure` → `Ordering.API`; the domain references no other project.
- Messaging: eShop's own event bus abstraction (`src/EventBus`) on RabbitMQ (`src/EventBusRabbitMQ`); integration
  events go through the integration event log (`src/IntegrationEventLogEF`), saved with the order and published after
  the commit.
- Specs: OpenSpec in `openspec/` (current behaviour in `specs/ordering/`, proposed changes in `changes/`).
- Reference implementation: the existing order commands (`CreateOrderCommand`, `CancelOrderCommand`,
  `ShipOrderCommand`) and their handlers.

## Model source

- Tool: none; the domain model is the code in `src/Ordering.Domain`.

## Build and test

- Build: `dotnet build src/Ordering.API/Ordering.API.csproj` (warnings are errors).
- Unit tests: `dotnet test --project tests/Ordering.UnitTests`
- API tests: `dotnet test --project tests/Ordering.FunctionalTests` (Docker or Podman must run).
- Architecture tests: `dotnet test --project tests/Ordering.ArchTests`.
- Golden master: `dotnet test --project tests/Ordering.GoldenMaster` (Docker or Podman must run); snapshots in
  `tests/Ordering.GoldenMaster/Snapshots/`, a changed snapshot is a behaviour change.
- Whole solution as CI runs it: `dotnet build eShop.Web.slnf` and `dotnet test --solution eShop.Web.slnf`.

## AI models

- Writer: the session model.
- Independent reviewer: a model of another family than the writer. When Claude writes, a GPT model through GitHub Copilot CLI
  reviews against the `AC-` lines in `tasks.md`. A person reads its findings; it does not block a merge.

## Quality gates

- CI: the upstream workflows `pr-validation.yml` and `verify.yml` must be green.
