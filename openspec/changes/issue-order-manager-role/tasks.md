# Tasks

The criteria are the contract; the user approved them on 2026-12-23. Tests on Identity.API prove 1.1.1, 1.1.2, 1.1.3 and
1.1.6. A recorded end-to-end run proves 1.1.4 and 1.1.5.

## 1. Identity

- [ ] 1.1 Issue the role `order-manager` to the order manager
  - **AC-1.1.1** GIVEN a user with the role WHEN they sign in and get a token with the scope `orders` THEN the access token has
    exactly one claim `role: order-manager`
  - **AC-1.1.2** GIVEN alice or bob WHEN they sign in with the scope `orders` THEN the access token has no `role` claim
  - **AC-1.1.3** GIVEN a user with the role WHEN the token does not have the scope `orders` (for example only `basket`) THEN it
    has no `role` claim
  - **AC-1.1.4** GIVEN a Paid order WHEN the user with the role sends `PUT /api/orders/ship` with a real token of Identity.API
    THEN the response is 200 and the order is Shipped
  - **AC-1.1.5** GIVEN a Paid order WHEN alice or bob does the same THEN the response is 403 and the order stays Paid
  - **AC-1.1.6** GIVEN a database that already has alice and bob WHEN Identity.API starts, also a second time, THEN the role
    exists once, only the chosen user has it, and alice and bob are unchanged
