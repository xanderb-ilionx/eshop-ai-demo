# Add a delivery instruction to an order

Source: request of the product owner (no GitHub issue)

## Why

A customer who is not at home cannot tell the courier what to do with the parcel, such as "leave it with the neighbours at
number 12". Customers want to give one short instruction when they order and read it back in the details of the order.
The order details endpoint does not check who the order belongs to today, so a personal instruction would be readable by
any signed-in buyer; that has to be closed first.

## What Changes

- A customer can add an optional delivery instruction of at most 200 characters when placing an order, in the WebApp
  checkout and through `POST /api/orders`.
- `GET /api/orders/{orderId}` returns the delivery instruction, or `null` when there is none.
- `GET /api/orders/{orderId}` answers 404 for an order of another buyer.
- The instruction stays out of the logs and out of every integration event.

Not included: showing the instruction on a screen (there is no order details page in the WebApp, and the MAUI app is not
changed; a separate work item), changing the instruction after the order is placed, sending it to a delivery system.

## Impact

- Ordering.API: `CreateOrderRequest`, `CreateOrderCommand`, its validator and handler, the order details query and its
  view model, the details endpoint.
- Ordering.Domain and Ordering.Infrastructure: a new nullable column on the order, with a migration. Existing orders
  keep `null`; no backfill.
- WebApp: one input field on the checkout page and the field in its `CreateOrderRequest`. The change outside Ordering is
  kept to that.
- Golden master: the snapshot of the order details gains the field and the 404 for another buyer; a person accepts it.

## Assumptions

- The instruction is optional; an empty or whitespace-only text counts as no instruction · interview · confirmed by the
  product owner.
- Leading and trailing whitespace is removed before counting; line breaks are allowed · interview · confirmed by the
  product owner.
- The instruction cannot be changed after the order is placed · interview · confirmed by the product owner.
- Integration events do not carry the instruction; a later delivery process reads it through the API · interview ·
  confirmed by the product owner.
- Existing orders have no instruction and keep `null` · interview · confirmed by the product owner.
- Characters are counted as .NET counts the length of a string, so an emoji can count as 2 · writer · confirmed by the product owner.
- Another buyer's order answers 404 on `GET /api/orders/{orderId}` · interview · confirmed by the product owner.

## Open questions

None.
