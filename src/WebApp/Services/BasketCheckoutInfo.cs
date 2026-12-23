using System.ComponentModel.DataAnnotations;

namespace eShop.WebApp.Services;

public class BasketCheckoutInfo
{
    private const int DeliveryInstructionMaxLength = 200;

    [Required]
    public string? Street { get; set; }

    [Required]
    public string? City { get; set; }

    [Required]
    public string? State { get; set; }

    [Required]
    public string? Country { get; set; }

    [Required]
    public string? ZipCode { get; set; }

    // Normalized before validation, so that it is counted as Ordering counts it: without surrounding whitespace, and
    // with one character per line break (a browser submits two). Null when nothing is left.
    // Not [StringLength]: that is also checked in the browser, which counts the text before it is normalized.
    [CustomValidation(typeof(BasketCheckoutInfo), nameof(ValidateDeliveryInstruction))]
    public string? DeliveryInstruction
    {
        get;
        set => field = string.IsNullOrWhiteSpace(value) ? null : value.ReplaceLineEndings("\n").Trim();
    }

    public string? Buyer { get; set; }
    public Guid RequestId { get; set; }

    public static ValidationResult? ValidateDeliveryInstruction(string? instruction, ValidationContext context) =>
        instruction?.Length > DeliveryInstructionMaxLength
            ? new ValidationResult($"The delivery instruction can have at most {DeliveryInstructionMaxLength} characters.", [context.MemberName!])
            : ValidationResult.Success;
}
