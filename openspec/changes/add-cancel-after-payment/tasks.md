# Tasks

The criteria under each task are the contract. Every task leaves the build and all tests green; only 1.2 changes the
golden master, and a person accepts that snapshot.

## 1. Ordering

- [x] 1.1 Publish a refund request when a refund domain event is raised (nothing raises it yet)
  - **AC-1.1.1** GIVEN an order with total 56.95 WHEN its refund domain event is handled THEN exactly one
    `OrderRefundRequestedIntegrationEvent` is saved, with the order id, the buyer's identity guid and amount 56.95
  - **AC-1.1.2** GIVEN the refund domain event WHEN it is handled THEN the integration event goes to the integration event
    log in the transaction of the order, not directly to the event bus
  - **AC-1.1.3** GIVEN any order WHEN it goes through today's life cycle THEN the API responses and published events are the
    same as before this task
- [ ] 1.2 Let a customer cancel a Paid order and request the refund
  - **AC-1.2.1** GIVEN a Paid order with total 56.95 WHEN the client sends `PUT /api/orders/cancel` THEN the response is
    200, the order is Cancelled, and one `OrderStatusChangedToCancelledIntegrationEvent` and one
    `OrderRefundRequestedIntegrationEvent` with amount 56.95 are published
  - **AC-1.2.2** GIVEN a Submitted, AwaitingValidation or StockConfirmed order WHEN the client cancels it THEN it is
    Cancelled and no refund is requested
  - **AC-1.2.3** GIVEN a Shipped order WHEN the client cancels it THEN the response is 500 with detail
    `Cancel order failed to process.`, the order stays Shipped and no event is published
  - **AC-1.2.4** GIVEN a Paid order that was cancelled WHEN the client cancels it again, with the same or with a new
    `x-requestid`, THEN no second refund is requested
