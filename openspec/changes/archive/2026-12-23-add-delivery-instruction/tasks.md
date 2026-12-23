# Tasks

The criteria under each task are the contract. Every task leaves the build and all tests green. Tasks 1.1 and 1.2 change
the golden master; a person accepts the new snapshots.

## 1. Ordering

- [x] 1.1 Return the details of an order only to its buyer
  - **AC-1.1.1** GIVEN an order placed by buyer A WHEN buyer A sends `GET /api/orders/{orderId}` THEN the response is 200
    with the order details
  - **AC-1.1.2** GIVEN an order placed by buyer A WHEN buyer B sends `GET /api/orders/{orderId}` THEN the response is 404
    and the body contains none of the order's details
  - **AC-1.1.3** GIVEN no order with id 999999 WHEN a buyer sends `GET /api/orders/999999` THEN the response is 404, as
    before
- [x] 1.2 Store a delivery instruction with a new order and return it in the details
  - **AC-1.2.1** GIVEN a basket with 1 × Mug at 8.50 WHEN the buyer posts it to `POST /api/orders` with delivery
    instruction "Leave it with the neighbours at number 12" THEN the response is 200 and `GET /api/orders/{orderId}`
    returns `deliveryInstruction` "Leave it with the neighbours at number 12"
  - **AC-1.2.2** GIVEN a basket WHEN the buyer places an order with an instruction of 200 characters THEN the order is
    created and the details return all 200 characters
  - **AC-1.2.3** GIVEN a basket WHEN the buyer places an order with an instruction of 201 characters THEN the response is
    400, no order is created and no integration event is published
  - **AC-1.2.4** GIVEN a basket WHEN the buyer places an order with instruction "  Ring twice  " followed by 195 spaces
    THEN the order is created and the details return "Ring twice"
  - **AC-1.2.5** GIVEN a basket WHEN the buyer places an order without an instruction THEN the order is created and the
    details return `deliveryInstruction` `null`
  - **AC-1.2.6** GIVEN a basket WHEN the buyer places an order with an instruction of 3 spaces THEN the order is created
    and the details return `deliveryInstruction` `null`
  - **AC-1.2.7** GIVEN an order stored before the migration WHEN the buyer reads its details THEN `deliveryInstruction`
    is `null`, and the migration deletes and rewrites no existing data
  - **AC-1.2.8** GIVEN a basket WHEN the buyer places an order with instruction "Key is under the mat" THEN no log line
    contains "Key is under the mat"
  - **AC-1.2.9** GIVEN a basket WHEN the buyer places an order with instruction "Key is under the mat" THEN
    `OrderStartedIntegrationEvent`, `OrderStatusChangedToSubmittedIntegrationEvent` and every later event of that order
    contain no "Key is under the mat"
  - **AC-1.2.10** GIVEN a basket WHEN the buyer sends the same `POST /api/orders` twice with the same `x-requestid` and an
    instruction THEN exactly one order exists, with that instruction
  - **AC-1.2.11** GIVEN a `POST /api/orders` that was refused with 400 for an instruction of 201 characters WHEN the buyer
    sends it again with the same `x-requestid` THEN the response is 400 again and no order exists
  - **AC-1.2.12** GIVEN a basket WHEN the buyer places an order with an instruction of 201 characters that contains
    "Key is under the mat" and the order is refused THEN no log line contains "Key is under the mat"
  - Pointer: today `LoggingBehavior` logs the whole command and `CreateOrderCommandHandler` logs the whole order.

## 2. WebApp

- [x] 2.1 Let the customer enter a delivery instruction at checkout
  - **AC-2.1.1** GIVEN the checkout page WHEN the customer enters "Leave it with the neighbours at number 12" and places
    the order THEN Ordering stores the order with that instruction
  - **AC-2.1.2** GIVEN the checkout page WHEN the customer leaves the field empty and places the order THEN the order is
    placed with no instruction
  - **AC-2.1.3** GIVEN the checkout page WHEN the customer enters 201 characters THEN the page shows a validation message
    on the field and does not send the order
  - **AC-2.1.4** GIVEN the checkout page WHEN the customer enters "Ring twice", a line break and "Then try number 12" and
    places the order THEN Ordering stores the order with both lines, and the line break counts as one character
  - **AC-2.1.5** GIVEN the checkout page WHEN the customer enters "  Ring twice  " followed by 195 spaces and places the
    order THEN Ordering stores the order with instruction "Ring twice"
