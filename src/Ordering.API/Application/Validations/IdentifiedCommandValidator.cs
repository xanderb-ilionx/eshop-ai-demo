namespace eShop.Ordering.API.Application.Validations;

public class IdentifiedCommandValidator : AbstractValidator<IdentifiedCommand<CreateOrderCommand, bool>>
{
    public IdentifiedCommandValidator(ILogger<IdentifiedCommandValidator> logger)
    {
        RuleFor(command => command.Id).NotEmpty();

        // Checked here, before the request id is recorded: a refused order sent again with the same request id must
        // be refused again, not answered as a duplicate of an order that was never created.
        RuleFor(command => command.Command.DeliveryInstruction)
            .MaximumLength(CreateOrderCommand.DeliveryInstructionMaxLength)
            .OverridePropertyName(nameof(CreateOrderCommand.DeliveryInstruction));

        if (logger.IsEnabled(LogLevel.Trace))
        {
            logger.LogTrace("INSTANCE CREATED - {ClassName}", GetType().Name);
        }
    }
}
