using System.Security.Cryptography;
using Sailfold.Core.Tools;
using Serilog;

namespace Sailfold.Core.Import;

/// <summary>
/// The import sandbox shared by Lenses: a file is read only if it is a plain file directly inside
/// the Pending folder (no paths, links or oversized files), read once so its hash and stored copy describe
/// identical bytes, and moved to the Processed folder after the Lens has recorded it.
/// </summary>
public static class PendingFolder
{
    /// <summary>The largest file, in bytes, that is accepted from the pending folder.</summary>
    public const long MaxBytes = 50L * 1024 * 1024;

    /// <summary>One file waiting to be imported.</summary>
    /// <param name="FileName">The file's name without its folder.</param>
    /// <param name="Extension">The file's extension.</param>
    /// <param name="ContentType">The media type of the file.</param>
    /// <param name="Bytes">The file's content.</param>
    /// <param name="Sha256">The SHA-256 hash of the content, used to recognize duplicates.</param>
    /// <param name="SourcePath">The full path the file was read from.</param>
    /// <param name="ProcessedRoot">The folder the file is moved under once imported.</param>
    public sealed record Pending(
        string FileName,
        string Extension,
        string ContentType,
        byte[] Bytes,
        string Sha256,
        string SourcePath,
        string ProcessedRoot
    );

    /// <summary>Reads one plain file from the Pending folder under <paramref name="root">root</paramref>.</summary>
    /// <param name="root">The import root that holds the Pending and Processed folders.</param>
    /// <param name="fileName">The untrusted file name, without a path.</param>
    /// <param name="allowedTypes">Accepted extensions and their content types.</param>
    /// <returns>The file's bytes, hash and type.</returns>
    /// <exception cref="ArgumentException">The name is not a plain file name.</exception>
    /// <exception cref="ToolException">The file is missing, linked, outside the folder, of an unsupported type or too large.</exception>
    public static async Task<Pending> ReadAsync(
        string root,
        string fileName,
        IReadOnlyDictionary<string, string> allowedTypes
    )
    {
        if (!IsFileName(fileName))
            throw new ArgumentException(
                "Provide a filename directly inside the import Pending folder.",
                nameof(fileName)
            );

        var pendingRoot = Path.GetFullPath(Path.Combine(root, "Pending"));
        var processedRoot = Path.GetFullPath(Path.Combine(root, "Processed"));
        Directory.CreateDirectory(pendingRoot);
        Directory.CreateDirectory(processedRoot);
        EnsureOrdinaryDirectory(pendingRoot);
        EnsureOrdinaryDirectory(processedRoot);

        var sourcePath = Path.GetFullPath(Path.Combine(pendingRoot, fileName));
        if (
            !sourcePath.StartsWith(
                pendingRoot + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase
            )
        )
            throw new ToolException(
                "The import file is not inside the Pending folder. Next step: copy the file into the Pending folder on the host and give its name only."
            );

        var info = new FileInfo(sourcePath);
        if (!info.Exists)
            throw new ToolException(
                $"No file named '{fileName}' is in the Pending folder. Next step: copy the file into the Pending folder on the host, check the name and try again."
            );
        if (
            (info.Attributes & FileAttributes.ReparsePoint) != 0
            || info.ResolveLinkTarget(returnFinalTarget: true) is not null
        )
            throw new ToolException(
                "The file is a symbolic link or reparse point, which is not accepted. Next step: copy the real file into the Pending folder and try again."
            );
        if (!allowedTypes.TryGetValue(info.Extension, out var contentType))
            throw new ToolException(
                $"Unsupported file type '{info.Extension}'. Allowed: {string.Join(", ", allowedTypes.Keys)}. Next step: convert or export the file to an allowed type and try again."
            );

        byte[] bytes;
        await using (
            var input = new FileStream(
                sourcePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.None,
                81920,
                useAsync: true
            )
        )
            bytes = await BoundedUpload.ReadAsync(input, MaxBytes, () =>
                new ToolException(
                    "The file is larger than 50 MB. Next step: split or compress it and try again."
                )
            );

        return new Pending(
            info.Name,
            info.Extension.ToLowerInvariant(),
            contentType,
            bytes,
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            sourcePath,
            processedRoot
        );
    }

    /// <summary>Moves an imported file out of the pending folder into its processed folder.</summary>
    public static void MoveToProcessed(Pending file)
    {
        var destination = Path.Combine(
            file.ProcessedRoot,
            $"{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}-{file.FileName}"
        );
        File.Move(file.SourcePath, destination);
    }

    /// <summary>Checks that an import filename is one ordinary name, without a directory path.</summary>
    /// <param name="fileName">The untrusted filename from a local folder or a received upload.</param>
    /// <returns>True when the name is suitable for use as import metadata.</returns>
    public static bool IsFileName(string fileName) =>
        !string.IsNullOrWhiteSpace(fileName)
        && !Path.IsPathRooted(fileName)
        && fileName is not ("." or "..")
        && !fileName.Contains('/')
        && !fileName.Contains('\\')
        && !fileName.Contains(':')
        && fileName.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !fileName.Any(char.IsControl)
        && string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal);

    private static void EnsureOrdinaryDirectory(string path)
    {
        var info = new DirectoryInfo(path);
        if (
            (info.Attributes & FileAttributes.ReparsePoint) != 0
            || info.ResolveLinkTarget(returnFinalTarget: true) is not null
        )
        {
            // The caller is not shown the host path; the operator finds it here.
            Log.Warning("Import directory {Path} is a symbolic link or reparse point.", path);
            throw new ToolException(
                $"The {info.Name} folder is a symbolic link or reparse point, which is not accepted. Next step: ask the household administrator to replace it with an ordinary folder; the server log has its path."
            );
        }
    }
}
