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
- [x] 1.2 Let a customer cancel a Paid order and request the refund
  - **AC-1.2.1** GIVEN a Paid order with total 56.95 WHEN the client sends `PUT /api/orders/cancel` THEN the response is
    200, the order is Cancelled, and one `OrderStatusChangedToCancelledIntegrationEvent` and one
    `OrderRefundRequestedIntegrationEvent` with amount 56.95 are published
  - **AC-1.2.2** GIVEN a Submitted, AwaitingValidation or StockConfirmed order WHEN the client cancels it THEN it is
    Cancelled and no refund is requested
  - **AC-1.2.3** GIVEN a Shipped order WHEN the client cancels it THEN the response is 500 with detail
    `Cancel order failed to process.`, the order stays Shipped and no event is published
  - **AC-1.2.4** GIVEN a Paid order that was cancelled WHEN the client cancels it again, with the same or with a new
    `x-requestid`, THEN no second refund is requested
- [x] 1.3 Request one refund when two cancellations arrive at the same time
  - **AC-1.3.1** GIVEN a Paid order WHEN two `PUT /api/orders/cancel` requests with different `x-requestid` values are
    handled at the same time THEN the order is Cancelled and exactly one `OrderRefundRequestedIntegrationEvent` is published
- [x] 1.4 Keep a Paid order when a payment failure arrives late
  - **AC-1.4.1** GIVEN a Paid order WHEN Ordering receives an `OrderPaymentFailedIntegrationEvent` for it THEN the order
    stays Paid and no event is published
- [x] 1.5 Do not cancel a Paid order when the refund request cannot be saved
  - **AC-1.5.1** GIVEN a Paid order WHEN the client cancels it and saving the refund request fails THEN the response is 500,
    the order stays Paid and no event is published; a later cancel, once saving works, cancels it and requests one refund
- [x] 1.6 Never ship an order that is cancelled at the same time
  - **AC-1.6.1** GIVEN a Paid order WHEN a cancel and a ship request are handled at the same time THEN exactly one succeeds and
    the other gets a 500; a Shipped order has no refund request, and a Cancelled order has exactly one
