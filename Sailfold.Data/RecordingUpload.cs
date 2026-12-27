using System.Security.Cryptography;
using Sailfold.Core.Import;

namespace Sailfold.Data;

/// <summary>A validated audio upload awaiting explicit confirmation in the original native session.</summary>
public sealed class RecordingUpload : IDisposable
{
    internal RecordingUpload(
        RecordingImport request,
        Guid subjectId,
        string subject,
        byte[] bytes,
        string hash,
        AudioProbe.Result audio
    )
    {
        Request = request;
        SubjectId = subjectId;
        Subject = subject;
        Bytes = bytes;
        Hash = hash;
        Audio = audio;
    }

    internal RecordingImport Request { get; }
    internal byte[] Bytes { get; }
    internal string Hash { get; }
    internal AudioProbe.Result Audio { get; }

    /// <summary>Gets the previewed subject's stable identifier.</summary>
    public Guid SubjectId { get; }

    /// <summary>Gets the previewed subject's display name.</summary>
    public string Subject { get; }

    /// <summary>Gets the name of the shared recording file.</summary>
    public string FileName => Request.FileName;

    /// <summary>Gets the format independently detected from the audio bytes.</summary>
    public string ContentType => Audio.ContentType;

    /// <summary>Gets the validated upload length in bytes.</summary>
    public long SizeBytes => Bytes.LongLength;

    /// <summary>Gets the duration when the audio header supplies one.</summary>
    public int? DurationSeconds => Audio.DurationSeconds;

    /// <summary>Gets the counterparty the member entered, when supplied.</summary>
    public string? Counterparty => Request.Counterparty;

    /// <summary>Clears the memory containing the uncommitted recording.</summary>
    public void Dispose() => CryptographicOperations.ZeroMemory(Bytes);
}

/// <summary>Authorized audio for one mobile playback request.</summary>
/// <param name="ContentType">The media type determined when the recording was imported.</param>
/// <param name="Bytes">The decrypted bytes, to be cleared after sending.</param>
public sealed record RecordingPlayback(string ContentType, byte[] Bytes);
