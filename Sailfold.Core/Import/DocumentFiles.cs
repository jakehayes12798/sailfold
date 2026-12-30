using System.Security.Cryptography;
using System.Text;
using Sailfold.Core.Configuration;
using Sailfold.Core.Tools;
using Microsoft.Extensions.Configuration;

namespace Sailfold.Core.Import;

/// <summary>Reads and writes content-addressed document payloads, with optional authenticated encryption.</summary>
public sealed partial class DocumentFiles
{
    /// <summary>The setting that names the folder imported documents are stored under.</summary>
    public const string RootKey = "Sailfold:Documents:Root";

    /// <summary>The documents folder when <see cref="RootKey">RootKey</see> is not set.</summary>
    public const string DefaultRoot = "C:/Dev/sailfold-documents";

    /// <summary>The documents folder the configuration names.</summary>
    /// <param name="configuration">The app's configuration.</param>
    /// <returns>The configured folder, or <see cref="DefaultRoot">the default</see> when the setting is absent.</returns>
    public static string RootFrom(IConfiguration configuration) => configuration[RootKey] ?? DefaultRoot;

    internal const string SecretId = "Sailfold:Documents:EncryptionKeySecretId";
    // Compatibility: the settings key before the rename. Read only to refuse to start, never to load a key.
    private const string RetiredSecretId = "GuardianEye:Documents:EncryptionKeySecretId";
    private const int NonceSize = 12;
    private const int TagSize = 16;
    // Compatibility: the header of every encrypted file already stored or backed up. It keeps the old product name; do not rename it.
    private static ReadOnlySpan<byte> Magic => "GuardianEyeDocument\x01"u8;
    private readonly byte[]? _key;

    /// <summary>Creates the document codec, passing a 32-byte key to enable encryption.</summary>
    public DocumentFiles(byte[]? key = null)
    {
        if (key is not null && key.Length != 32)
            throw new ArgumentException(
                "Document encryption requires exactly 32 key bytes. Check the Bitwarden document key.",
                nameof(key)
            );
        _key = key?.ToArray();
    }

    /// <summary>Whether configured writes require encryption.</summary>
    public bool EncryptionEnabled => _key is not null;

    /// <summary>
    /// Encrypts one sensitive database field with the document key (AES-256-GCM). The record id is authenticated with it, so a value
    /// copied onto another record does not decrypt. Unlike documents, fields are never stored unencrypted.
    /// </summary>
    /// <param name="value">The plaintext value. It is never included in an error message.</param>
    /// <param name="recordId">The id of the row that will hold the result.</param>
    /// <returns>The nonce, authentication tag and ciphertext, in that order.</returns>
    /// <exception cref="InvalidOperationException">No document encryption key is configured.</exception>
    public byte[] SealField(string value, Guid recordId)
    {
        var plaintext = Encoding.UTF8.GetBytes(value);
        var sealedValue = new byte[NonceSize + TagSize + plaintext.Length];
        var nonce = sealedValue.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var cipher = new AesGcm(RequireFieldKey(), TagSize);
        cipher.Encrypt(
            nonce,
            plaintext,
            sealedValue.AsSpan(NonceSize + TagSize),
            sealedValue.AsSpan(NonceSize, TagSize),
            recordId.ToByteArray()
        );
        CryptographicOperations.ZeroMemory(plaintext);
        return sealedValue;
    }

