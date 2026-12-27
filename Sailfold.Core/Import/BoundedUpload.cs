using System.Buffers;

namespace Sailfold.Core.Import;

/// <summary>Reads a bounded import stream without leaving its temporary buffers populated.</summary>
public static class BoundedUpload
{
    /// <summary>Reads the input once or throws before accepting bytes beyond the configured maximum.</summary>
    /// <param name="input">An already validated and opened input stream.</param>
    /// <param name="maximumBytes">The largest payload the importer accepts.</param>
    /// <param name="createLimitError">Creates a caller-appropriate size-limit error.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The bounded bytes, owned by the caller.</returns>
    public static async Task<byte[]> ReadAsync(
        Stream input,
        long maximumBytes,
        Func<Exception> createLimitError,
        CancellationToken cancellationToken = default
    )
    {
        const int blockSize = 64 * 1024;
        var blocks = new List<(byte[] Buffer, int Length)>();
        var current = ArrayPool<byte>.Shared.Rent(blockSize);
        var length = 0;
        var used = 0;
        try
        {
            while (true)
            {
                var read = await input.ReadAsync(
                    current.AsMemory(used, blockSize - used),
                    cancellationToken
                );
                if (read == 0)
                    break;
                if ((long)length + read > maximumBytes)
                    throw createLimitError();
                length = checked(length + read);
                used += read;
                if (used == blockSize)
                {
                    var next = ArrayPool<byte>.Shared.Rent(blockSize);
                    blocks.Add((current, used));
                    current = next;
                    used = 0;
                }
            }
            var result = new byte[length];
            var offset = 0;
            foreach (var (buffer, count) in blocks)
            {
                buffer.AsSpan(0, count).CopyTo(result.AsSpan(offset));
                offset += count;
            }
            current.AsSpan(0, used).CopyTo(result.AsSpan(offset));
            return result;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(current, clearArray: true);
            foreach (var (buffer, _) in blocks)
                ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }
}
