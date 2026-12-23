# Delta for Checkout

## Purpose

The checkout page of the WebApp, where a signed-in customer places the order in their basket with Ordering.

## ADDED Requirements

### Requirement: Delivery instruction at checkout

The checkout page SHALL offer an optional delivery instruction field of at most 200 characters, SHALL send its text to
Ordering with the order, and SHALL send no instruction when the field is empty.

#### Scenario: Instruction entered at checkout

- GIVEN the checkout page
- WHEN the customer enters "Leave it with the neighbours at number 12" and places the order
- THEN Ordering stores the order with that instruction

#### Scenario: Field left empty

- GIVEN the checkout page
- WHEN the customer leaves the field empty and places the order
- THEN the order is placed with no instruction

#### Scenario: Instruction that is too long at checkout

- GIVEN the checkout page
- WHEN the customer enters 201 characters
- THEN the page shows a validation message on the field
- AND the order is not sent
