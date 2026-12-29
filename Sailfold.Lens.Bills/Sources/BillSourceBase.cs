using Sailfold.Core.Tools;
using Sailfold.Lens.Bills.Interfaces;
using Sailfold.Lens.Bills.Models;
using Microsoft.Playwright;

namespace Sailfold.Lens.Bills.Sources;

/// <summary>
/// Provides a base implementation for bill sources that interact with web pages to retrieve billing information.
/// </summary>
/// <remarks>This abstract class defines the core contract for bill scraping operations, including login and bill
/// data retrieval. Derived classes should implement the required methods to support specific bill sources.</remarks>
public abstract class BillSourceBase(string sourceName, string historyKey) : IBillSource
{
    /// <inheritdoc/>
    public string Name { get; } = sourceName;

    /// <inheritdoc/>
    public string HistoryKey { get; } = historyKey;

    /// <inheritdoc/>
    public abstract Task LoginAsync(IPage page);

    /// <inheritdoc/>
    public abstract Task<BillReport> FetchBillDataAsync(IPage page);

    private protected static string RequireSetting(
        Microsoft.Extensions.Configuration.IConfiguration config,
        string key
    ) =>
        config[key] is { Length: > 0 } value
            ? value
            : throw new BillRefreshException(
                $"Missing {key}. Set it in the Bills Lens private configuration and retry."
            );
}

internal sealed class BillRefreshException(string message)
    : Exception(message),
        ICallerFacingException;
