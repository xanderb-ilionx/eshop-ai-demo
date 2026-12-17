# Tasks

## 1. Domain

- [ ] 1.1 Unit test: cancelling a Paid order makes it Cancelled and raises a refund domain event
- [ ] 1.2 Unit test: cancelling a Shipped order still throws `OrderingDomainException`
- [ ] 1.3 Change `Order.SetCancelledStatus` and add the refund domain event

## 2. Integration event

- [ ] 2.1 Add `OrderRefundRequestedIntegrationEvent` (order id, buyer identity, amount)
- [ ] 2.2 Domain event handler adds it through `IOrderingIntegrationEventService`, never `IEventBus`

## 3. Checks

- [ ] 3.1 Update the golden master snapshot for the cancel-after-payment step and explain the diff in the PR
- [ ] 3.2 Build without warnings; unit, functional, golden master and arch tests green
