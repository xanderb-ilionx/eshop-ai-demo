# Delta for Ordering

## MODIFIED Requirements

### Requirement: Cancelling an order

The system SHALL let a customer cancel an order that is not yet Shipped, publishing
`OrderStatusChangedToCancelledIntegrationEvent`; when the order was Paid it SHALL also publish
`OrderRefundRequestedIntegrationEvent` with the order id, buyer and order total. The system SHALL answer a cancel of a
Shipped order with 500 and detail "Cancel order failed to process." without changing it.
(Previously: a Paid order could not be cancelled.)

#### Scenario: Submitted order cancelled

- GIVEN a Submitted order
- WHEN the client sends `PUT /api/orders/cancel`
- THEN the response is 200, the order is Cancelled and the status-change event is published
- AND no refund is requested

#### Scenario: Paid order cancelled and refunded

- GIVEN a Paid order with total 56.95
- WHEN the client sends `PUT /api/orders/cancel`
- THEN the response is 200 and the order is Cancelled
- AND `OrderStatusChangedToCancelledIntegrationEvent` and `OrderRefundRequestedIntegrationEvent` (amount 56.95) are
  published

#### Scenario: Shipped order cannot be cancelled

- GIVEN a Shipped order
- WHEN the client sends `PUT /api/orders/cancel`
- THEN the response is 500 with detail "Cancel order failed to process."
- AND the order stays Shipped and no event is published
