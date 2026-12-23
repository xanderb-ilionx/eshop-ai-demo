# Issue the role order-manager

Source: follow-up of pull request 13 (change `restrict-order-access`; no GitHub issue)

## Why

`PUT /api/orders/ship` needs the role `order-manager`, but Identity.API issues no roles. So nobody can ship an order through
the API.

## What Changes

- Identity.API puts the roles of a user as `role` claims in an access token with the scope `orders`. A token without that
  scope, and the ID token, carry no role.
- The seed adds the role `order-manager` and a new demo user `ordermanager` that has it. alice and bob stay customers
  without a role.

Not included: a screen to give or take away roles, and an application that calls the ship endpoint.

## Impact

- Identity.API only (upstream code, so the change is small): `ProfileService`, `Config` and `UsersSeed`. No migration; the
  tables for roles exist.
- A new test project, `tests/Identity.FunctionalTests`. It needs Docker.
- Ordering does not change.
- `ordermanager` has the public demo password of alice and bob. The seed runs at every start, so do not deploy it outside
  the demo.
- A role that is taken away stays in the access tokens already issued, for at most 2 hours (`AccessTokenLifetime`).

## Assumptions

- Build on the branch of pull request 13 · interview · confirmed by the user.
- A new demo user gets the role, not alice or bob · interview · confirmed by the user.
- Only a token for `orders` carries the role · interview · confirmed by the user.
