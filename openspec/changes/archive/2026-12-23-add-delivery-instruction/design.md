# Design

## Decisions

- The instruction gets its own field on the order · `Description` is the status text the system writes and overwrites
  on every status change · reusing `Description` was rejected, because the instruction would be lost at the first
  status change.
- Another buyer's order answers 404, not 403 · a 403 would confirm that the order number exists · 403 was rejected for
  that reason.

## Contracts and schema

- `POST /api/orders`, body `CreateOrderRequest`: new optional string `DeliveryInstruction`. Compatible: a client that
  leaves it out keeps working.
- `GET /api/orders/{orderId}`, response `Order`: new field `deliveryInstruction`, a string or `null`. Compatible for
  readers that ignore unknown fields. The response changes to 404 for an order of another buyer; the WebApp and the MAUI
  app only request their own orders.
- `GET /api/orders` (the summaries) does not change.
- Database: a new nullable column on the orders table, at most 200 characters, added by a migration. Existing rows
  keep `NULL`. Nothing is deleted or rewritten.
- Integration events: no change.

## Destructive operations

| Operation | Authorized | Note |
| --- | --- | --- |
| `Down` of migration `AddOrderDeliveryInstruction` drops the `DeliveryInstruction` column, and with it every stored instruction | no | Found during the work. Safe default: `Down` refuses (raises an error) while any order holds an instruction, so it only drops an empty column. |
