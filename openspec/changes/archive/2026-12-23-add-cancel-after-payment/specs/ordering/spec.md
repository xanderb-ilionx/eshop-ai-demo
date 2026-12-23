# Delta for Ordering

## REMOVED Requirements

### Requirement: Cancelling an order

**Reason**: A Paid order can now be cancelled, so the scenario "Paid order cannot be cancelled" no longer holds.
**Migration**: Replaced by "Cancelling an order until it ships".

## ADDED Requirements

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
