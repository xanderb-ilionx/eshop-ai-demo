# Delta for Ordering

## ADDED Requirements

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
