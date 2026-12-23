# Restrict who can place, cancel and ship an order

Source: independent review of pull request 12 (findings 1 and 2; no GitHub issue)

## Why

Any signed-in buyer can act on the account of somebody else. `POST /api/orders` takes the buyer from `UserId` in the
body, so an order can be placed on another account, which also empties the basket of that account.
`PUT /api/orders/cancel` and `PUT /api/orders/ship` do not check who sends them. Failing tests confirmed all three on
`main` (2026-12-23).

## What Changes

- `POST /api/orders` answers 400 when `UserId` is not the signed-in buyer. A missing or empty `UserId` means the
  signed-in buyer.
- `PUT /api/orders/cancel` answers 404 for an order of another buyer. **Breaking:** an order that does not exist
  answers 404 too, no longer 500, so the answer does not reveal which orders exist.
- `PUT /api/orders/ship` needs the role `order-manager`. **Breaking:** everybody else gets 403, the buyer included.

Not included: giving anybody the role in Identity.API (a separate work item), `UserName` and `Buyer` in the body of
`POST /api/orders`, `BuyerId` in the body of `POST /api/orders/draft` (a draft stores nothing).

## Impact

- Ordering.API only: the three endpoints and one query. No database change, no change to an integration event.
- WebApp and ClientApp send the id of the signed-in user and cancel only their own orders, so they keep working.
- Until Identity.API issues the role, nobody can ship through the API. No code in `src/` calls the endpoint today.
- Golden master: the ship steps are sent by an order manager, and there are new steps for the refusals. A person accepts
  the snapshots.

## Assumptions

- Refuse a `UserId` that does not match, with 400 · interview · confirmed by the user.
- 404 on cancel, for an order of another buyer and for one that does not exist · interview · confirmed by the user.
- Shipping needs a role; Identity.API is not changed here · interview · confirmed by the user.
- The role is called `order-manager` and arrives as a `role` claim in the access token · writer · confirmed by the user.
- An order manager cannot cancel the order of a buyer; only the buyer can · writer · confirmed by the user.
- Ids are compared exactly, including upper and lower case · writer · confirmed by the user.
