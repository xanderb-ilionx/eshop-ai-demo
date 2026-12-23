# Tasks

The criteria under each task are the contract. Every task leaves the build and all tests green. Tasks 1.2 and 1.3 change
the golden master; a person accepts the new snapshots. Buyer A and buyer B are two different signed-in buyers.

## 1. Ordering

- [x] 1.1 Place an order only on the account of the signed-in buyer
  - **AC-1.1.1** GIVEN buyer A is signed in WHEN they send `POST /api/orders` with the `UserId` of buyer B THEN the
    response is 400, neither A nor B has a new order and no integration event is published
  - **AC-1.1.2** GIVEN buyer A is signed in WHEN they send `POST /api/orders` with their own `UserId` THEN the response is
    200 and the order is in the order list of A, as before
  - **AC-1.1.3** GIVEN buyer A is signed in WHEN they send `POST /api/orders` with `UserId` missing, `null` or `""` THEN the
    response is 200, the order is in the order list of A and `OrderStartedIntegrationEvent` carries the id of A
  - **AC-1.1.4** GIVEN a `POST /api/orders` that was refused with 400 for its `UserId` WHEN buyer A sends it again with the
    same `x-requestid` and their own `UserId` THEN the response is 200 and exactly one order exists
  - **AC-1.1.5** GIVEN an access token without a `sub` claim WHEN the client sends `POST /api/orders`, with or without a
    `UserId`, THEN the response is 400, no order is created and no integration event is published
- [x] 1.2 Cancel an order only for its buyer
  - **AC-1.2.1** GIVEN a Submitted and a Paid order of buyer A WHEN buyer B sends `PUT /api/orders/cancel` for each THEN the
    response is 404, each order keeps its status, no integration event is published and no refund is requested
  - **AC-1.2.2** GIVEN no order with id 999999 WHEN a buyer sends `PUT /api/orders/cancel` for it THEN the response is 404
    with the same body as in AC-1.2.1 (today: 500)
  - **AC-1.2.3** GIVEN a Submitted order of buyer A WHEN buyer A cancels it THEN the response is 200 and the order is
    Cancelled, as before
  - **AC-1.2.4** GIVEN a Shipped order of buyer A WHEN buyer B sends a cancel for it THEN the response is 404, and WHEN buyer A
    does THEN it is 500 with detail `Cancel order failed to process.`, as before; the order stays Shipped
  - **AC-1.2.5** GIVEN buyer A cancelled their order with an `x-requestid` WHEN buyer B sends a cancel for that order with the
    same `x-requestid` THEN the response is 404, not the 200 of a repeated request
  - **AC-1.2.6** GIVEN a cancel by buyer B that was refused with 404 WHEN buyer A cancels the order with the same `x-requestid`
    THEN the response is 200 and the order is Cancelled
  - **AC-1.2.7** GIVEN a Paid order of buyer A WHEN buyer A and buyer B send a cancel at the same time THEN A gets 200 and B
    gets 404, and exactly one refund is requested
  - **AC-1.2.8** GIVEN a Paid order of buyer A WHEN buyer A cancels it and looking up its buyer fails THEN the response is 500,
    the order stays Paid and no integration event is published
  - **AC-1.2.9** GIVEN an access token without a `sub` claim WHEN the client sends a cancel for an order, also for one that has
    no buyer, THEN the response is 404 and the order keeps its status
- [x] 1.3 Ship an order only for an order manager
  - **AC-1.3.1** GIVEN a Paid order of buyer A WHEN buyer A, or buyer B, sends `PUT /api/orders/ship` without the role
    `order-manager` THEN the response is 403, the order stays Paid and no integration event is published
  - **AC-1.3.2** GIVEN a Paid order of buyer A WHEN an order manager ships it THEN the response is 200, the order is Shipped and
    one `OrderStatusChangedToShippedIntegrationEvent` is published
  - **AC-1.3.3** GIVEN no order with id 999999 WHEN a buyer without the role ships it THEN the response is 403, and WHEN an
    order manager does THEN it is 500 with detail `Ship order failed to process.`, as before
  - **AC-1.3.4** GIVEN a signed access token with the claim `role: order-manager` WHEN the client ships a Paid order with it THEN
    the response is 200; with the same token without that claim it is 403
  - **AC-1.3.5** GIVEN a ship request that was refused with 403 WHEN an order manager ships the order with the same
    `x-requestid` THEN the response is 200 and the order is Shipped
  - **AC-1.3.6** GIVEN a Paid order of buyer A WHEN buyer A cancels it and an order manager ships it at the same time THEN
    exactly one succeeds and the other gets a 500, as before
