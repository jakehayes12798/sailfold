using Sailfold.Lens.Finance.Services;

namespace Sailfold.Gateway;

/// <summary>Limits how many credit-report PDFs are held in memory at once.</summary>
/// <param name="capacity">The number of uploads that may be read at the same time.</param>
internal sealed class CreditReportUploadSlots(int capacity)
{
    private readonly SemaphoreSlim _free = new(capacity, capacity);

    /// <summary>Takes a slot without waiting; disposing the result frees it.</summary>
    /// <returns>The held slot.</returns>
    /// <exception cref="CreditReportImportException">When every slot is in use.</exception>
    public IDisposable Enter() =>
        _free.Wait(0)
            ? new Slot(_free)
            : throw new CreditReportImportException(
                "This report was not read because other credit reports are still being processed. Wait a minute, return to the upload page and send it again."
            );

    private sealed class Slot(SemaphoreSlim free) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                free.Release();
        }
    }
}
