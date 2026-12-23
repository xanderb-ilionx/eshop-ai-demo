# Identity Specification

## Purpose

Which roles a user has and which access tokens carry them. It covers only what Ordering needs from Identity.API, which is
upstream code.

## Requirements

### Requirement: Roles in the access token for orders

The system SHALL put every role of the signed-in user as a `role` claim in an access token with the scope `orders`, and
SHALL put no `role` claim in an access token without that scope.

#### Scenario: Order manager signs in

- GIVEN a user with the role `order-manager`
- WHEN they sign in and get a token with the scope `orders`
- THEN the access token has exactly one claim `role: order-manager`

#### Scenario: Customer signs in

- GIVEN alice or bob, who have no role
- WHEN they sign in with the scope `orders`
- THEN the access token has no `role` claim

#### Scenario: Token that is not for orders

- GIVEN a user with the role `order-manager`
- WHEN they get a token without the scope `orders`, for example only `basket`
- THEN the access token has no `role` claim

#### Scenario: Order manager ships with a token of Identity

- GIVEN a Paid order
- WHEN the user with the role sends `PUT /api/orders/ship` with their access token
- THEN the response is 200 and the order is Shipped

#### Scenario: Customer cannot ship with a token of Identity

- GIVEN a Paid order
- WHEN alice or bob sends `PUT /api/orders/ship` with their access token
- THEN the response is 403 and the order stays Paid

### Requirement: Seeded order manager

The system SHALL have one demo user with the role `order-manager` after it starts, SHALL add that user and the role to a
database that does not have them, and SHALL leave the other users unchanged.

#### Scenario: Start on an existing database

- GIVEN a database that already has alice and bob
- WHEN Identity.API starts, also a second time
- THEN the role `order-manager` exists once and only the user `ordermanager` has it
- AND alice and bob are unchanged
