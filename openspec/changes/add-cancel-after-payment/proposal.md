# Add cancel after payment

## Intent

Customers change their mind after paying, before the parcel leaves. Today support has to refuse them: Ordering
rejects a cancel of a Paid order with a 500. A Paid order that has not shipped should be cancellable, and the payment
should be refunded.

## Scope

In scope:

- A Paid order can be cancelled by the customer; it becomes Cancelled.
- Ordering publishes a new `OrderRefundRequestedIntegrationEvent` (order id, buyer, amount) next to the usual
  `OrderStatusChangedToCancelledIntegrationEvent`, through the integration event log like every other event.
- The golden master snapshot `A_customer_cancels_before_and_after_payment` changes accordingly.

Out of scope:

- Handling the refund in PaymentProcessor (one service in this demo).
- Cancelling a Shipped order (still refused) and changing the 500 into a 4xx for refused cancels.
- Partial cancellation of order lines.

## Approach

Change the guard in `Order.SetCancelledStatus` to refuse only Shipped orders, and raise a domain event for a refund
when the cancelled order was Paid. A domain event handler adds the integration event to the event log, in the same
transaction as the status change. No change to the API surface.
