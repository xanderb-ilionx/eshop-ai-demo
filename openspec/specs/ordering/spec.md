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

### Requirement: Shipping

The system SHALL ship only a Paid order, publishing `OrderStatusChangedToShippedIntegrationEvent`, and SHALL answer
any other ship request with 500 and detail "Ship order failed to process.".

#### Scenario: Paid order shipped

- GIVEN a Paid order
- WHEN the client sends `PUT /api/orders/ship`
- THEN the response is 200, the order is Shipped with description "The order was shipped."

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
