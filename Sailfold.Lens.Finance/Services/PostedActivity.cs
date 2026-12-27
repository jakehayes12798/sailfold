using Sailfold.Lens.Finance.Models;

namespace Sailfold.Lens.Finance.Services;

/// <summary>The one definition of which stored transactions count as a person's own spending or credits.</summary>
public static class PostedActivity
{
    /// <summary>
    /// A person's current, posted transactions, leaving out transfers and credit card payments. Positive amounts are spending and
    /// negative amounts are credits, including refunds.
    /// </summary>
    /// <param name="transactions">The transactions to filter.</param>
    /// <param name="subjectId">The person they belong to.</param>
    /// <returns>The filtered query.</returns>
    public static IQueryable<FinanceTransaction> For(
        IQueryable<FinanceTransaction> transactions,
        Guid subjectId
    ) =>
        transactions.Where(t =>
            t.SubjectId == subjectId
            && t.IsCurrent
            && !t.Pending
            && t.CategoryPrimary != "TRANSFER_OUT"
            && t.CategoryPrimary != "TRANSFER_IN"
            && t.CategoryDetailed != "LOAN_PAYMENTS_CREDIT_CARD_PAYMENT"
        );
}
