using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Sailfold.Core.Import;

/// <summary>A file written by <see cref="DocumentFiles.WriteSegmentedAsync">WriteSegmentedAsync</see>.</summary>
/// <param name="Sha256">SHA-256 of the unencrypted bytes, lower-case hex.</param>
/// <param name="Length">The unencrypted size.</param>
public sealed record SegmentedFile(string Sha256, long Length);

/// <summary>
/// The format for files too large to hold in memory. The content is encrypted in segments, so it can be written from a stream
/// and read from any position. Layout: magic, salt, plaintext length, seal, then each segment's ciphertext and tag. Each file
/// has its own key, derived from the document key and the salt; the segment number is the nonce, so segments cannot be
/// reordered; the seal binds the file to its SHA-256 and length, so it cannot be swapped or truncated.
/// </summary>
public sealed partial class DocumentFiles
{
    private const int SegmentSize = 64 * 1024;
    private const int SaltSize = 32;
    // Compatibility: the header of stored videos and backups, which keeps the old product name; do not rename it.
    private static ReadOnlySpan<byte> SegmentedMagic => "GuardianEyeSegmented\x01"u8;
    private static int SegmentedHeader => SegmentedMagic.Length + SaltSize + sizeof(long) + TagSize;

    /// <summary>Encrypts a stream into a new file, holding one segment in memory at a time.</summary>
    /// <param name="head">The first bytes of the content, already read from <paramref name="rest">rest</paramref>.</param>
    /// <param name="rest">The remainder of the content.</param>
    /// <param name="path">The file to create. It is deleted again when the write does not finish.</param>
    /// <param name="maxBytes">The largest content accepted.</param>
    /// <param name="token">Cancels the write.</param>
    /// <returns>The digest and length, or null when the content is larger than <paramref name="maxBytes">maxBytes</paramref>.</returns>
    /// <exception cref="InvalidOperationException">No document encryption key is configured.</exception>
    /// <exception cref="InvalidDataException">Reading <paramref name="rest">rest</paramref> failed.</exception>
    public async Task<SegmentedFile?> WriteSegmentedAsync(
        ReadOnlyMemory<byte> head,
        Stream rest,
        string path,
        long maxBytes,
        CancellationToken token = default
    )
    {
        var master = RequireFieldKey();
        RejectLink(path);
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var key = FileKey(master, salt);
        var plaintext = new byte[SegmentSize];
        var sealedSegment = new byte[SegmentSize + TagSize];
        var finished = false;
        try
        {
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
            using var cipher = new AesGcm(key, TagSize);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await output.WriteAsync(new byte[SegmentedHeader], token);
            long length = 0;
            long segment = 0;
            while (true)
            {
                var filled = 0;
                if (!head.IsEmpty)
                {
                    filled = Math.Min(head.Length, SegmentSize);
                    head.Span[..filled].CopyTo(plaintext);
                    head = head[filled..];
                }
                // A source that fails is told apart from a store that fails.
                try
                {
                    filled += await rest.ReadAtLeastAsync(
                        plaintext.AsMemory(filled),
                        SegmentSize - filled,
                        throwOnEndOfStream: false,
                        token
                    );
                }
                catch (IOException ex)
                {
                    throw new InvalidDataException("The content stopped arriving before it ended.", ex);
                }
                if (filled == 0)
                    break;
                length += filled;
                if (length > maxBytes)
                    return null;
                digest.AppendData(plaintext, 0, filled);
                cipher.Encrypt(
                    SegmentNonce(segment++),
                    plaintext.AsSpan(0, filled),
                    sealedSegment.AsSpan(0, filled),
                    sealedSegment.AsSpan(filled, TagSize)
                );
                await output.WriteAsync(sealedSegment.AsMemory(0, filled + TagSize), token);
                if (filled < SegmentSize)
                    break;
            }
            var hash = digest.GetHashAndReset();
            var header = new byte[SegmentedHeader];
            SegmentedMagic.CopyTo(header);
            salt.CopyTo(header, SegmentedMagic.Length);
            BinaryPrimitives.WriteInt64BigEndian(header.AsSpan(SegmentedMagic.Length + SaltSize), length);
            cipher.Encrypt(SealNonce(), [], [], header.AsSpan(header.Length - TagSize), SealData(hash, length));
            output.Position = 0;
            await output.WriteAsync(header, token);
            output.Flush(flushToDisk: true);
            finished = true;
            return new SegmentedFile(Convert.ToHexString(hash).ToLowerInvariant(), length);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            CryptographicOperations.ZeroMemory(key);
            // The stream is closed by now: a declared resource is disposed before the enclosing finally runs.
            if (!finished)
                File.Delete(path);
        }
    }

