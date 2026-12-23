# Ordering Specification

## Purpose

How a customer's order moves from placement to shipment or cancellation, what the Orders API returns, and which
integration events Ordering publishes on the way. Derived from the current behaviour recorded by the golden master
(`tests/Ordering.GoldenMaster`).

## Requirements

### Requirement: Commands carry a request id

The system SHALL reject a command request (place, cancel, ship) whose `x-requestid` header is missing or the empty
GUID, and SHALL process a command with a given request id at most once.

#### Scenario: Empty request id

- WHEN a client sends `PUT /api/orders/cancel` with `x-requestid: 00000000-0000-0000-0000-000000000000`
- THEN the response is 400 Bad Request

### Requirement: Placing an order

The system SHALL create an order in status Submitted for the signed-in buyer from the basket items and address, and
SHALL publish `OrderStartedIntegrationEvent` and `OrderStatusChangedToSubmittedIntegrationEvent`.

#### Scenario: Order placed

- GIVEN a basket with 2 × Mug at 8.50 and 1 × Hoodie at 39.95
- WHEN the buyer posts it to `POST /api/orders`
- THEN the response is 200 OK
- AND the buyer's order list shows the order as Submitted with total 56.95
- AND `OrderStartedIntegrationEvent` and `OrderStatusChangedToSubmittedIntegrationEvent` are published, in that order

### Requirement: Draft order

The system SHALL return the order lines and total of a basket without creating an order.

#### Scenario: Draft totals the basket

- WHEN the buyer posts a basket to `POST /api/orders/draft`
- THEN the response lists every item with units and unit price, and the total
- AND no integration event is published

### Requirement: Validation after the grace period

The system SHALL move a Submitted order to AwaitingValidation when the grace period ends, and SHALL publish
`OrderStatusChangedToAwaitingValidationIntegrationEvent`.

#### Scenario: Grace period confirmed

- GIVEN a Submitted order
- WHEN `GracePeriodConfirmedIntegrationEvent` arrives for it
- THEN the order is AwaitingValidation and the status-change event is published

### Requirement: Stock check

The system SHALL move an AwaitingValidation order to StockConfirmed when all stock is confirmed, and to Cancelled when
stock is rejected for any item, naming the items without stock in the order description.

#### Scenario: Stock confirmed

- GIVEN an AwaitingValidation order
- WHEN `OrderStockConfirmedIntegrationEvent` arrives
- THEN the order is StockConfirmed and `OrderStatusChangedToStockConfirmedIntegrationEvent` is published

#### Scenario: Stock rejected

- GIVEN an AwaitingValidation order with a Mug and a Hoodie
- WHEN `OrderStockRejectedIntegrationEvent` reports no stock for the Hoodie
- THEN the order is Cancelled with description "The product items don't have stock: (Hoodie)."
- AND no integration event is published

### Requirement: Payment

The system SHALL move a StockConfirmed order to Paid when payment succeeds and to Cancelled when payment fails,
publishing the matching status-change event.

#### Scenario: Payment succeeded

- GIVEN a StockConfirmed order
- WHEN `OrderPaymentSucceededIntegrationEvent` arrives
- THEN the order is Paid and `OrderStatusChangedToPaidIntegrationEvent` is published

#### Scenario: Payment failed

- GIVEN a StockConfirmed order
- WHEN `OrderPaymentFailedIntegrationEvent` arrives
- THEN the order is Cancelled and `OrderStatusChangedToCancelledIntegrationEvent` is published

### Requirement: Cancelling an order until it ships

The system SHALL let a customer cancel an order that is not yet Shipped, publishing
`OrderStatusChangedToCancelledIntegrationEvent`. It SHALL answer a cancel of a Shipped order with 500 and detail "Cancel
order failed to process." without changing it.

#### Scenario: Submitted order cancelled

- GIVEN a Submitted order
- WHEN the client sends `PUT /api/orders/cancel`
- THEN the response is 200, the order is Cancelled and the status-change event is published
- AND no refund is requested

#### Scenario: Shipped order cannot be cancelled

- GIVEN a Shipped order
- WHEN the client sends `PUT /api/orders/cancel`
- THEN the response is 500 with detail "Cancel order failed to process."
- AND the order stays Shipped and no event is published

#### Scenario: Cancelled and shipped at the same time

- GIVEN a Paid order
- WHEN a cancel and a ship request are handled at the same time
- THEN exactly one of them succeeds and the other gets a 500
- AND a Shipped order has no refund request and a Cancelled order has exactly one

### Requirement: Refund for a cancelled Paid order

