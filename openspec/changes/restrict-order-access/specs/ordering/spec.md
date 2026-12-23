# Delta for Ordering

## REMOVED Requirements

### Requirement: Shipping

**Reason**: Any signed-in client could ship any order. Shipping now needs the role `order-manager`.
**Migration**: See "Shipping by an order manager". A client that ships orders needs an access token with that role.

## ADDED Requirements

### Requirement: Orders are placed on the buyer's own account

The system SHALL place an order only for the signed-in buyer. It SHALL answer 400 to `POST /api/orders` when the request
names another buyer or when the access token names no buyer, and SHALL use the signed-in buyer when the request names none.

#### Scenario: Order for another buyer refused

- GIVEN buyer A is signed in
- WHEN they send `POST /api/orders` with the `UserId` of buyer B
- THEN the response is 400
- AND neither buyer has a new order and no integration event is published

#### Scenario: Order with the buyer's own id

- GIVEN buyer A is signed in
- WHEN they send `POST /api/orders` with their own `UserId`
- THEN the response is 200 and the order is in the order list of buyer A

#### Scenario: Order without a user id

- GIVEN buyer A is signed in
- WHEN they send `POST /api/orders` with `UserId` missing, `null` or empty
- THEN the response is 200 and the order is in the order list of buyer A
- AND `OrderStartedIntegrationEvent` carries the id of buyer A

#### Scenario: Refused order corrected with the same request id

- GIVEN a `POST /api/orders` that was refused with 400 for its `UserId`
- WHEN buyer A sends it again with the same `x-requestid` and their own `UserId`
- THEN the response is 200 and exactly one order exists

#### Scenario: Placing with a token that names no buyer

- GIVEN an access token without a `sub` claim
- WHEN the client sends `POST /api/orders`, with or without a `UserId`
- THEN the response is 400, no order is created and no integration event is published

### Requirement: Only the buyer cancels an order

The system SHALL cancel an order only for the buyer who placed it. It SHALL answer 404 to a cancel from anybody else, with
the same response as for an order that does not exist.

#### Scenario: Another buyer cannot cancel

- GIVEN a Submitted or Paid order of buyer A
- WHEN buyer B sends `PUT /api/orders/cancel` for it
- THEN the response is 404 and the order keeps its status
- AND no integration event is published and no refund is requested

#### Scenario: Cancel of an order that does not exist

- GIVEN no order with id 999999
- WHEN a buyer sends `PUT /api/orders/cancel` for it
- THEN the response is 404, with the same body as for an order of another buyer

#### Scenario: Buyer cancels their own order

- GIVEN a Submitted order of buyer A
- WHEN buyer A sends `PUT /api/orders/cancel` for it
- THEN the response is 200 and the order is Cancelled

#### Scenario: Another buyer cancels a Shipped order

- GIVEN a Shipped order of buyer A
- WHEN buyer B sends `PUT /api/orders/cancel` for it
- THEN the response is 404, not the 500 that buyer A gets
- AND the order stays Shipped

#### Scenario: Another buyer reuses the request id of the buyer

- GIVEN buyer A cancelled their order with an `x-requestid`
- WHEN buyer B sends a cancel for that order with the same `x-requestid`
- THEN the response is 404

#### Scenario: Refused cancel does not use up the request id

- GIVEN a cancel by buyer B that was refused with 404
- WHEN buyer A cancels the order with the same `x-requestid`
- THEN the response is 200 and the order is Cancelled

#### Scenario: Buyer and another buyer cancel at the same time

- GIVEN a Paid order of buyer A
- WHEN buyer A and buyer B send a cancel at the same time
- THEN buyer A gets 200 and buyer B gets 404
- AND exactly one refund is requested

#### Scenario: Buyer of the order cannot be looked up

- GIVEN a Paid order of buyer A
- WHEN buyer A cancels it and looking up its buyer fails
- THEN the response is 500, the order stays Paid and no integration event is published

#### Scenario: Cancelling with a token that names no buyer

- GIVEN an access token without a `sub` claim
- WHEN the client sends a cancel for an order, also for one that has no buyer
- THEN the response is 404 and the order keeps its status

### Requirement: Shipping by an order manager

The system SHALL ship an order only for a client whose access token has the role `order-manager`, and SHALL answer 403 to
anybody else, whether the order exists or not. It SHALL ship only a Paid order, publishing
`OrderStatusChangedToShippedIntegrationEvent`, and SHALL answer an order manager who ships an order that is not Paid or does
not exist with 500 and detail "Ship order failed to process.", unless the request repeats an earlier request id.

#### Scenario: Order manager ships a Paid order

- GIVEN a Paid order
- WHEN an order manager sends `PUT /api/orders/ship`
- THEN the response is 200, the order is Shipped with description "The order was shipped."
- AND one `OrderStatusChangedToShippedIntegrationEvent` is published

#### Scenario: Buyer cannot ship

- GIVEN a Paid order of buyer A
- WHEN buyer A or buyer B sends `PUT /api/orders/ship` without the role `order-manager`
- THEN the response is 403, the order stays Paid and no integration event is published

#### Scenario: Ship of an order that does not exist

- GIVEN no order with id 999999
- WHEN a client sends `PUT /api/orders/ship` for it
- THEN the response is 403 without the role `order-manager`
- AND 500 with detail "Ship order failed to process." with it

#### Scenario: Role comes from the access token

- GIVEN a Paid order and a signed access token with the claim `role: order-manager`
- WHEN the client ships the order with that token
- THEN the response is 200
- AND the same token without that claim gets 403

#### Scenario: Refused ship does not use up the request id

- GIVEN a ship request that was refused with 403
- WHEN an order manager ships the order with the same `x-requestid`
- THEN the response is 200 and the order is Shipped