    /// <summary>Decrypts a field written by <see cref="SealField">SealField</see>.</summary>
    /// <param name="sealedValue">The stored bytes.</param>
    /// <param name="recordId">The id of the row holding the value.</param>
    /// <returns>The plaintext value.</returns>
    /// <exception cref="InvalidOperationException">No document encryption key is configured.</exception>
    /// <exception cref="DocumentFileException">The value is damaged, belongs to another record or was sealed with another key.</exception>
    public string OpenField(byte[] sealedValue, Guid recordId)
    {
        const string Failed =
            "A protected field could not be decrypted. Check that the original document encryption key is configured, or restore the database row from backup.";
        var key = RequireFieldKey();
        if (sealedValue.Length < NonceSize + TagSize)
            throw new DocumentFileException(Failed);
        var plaintext = new byte[sealedValue.Length - NonceSize - TagSize];
        try
        {
            using var cipher = new AesGcm(key, TagSize);
            cipher.Decrypt(
                sealedValue.AsSpan(0, NonceSize),
                sealedValue.AsSpan(NonceSize + TagSize),
                sealedValue.AsSpan(NonceSize, TagSize),
                plaintext,
                recordId.ToByteArray()
            );
            return Encoding.UTF8.GetString(plaintext);
        }
        catch (AuthenticationTagMismatchException ex)
        {
            throw new DocumentFileException(Failed, ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private byte[] RequireFieldKey() =>
        _key
        ?? throw new InvalidOperationException(
            $"Protected fields need document encryption. Set {SecretId} to the document key's Secrets Manager id and restart."
        );

    /// <summary>Loads the encryption key through the configured Bitwarden secret reference.</summary>
    /// <exception cref="InvalidOperationException">
    /// The key is only named by the settings key from before the rename, or the referenced secret does not hold a usable key.
    /// </exception>
    public static DocumentFiles FromConfiguration(IConfiguration configuration) =>
        FromConfiguration(configuration, id => SecretsManagerConfigurationExtensions.TryReadSecret(id, configuration));

    internal static DocumentFiles FromConfiguration(
        IConfiguration configuration,
        Func<string, (string? Value, string? Failure)> readSecret
    )
    {
        var secretId = configuration[SecretId];
        if (string.IsNullOrWhiteSpace(secretId))
        {
            // Carrying on would write new files unencrypted on a host that had encryption turned on.
            if (!string.IsNullOrWhiteSpace(configuration[RetiredSecretId]))
                throw new InvalidOperationException(
                    $"Document encryption is set under the old name {RetiredSecretId} and {SecretId} is not set, so files would be stored unencrypted. Rename the setting to {SecretId}, keeping its value (docs/rename-to-sailfold.md), then restart."
                );
            return new();
        }
        var (encoded, failure) = readSecret(secretId);
        Span<byte> key = stackalloc byte[32];
        try
        {
            if (
                encoded is null
                || !Convert.TryFromBase64String(encoded, key, out var count)
                || count != key.Length
            )
                throw new InvalidOperationException(
                    encoded is null
                        ? $"Could not load the document encryption key named by {SecretId}. {failure ?? $"Secret id '{secretId}' gave no value. Check BWS access and that the secret is not empty."} Then restart."
                        : $"Could not load a 32-byte base64 document encryption key from {SecretId}: secret '{secretId}' was read, but its value is not 32 bytes in base64. Point the setting at the secret that holds the document key, or restore that key's value, then restart."
                );
            return new DocumentFiles(key.ToArray());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Resolves database document storage paths within the configured store root.</summary>
    public static string ResolveStoredPath(string root, string relativePath)
    {
        var fullRoot = Path.GetFullPath(root);
        if (
            Path.IsPathRooted(relativePath)
            || string.IsNullOrWhiteSpace(relativePath)
            || relativePath
                .Split('/', '\\')
                .Any(part => part is ".." or "." or "" || part.Contains(':'))
        )
            throw new DocumentFileException(
                "The document storage path is invalid. Check its database reference and recover the original path before retrying."
            );
        return Path.GetFullPath(relativePath, fullRoot);
    }

    /// <summary>Reads a document and verifies its plaintext against the expected SHA-256 digest.</summary>
    public async Task<byte[]> ReadAsync(string path, string expectedHash)
    {
        RejectLink(path);
        return Decode(await File.ReadAllBytesAsync(path), expectedHash);
    }

    /// <summary>Stores a document without overwriting an existing verified payload.</summary>
    public async Task WriteAsync(string path, byte[] contents, string expectedHash)
    {
        if (File.Exists(path))
        {
            await ReadAsync(path, expectedHash);
            return;
        }
        try
        {
            await PublishAsync(path, Encode(contents, expectedHash), overwrite: false);
        }
        catch (IOException) when (File.Exists(path))
        {
            await ReadAsync(path, expectedHash);
        }
    }

    /// <summary>Upgrades a verified plaintext payload in place while application writers are stopped.</summary>
    public async Task UpgradeAsync(string path, string expectedHash)
    {
        if (!EncryptionEnabled)
            throw new InvalidOperationException(
                $"Configure {SecretId} before upgrading the document store."
            );
        RejectLink(path);
        var payload = await File.ReadAllBytesAsync(path);
        var contents = Decode(payload, expectedHash);
        if (HasHash(payload, expectedHash))
            await PublishAsync(path, Encode(contents, expectedHash), overwrite: true);
    }

    /// <summary>Verifies a duplicate's retained payload or restores a missing copy from the new input.</summary>
    public async Task VerifyOrRestoreAsync(
        string root,
        string relativePath,
        byte[] contents,
        string expectedHash
    )
    {
        var path = ResolveStoredPath(root, relativePath);
        RejectLink(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await WriteAsync(path, contents, expectedHash);
    }

    /// <summary>Checks, without changing anything, that a stored file can be removed.</summary>
    /// <param name="path">The full path of the file. A file that is already gone passes.</param>
    /// <exception cref="DocumentFileException">The path is a link or folder, or the file is read-only, in use or not accessible.</exception>
    public static void EnsureRemovable(string path)
    {
        RejectNonFile(path);
        if (!File.Exists(path))
            return;
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
            throw new DocumentFileException(
                "A stored file is read-only. Clear its read-only attribute in the document store and retry."
            );
        try
        {
            using var probe = new FileStream(
                path,
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.None
            );
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DocumentFileException(
                $"A stored file is in use or cannot be opened for removal ({ex.GetType().Name}). Close any program using the document store, check the folder permissions and retry.",
                ex
            );
        }
    }

    /// <summary>Removes a stored file and any temporary copies left beside it. Removing a file that is already gone succeeds.</summary>
    /// <param name="path">The full path of the file.</param>
    /// <exception cref="DocumentFileException">The path is a link or folder, or the file could not be removed.</exception>
    public static void Remove(string path)
    {
        RejectNonFile(path);
        try
        {
            var folder = Path.GetDirectoryName(path)!;
            if (!Directory.Exists(folder))
                return;
            foreach (var copy in Directory.GetFiles(folder, Path.GetFileName(path) + ".*.tmp"))
                File.Delete(copy);
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DocumentFileException(
                $"A stored file could not be removed ({ex.GetType().Name}). Close any program using the document store, check the folder permissions and retry.",
                ex
            );
        }
    }

    private static void RejectNonFile(string path)
    {
        RejectLink(path);
        if (Directory.Exists(path))
            throw new DocumentFileException(
                "A stored file path points at a folder. Move that folder out of the document store and retry."
            );
    }

    private byte[] Encode(byte[] contents, string expectedHash)
    {
        if (!HasHash(contents, expectedHash))
            throw new DocumentFileException(
                "The document bytes do not match their expected SHA-256. Check the source file and retry."
            );
        if (_key is null)
            return contents;
        var header = Magic.Length + NonceSize + TagSize;
        var payload = new byte[header + contents.Length];
        Magic.CopyTo(payload);
        var nonce = payload.AsSpan(Magic.Length, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var cipher = new AesGcm(_key, TagSize);
        cipher.Encrypt(
            nonce,
            contents,
            payload.AsSpan(header),
            payload.AsSpan(Magic.Length + NonceSize, TagSize),
            Convert.FromHexString(expectedHash)
        );
        return payload;
    }

    private byte[] Decode(byte[] payload, string expectedHash)
    {
        if (HasHash(payload, expectedHash))
            return payload;
        var header = Magic.Length + NonceSize + TagSize;
        if (!payload.AsSpan().StartsWith(Magic) || payload.Length < header)
            throw new DocumentFileException(
                "The stored document digest does not match. Check the document store or recover it from backup."
            );
        if (_key is null)
            throw new InvalidOperationException(
                $"The stored document is encrypted. Restore access to the key configured by {SecretId}."
            );
        var plaintext = new byte[payload.Length - header];
        try
        {
            using var cipher = new AesGcm(_key, TagSize);
            cipher.Decrypt(
                payload.AsSpan(Magic.Length, NonceSize),
                payload.AsSpan(header),
                payload.AsSpan(Magic.Length + NonceSize, TagSize),
                plaintext,
                Convert.FromHexString(expectedHash)
            );
            if (!HasHash(plaintext, expectedHash))
                throw new DocumentFileException(
                    "The decrypted document digest does not match its database reference. Recover the original file from backup."
                );
            return plaintext;
        }
        catch (AuthenticationTagMismatchException ex)
        {
            throw new DocumentFileException(
                "The stored document failed authentication. Check that the original encryption key is configured or recover the file from backup.",
                ex
            );
        }
    }

    private static bool HasHash(byte[] bytes, string expectedHash) =>
        string.Equals(
            Convert.ToHexString(SHA256.HashData(bytes)),
            expectedHash,
            StringComparison.OrdinalIgnoreCase
        );

    private static void RejectLink(string path)
    {
        for (
            FileSystemInfo? entry = new FileInfo(path);
            entry is not null;
            entry = entry switch
                {
                    FileInfo file => file.Directory,
                    DirectoryInfo directory => directory.Parent,
                    _ => null,
                }
        )
        {
            if (
                entry.LinkTarget is not null
                || (entry.Exists && entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            )
                throw new DocumentFileException(
                    "The document path contains a symbolic link or reparse point. Use an ordinary document store folder."
                );
        }
    }

    private static async Task PublishAsync(string path, byte[] payload, bool overwrite)
    {
        RejectLink(path);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (
                var stream = new FileStream(
                    temporary,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    81920,
                    true
                )
            )
            {
                await stream.WriteAsync(payload);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}

/// <summary>A document-store failure with an operator-safe cause and remediation message.</summary>
public sealed class DocumentFileException(string message, Exception? innerException = null)
    : IOException(message, innerException),
        ICallerFacingException
{
    /// <summary>The part of a failure that a caller may see.</summary>
    /// <param name="ex">The failure from reading, writing or removing a document.</param>
    /// <returns>The message of a <see cref="DocumentFileException">DocumentFileException</see>, or else only the exception type.</returns>
    public static string SafeCause(Exception ex) =>
        ex is DocumentFileException ? ex.Message : $"{ex.GetType().Name}.";
}
