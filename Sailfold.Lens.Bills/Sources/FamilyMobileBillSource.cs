using System.Globalization;
using Sailfold.Lens.Bills.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

namespace Sailfold.Lens.Bills.Sources;

/// <summary>
/// Reads the current bill from Family Mobile's account portal.
/// </summary>
/// <remarks>As of this writing, Family Mobile's login page sits behind an Imperva bot-detection challenge that
/// blocks the real login form from loading. This source's logic is left as-is rather than engineered around that
/// protection; expect <see cref="FetchBillDataAsync">FetchBillDataAsync</see> to fail until that changes on
/// Family Mobile's side.</remarks>
internal class FamilyMobileBillSource(
    ILogger<FamilyMobileBillSource> _logger,
    IConfiguration configuration
) : BillSourceBase("FamilyMobile", "FamilyMobileBillSource")
{
    private readonly string loginUrl = @"https://www.myfamilymobile.com/accountrecovery";
    private readonly string billPayUrl = @"https://www.myfamilymobile.com/checkout";

    /// <inheritdoc/>
    public override async Task LoginAsync(IPage page)
    {
        var phoneNumber = RequireSetting(configuration, "FamilyMobile:PhoneNumber");
        var password = RequireSetting(configuration, "FamilyMobile:Password");
        _logger.LogInformation("Initializing login for FamilyMobile...");
        await page.GotoAsync(loginUrl, new PageGotoOptions { Timeout = 30000 });
        await page.Locator("#createac-device").FillAsync(phoneNumber);
        await page.Locator("#btn_continue25").ClickAsync();
        await page.Locator("#password").FillAsync(password);
        await page.Locator("#btn_login").ClickAsync();
        _logger.LogInformation("Login submitted for FamilyMobile.");
    }

    /// <inheritdoc/>
    public override async Task<BillReport> FetchBillDataAsync(IPage page)
    {
        _logger.LogInformation("Fetching bill data...");

        var amountText = await page.Locator("div[tf-class='12-3-3-3'] strong.ng-binding")
            .InnerTextAsync();
        if (
            !decimal.TryParse(
                amountText.Trim(),
                NumberStyles.Currency,
                CultureInfo.GetCultureInfo("en-US"),
                out var amountDue
            )
        )
        {
            throw new BillRefreshException(
                "Family Mobile returned an amount that could not be parsed. Check the provider portal for a format change and retry."
            );
        }

        var dueDateText = await page.Locator("div[tf-class='12-6-6-6'] strong.ng-binding")
            .InnerTextAsync();
        if (
            !DateTime.TryParse(
                dueDateText.Trim(),
                CultureInfo.GetCultureInfo("en-US"),
                DateTimeStyles.AllowWhiteSpaces,
                out var dueDate
            )
        )
        {
            throw new BillRefreshException(
                "Family Mobile returned a due date that could not be parsed. Check the provider portal for a format change and retry."
            );
        }

        return new BillReport
        {
            Name = Name,
            AmountDue = amountDue,
            DueDate = dueDate,
            PaymentUrl = billPayUrl,
            Success = true,
            Message = "Fetched successfully",
        };
    }
}
