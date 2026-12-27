using Sailfold.Core.Import;

namespace Sailfold.Tests;

/// <summary>Exercises the shared bounded import reader with synthetic in-memory streams.</summary>
public sealed class BoundedUploadTests
{
    /// <summary>The complete payload spanning more than one read block is accepted at the exact limit.</summary>
    [Fact]
    public async Task Reads_across_blocks_at_the_exact_limit()
    {
        var bytes = Enumerable.Range(0, 131_073).Select(value => (byte)value).ToArray();
        using var input = new MemoryStream(bytes);
        var result = await BoundedUpload.ReadAsync(input, bytes.Length, () =>
            new InvalidOperationException(
                "This recording exceeds the upload limit. Choose a smaller file."
            )
        );
        Assert.Equal(bytes, result);
    }

    /// <summary>One excess byte triggers the error supplied by the caller.</summary>
    [Fact]
    public async Task Rejects_an_excess_byte_without_returning_partial_data()
    {
        using var input = new MemoryStream(new byte[65_537]);
        var error = new InvalidOperationException(
            "This recording exceeds the upload limit. Choose a smaller file."
        );
        Assert.Same(
            error,
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                BoundedUpload.ReadAsync(input, 65_536, () => error)
            )
        );
    }
}
