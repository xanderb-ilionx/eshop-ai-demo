namespace eShop.Ordering.API.Application.Commands;

// Regular CommandHandler
public class SetPaymentFailedOrderStatusCommandHandler : IRequestHandler<SetPaymentFailedOrderStatusCommand, bool>
{
    private readonly IOrderRepository _orderRepository;

    public SetPaymentFailedOrderStatusCommandHandler(IOrderRepository orderRepository)
    {
        _orderRepository = orderRepository;
    }

    /// <summary>
    /// Handler which processes the command when
    /// the payment service reports that the payment failed
    /// </summary>
    /// <param name="command"></param>
    /// <returns></returns>
    public async Task<bool> Handle(SetPaymentFailedOrderStatusCommand command, CancellationToken cancellationToken)
    {
        // Locked like a customer cancel, so a payment failure and a cancel at the same time see the same status.
        var orderToUpdate = await _orderRepository.GetForUpdateAsync(command.OrderNumber);
        if (orderToUpdate == null)
        {
            return false;
        }

        orderToUpdate.SetCancelledStatusWhenPaymentFailed();
        return await _orderRepository.UnitOfWork.SaveEntitiesAsync(cancellationToken);
    }
}