The system SHALL publish one `OrderRefundRequestedIntegrationEvent` with the order id, buyer and order total when a Paid
order is cancelled. It SHALL cancel the order and save the refund request together, or do neither.

#### Scenario: Paid order cancelled and refunded

- GIVEN a Paid order with total 56.95
- WHEN the client sends `PUT /api/orders/cancel`
- THEN the response is 200 and the order is Cancelled
- AND `OrderStatusChangedToCancelledIntegrationEvent` and `OrderRefundRequestedIntegrationEvent` (amount 56.95) are
  published

#### Scenario: Cancelled again

- GIVEN a Paid order that was cancelled
- WHEN the client cancels it again, with the same or with a new `x-requestid`
- THEN no second refund is requested

#### Scenario: Two cancellations at the same time

- GIVEN a Paid order
- WHEN two cancel requests with different `x-requestid` values are handled at the same time
- THEN the order is Cancelled and exactly one refund is requested

#### Scenario: Refund request cannot be saved

- GIVEN a Paid order
- WHEN the client cancels it and saving the refund request fails
- THEN the response is 500, the order stays Paid and no event is published
- AND a later cancel, once saving works, cancels it and requests one refund

### Requirement: Late payment failure

The system SHALL ignore a payment failure that arrives for an order that is already Paid.

#### Scenario: Payment failure after payment

- GIVEN a Paid order
- WHEN `OrderPaymentFailedIntegrationEvent` arrives for it
- THEN the order stays Paid and no event is published

### Requirement: Order details only for the buyer

The system SHALL return the details of an order from `GET /api/orders/{orderId}` only to the buyer who placed it, and
SHALL answer 404 to any other signed-in buyer, as it does for an order that does not exist.

#### Scenario: Buyer reads their own order

- GIVEN an order placed by buyer A
- WHEN buyer A sends `GET /api/orders/{orderId}`
- THEN the response is 200 with the order details

#### Scenario: Another buyer cannot read the order

- GIVEN an order placed by buyer A
- WHEN buyer B sends `GET /api/orders/{orderId}`
- THEN the response is 404 and the body contains none of the order's details

#### Scenario: Order that does not exist

- GIVEN no order with id 999999
- WHEN a buyer sends `GET /api/orders/999999`
- THEN the response is 404

### Requirement: Delivery instruction

The system SHALL accept an optional delivery instruction of at most 200 characters, after removing leading and trailing
whitespace, when an order is placed, SHALL store it with the order and return it in the order details, and SHALL keep it
out of the logs and out of every integration event.

#### Scenario: Order placed with an instruction

- GIVEN a basket with 1 × Mug at 8.50
- WHEN the buyer posts it to `POST /api/orders` with delivery instruction "Leave it with the neighbours at number 12"
- THEN the response is 200
- AND `GET /api/orders/{orderId}` returns `deliveryInstruction` "Leave it with the neighbours at number 12"

#### Scenario: Instruction of exactly 200 characters

- WHEN the buyer places an order with an instruction of 200 characters
- THEN the order is created and the details return all 200 characters

#### Scenario: Instruction that is too long

- WHEN the buyer places an order with an instruction of 201 characters
- THEN the response is 400
- AND no order is created and no integration event is published

#### Scenario: Refused order sent again

- GIVEN a `POST /api/orders` that was refused with 400 for an instruction of 201 characters
- WHEN the buyer sends it again with the same `x-requestid`
- THEN the response is 400 again
- AND no order exists

#### Scenario: Refused instruction kept private

- WHEN the buyer places an order with an instruction of 201 characters that contains "Key is under the mat"
- THEN the order is refused
- AND no log line contains "Key is under the mat"

#### Scenario: Order placed twice with the same request id

- WHEN the buyer sends the same `POST /api/orders` with an instruction twice, with the same `x-requestid`
- THEN exactly one order exists, with that instruction

#### Scenario: Whitespace around the instruction

- WHEN the buyer places an order with instruction "  Ring twice  " followed by 195 spaces
- THEN the order is created and the details return "Ring twice"

#### Scenario: No instruction

- WHEN the buyer places an order without an instruction, or with one that is only whitespace
- THEN the order is created and the details return `deliveryInstruction` `null`

#### Scenario: Order placed before this change

- GIVEN an order that was placed before delivery instructions existed
- WHEN the buyer reads its details
- THEN `deliveryInstruction` is `null`

#### Scenario: Instruction kept private

- WHEN the buyer places an order with instruction "Key is under the mat"
- THEN no log line contains "Key is under the mat"
- AND no published integration event contains "Key is under the mat"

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
