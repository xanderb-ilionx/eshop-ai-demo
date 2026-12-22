namespace eShop.Ordering.Domain.AggregatesModel.OrderAggregate;

//This is just the RepositoryContracts or Interface defined at the Domain Layer
//as requisite for the Order Aggregate

public interface IOrderRepository : IRepository<Order>
{
    Order Add(Order order);

    void Update(Order order);

    Task<Order> GetAsync(int orderId);

    /// <summary>
    /// Gets the order and locks it until the current transaction ends, so a concurrent command that also loads it this
    /// way waits and then sees this transaction's outcome.
    /// </summary>
    Task<Order> GetForUpdateAsync(int orderId);
}