    /// <summary>Opens a segmented file as a seekable stream of its unencrypted content, decrypting only what is read.</summary>
    /// <param name="path">The full path.</param>
    /// <param name="expectedHash">The SHA-256 the database records.</param>
    /// <param name="length">The size the database records.</param>
    /// <returns>A read-only stream. Disposing it closes the file.</returns>
    /// <exception cref="DocumentFileException">The file is not the recorded one, is truncated or was written with another key. Reading
    /// a damaged segment throws the same.</exception>
    /// <exception cref="InvalidOperationException">No document encryption key is configured.</exception>
    public Stream OpenSegmented(string path, string expectedHash, long length)
    {
        var master = RequireFieldKey();
        RejectLink(path);
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920, true);
        try
        {
            var header = new byte[SegmentedHeader];
            var segments = (length + SegmentSize - 1) / SegmentSize;
            if (
                file.Length != SegmentedHeader + length + segments * TagSize
                || file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) != header.Length
                || !header.AsSpan().StartsWith(SegmentedMagic)
                || BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(SegmentedMagic.Length + SaltSize)) != length
            )
                throw new DocumentFileException(
                    "The stored file is incomplete or is not the recorded one. Check the document store or recover the file from backup."
                );
            var key = FileKey(master, header.AsSpan(SegmentedMagic.Length, SaltSize));
            var cipher = new AesGcm(key, TagSize);
            CryptographicOperations.ZeroMemory(key);
            try
            {
                cipher.Decrypt(
                    SealNonce(),
                    [],
                    header.AsSpan(header.Length - TagSize),
                    [],
                    SealData(Convert.FromHexString(expectedHash), length)
                );
            }
            catch (AuthenticationTagMismatchException ex)
            {
                cipher.Dispose();
                throw new DocumentFileException(
                    "The stored file failed authentication. Check that the original encryption key is configured or recover the file from backup.",
                    ex
                );
            }
            return new SegmentedReadStream(file, cipher, length);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>Reads a whole segmented file and checks every segment and the digest.</summary>
    /// <param name="path">The full path.</param>
    /// <param name="expectedHash">The SHA-256 the database records.</param>
    /// <param name="length">The size the database records.</param>
    /// <returns>A task that completes when the file is verified.</returns>
    /// <exception cref="DocumentFileException">The file is damaged or is not the recorded one.</exception>
    public async Task VerifySegmentedAsync(string path, string expectedHash, long length)
    {
        await using var content = OpenSegmented(path, expectedHash, length);
        var hash = await SHA256.HashDataAsync(content);
        if (!string.Equals(Convert.ToHexString(hash), expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new DocumentFileException(
                "The stored file's digest does not match its database reference. Recover the original file from backup."
            );
    }

    private static byte[] FileKey(byte[] master, ReadOnlySpan<byte> salt)
    {
        var key = new byte[32];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, master, key, salt, SegmentedMagic);
        return key;
    }

    // The first byte keeps the seal's nonce apart from every segment's.
    private static byte[] SegmentNonce(long segment)
    {
        var nonce = new byte[NonceSize];
        BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(NonceSize - sizeof(long)), segment);
        return nonce;
    }

    private static byte[] SealNonce()
    {
        var nonce = new byte[NonceSize];
        nonce[0] = 1;
        return nonce;
    }

    private static byte[] SealData(byte[] hash, long length)
    {
        var data = new byte[hash.Length + sizeof(long)];
        hash.CopyTo(data, 0);
        BinaryPrimitives.WriteInt64BigEndian(data.AsSpan(hash.Length), length);
        return data;
    }

    private sealed class SegmentedReadStream(FileStream file, AesGcm cipher, long length) : Stream
    {
        private readonly byte[] _plaintext = new byte[SegmentSize];
        private readonly byte[] _sealed = new byte[SegmentSize + TagSize];
        private long _loaded = -1;
        private long _position;

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;

        public override long Position
        {
            get => _position;
            set
            {
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                _position = value;
            }
        }

        public override long Seek(long offset, SeekOrigin origin) =>
            Position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                _ => length + offset,
            };

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position >= length || buffer.IsEmpty)
                return 0;
            var segment = _position / SegmentSize;
            var size = (int)Math.Min(SegmentSize, length - segment * SegmentSize);
            if (segment != _loaded)
            {
                _loaded = -1;
                file.Position = SegmentedHeader + segment * (SegmentSize + TagSize);
                await file.ReadExactlyAsync(_sealed.AsMemory(0, size + TagSize), cancellationToken);
                try
                {
                    cipher.Decrypt(
                        SegmentNonce(segment),
                        _sealed.AsSpan(0, size),
                        _sealed.AsSpan(size, TagSize),
                        _plaintext.AsSpan(0, size)
                    );
                }
                catch (AuthenticationTagMismatchException ex)
                {
                    throw new DocumentFileException(
                        "Part of the stored file is damaged. Recover the file from backup.",
                        ex
                    );
                }
                _loaded = segment;
            }
            var from = (int)(_position - segment * SegmentSize);
            var count = Math.Min(buffer.Length, size - from);
            _plaintext.AsMemory(from, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        public override void Flush() { }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CryptographicOperations.ZeroMemory(_plaintext);
                cipher.Dispose();
                file.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
