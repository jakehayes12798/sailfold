using System.Reflection;
using Sailfold.Lens.Bills.Interfaces;
using Sailfold.Lens.Bills.Models;
using Sailfold.Lens.Bills.Sources;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Playwright;

namespace Sailfold.Tests;

/// <summary>
/// How each provider bill source reads the amount and due date it finds on a page. The page is a synthetic stand-in
/// that holds text under the selectors the source asks for: no browser runs and no provider is contacted, so these
/// tests do not show that the selectors still match a provider's real site.
/// </summary>
public sealed class BillSourceParsingTests
{
    private const string FamilyMobile = "FamilyMobile";
    private const string FirstEnergy = "FirstEnergy";

    /// <summary>A page's text is read with US currency and date rules, whatever the surrounding spaces.</summary>
    /// <param name="provider">The provider whose source reads the page.</param>
    /// <param name="amountText">The amount as the page shows it.</param>
    /// <param name="dueText">The due date as the page shows it.</param>
    /// <param name="amount">The amount expected, as text so that no rounding is involved.</param>
    [Theory]
    [InlineData(FamilyMobile, "$45.00", "03/15/2030", "45.00")]
    [InlineData(FamilyMobile, "  $1,234.56\n", " March 15, 2030 ", "1234.56")]
    [InlineData(FirstEnergy, "$0.00", "3/15/2030", "0.00")]
    [InlineData(FirstEnergy, "\t$2,010.09 ", "Mar 15, 2030", "2010.09")]
    public async Task The_amount_and_due_date_on_the_page_are_read(
        string provider,
        string amountText,
        string dueText,
        string amount
    )
    {
        var source = Source(provider);

        var bill = await source.FetchBillDataAsync(Page(provider, amountText, dueText));

        Assert.True(bill.Success);
        Assert.Equal(source.Name, bill.Name);
        Assert.Equal(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), bill.AmountDue);
        Assert.Equal(new DateTime(2030, 3, 15), bill.DueDate);
        Assert.StartsWith("https://", bill.PaymentUrl);
    }

    /// <summary>Text that is not an amount is refused with the next step, never reported as a zero balance.</summary>
    /// <param name="provider">The provider whose source reads the page.</param>
    /// <param name="amountText">The unreadable amount.</param>
    [Theory]
    [InlineData(FamilyMobile, "")]
    [InlineData(FamilyMobile, "See statement")]
    [InlineData(FirstEnergy, "")]
    [InlineData(FirstEnergy, "--")]
    public async Task An_unreadable_amount_is_refused(string provider, string amountText)
    {
        var failure = await Assert.ThrowsAsync<BillRefreshException>(
            () => Source(provider).FetchBillDataAsync(Page(provider, amountText, "03/15/2030"))
        );

        Assert.Contains("an amount that could not be parsed", failure.Message);
        Assert.Contains("Check the provider portal", failure.Message);
    }

    /// <summary>Text that is not a date is refused with the next step, so no bill carries a made-up due date.</summary>
    /// <param name="provider">The provider whose source reads the page.</param>
    /// <param name="dueText">The unreadable due date.</param>
    [Theory]
    [InlineData(FamilyMobile, "")]
    [InlineData(FamilyMobile, "Due now")]
    [InlineData(FirstEnergy, "13/45/2030")]
    [InlineData(FirstEnergy, "Paid")]
    public async Task An_unreadable_due_date_is_refused(string provider, string dueText)
    {
        var failure = await Assert.ThrowsAsync<BillRefreshException>(
            () => Source(provider).FetchBillDataAsync(Page(provider, "$45.00", dueText))
        );

        Assert.Contains("a due date that could not be parsed", failure.Message);
        Assert.Contains("Check the provider portal", failure.Message);
    }

    private static IBillSource Source(string provider)
    {
        var configuration = new ConfigurationBuilder().Build();
        return provider == FamilyMobile
            ? new FamilyMobileBillSource(NullLogger<FamilyMobileBillSource>.Instance, configuration)
            : new FirstEnergyBillSource(NullLogger<FirstEnergyBillSource>.Instance, configuration);
    }

    private static IPage Page(string provider, string amountText, string dueText)
    {
        var page = DispatchProxy.Create<IPage, SyntheticPage>();
        var text = ((SyntheticPage)(object)page).Text;
        var (amount, due) = provider == FamilyMobile
            ? ("div[tf-class='12-3-3-3'] strong.ng-binding", "div[tf-class='12-6-6-6'] strong.ng-binding")
            : (".overview-amount-wrapper .overview-amount", ".overview-amount-wrapper .standard-text b");
        text[amount] = amountText;
        text[due] = dueText;
        return page;
    }

    /// <summary>Answers the two ways the sources read text: from the page by selector, or from a locator.</summary>
    public class SyntheticPage : DispatchProxy
    {
        /// <summary>The text shown under each selector.</summary>
        public Dictionary<string, string> Text { get; } = [];

        /// <inheritdoc/>
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case nameof(IPage.InnerTextAsync):
                    return Task.FromResult(Text[(string)args![0]!]);
                case nameof(IPage.Locator):
                    var locator = Create<ILocator, SyntheticLocator>();
                    ((SyntheticLocator)(object)locator).Value = Text[(string)args![0]!];
                    return locator;
                default:
                    throw new NotSupportedException(
                        $"The synthetic bill page does not answer {targetMethod?.Name}. Add it to {nameof(SyntheticPage)}."
                    );
            }
        }
    }

    /// <summary>The element found by a selector on the synthetic page.</summary>
    public class SyntheticLocator : DispatchProxy
    {
        /// <summary>The element's text.</summary>
        public string Value { get; set; } = "";

        /// <inheritdoc/>
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == nameof(ILocator.InnerTextAsync)
                ? Task.FromResult(Value)
                : throw new NotSupportedException(
                    $"The synthetic bill element does not answer {targetMethod?.Name}. Add it to {nameof(SyntheticLocator)}."
                );
    }
}
