namespace Sailfold.Lens.Bills.Models;

/// <summary>One distinct bill seen at a provider, a row of <c>bills.observations</c>.</summary>
public sealed class BillObservation
{
    /// <summary>Gets or sets the identifier the database assigns.</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the bill source that reported it.</summary>
    public required string Source { get; set; }

    /// <summary>Gets or sets the bill's name.</summary>
    public required string Name { get; set; }

    /// <summary>Gets or sets the amount due.</summary>
    public decimal Amount { get; set; }

    /// <summary>Gets or sets the day the bill is due, when the provider gave one.</summary>
    public DateOnly? DueDate { get; set; }

    /// <summary>Gets or sets the address where the bill is paid.</summary>
    public required string PaymentUrl { get; set; }

    /// <summary>Gets or sets when the bill was first fetched.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets when the bill was last fetched.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}
