using System.ComponentModel;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Sailfold.Core.Tools;
using Sailfold.Data;
using Microsoft.Extensions.Configuration;

namespace Sailfold.Lens.Health.Services;

/// <summary>Decodes recorded audio on the host and runs the pinned whisper.cpp v1.8.3 CLI through local anonymous pipes.</summary>
public sealed partial class WhisperRecordingTranscriber : ILocalRecordingTranscriber
{
    private const string Section = "GuardianEye:Recordings:LocalTranscription:";
    private const int PcmByteLimit = 900 * 16000 * 2;
    private readonly string ffmpeg;
    private readonly string whisper;
    private readonly string model;
    private readonly byte[] modelHash;

    private WhisperRecordingTranscriber(
        string ffmpeg,
        string whisper,
        string model,
        byte[] modelHash
    )
    {
        this.ffmpeg = ffmpeg;
        this.whisper = whisper;
        this.model = model;
        this.modelHash = modelHash;
    }

    /// <summary>Reads the operator's local paths and integrity check. A missing section leaves transcription disabled.</summary>
    /// <param name="configuration">Host configuration. Paths are never passed in through a tool call.</param>
    /// <returns>The configured local transcriber, or null when disabled.</returns>
    public static WhisperRecordingTranscriber? FromConfiguration(IConfiguration configuration)
    {
        var enabledSetting = configuration[Section + "Enabled"];
        if (string.IsNullOrWhiteSpace(enabledSetting))
            return null;
        if (!bool.TryParse(enabledSetting, out var enabled))
            throw new ToolException(
                $"The {Section}Enabled setting must be true or false. Correct the configuration and restart the local Health Lens."
            );
        if (!enabled)
            return null;
        var hash = configuration[Section + "ModelSha256"];
        if (hash is not { Length: 64 } || !hash.All(Uri.IsHexDigit))
            throw new ToolException(
                $"The {Section}ModelSha256 setting must be the 64-digit SHA-256 of the installed model. Correct the configuration and restart the local Health Lens."
            );
        return new WhisperRecordingTranscriber(
            LocalPath(configuration, "FfmpegPath"),
            LocalPath(configuration, "WhisperPath"),
            LocalPath(configuration, "ModelPath"),
            Convert.FromHexString(hash)
        );
    }

    /// <inheritdoc />
    public async Task<LocalTranscript> TranscribeAsync(
        byte[] audio,
        string contentType,
        CancellationToken cancellationToken
    )
    {
        var format = contentType switch
        {
            "audio/wav" => "wav",
            "audio/mpeg" => "mp3",
            "audio/mp4" => "mov",
            _ => throw new ToolException(
                "The recording has an unsupported audio type. Use a WAV, MP3, or M4A recording from list_call_recordings."
            ),
        };

        try
        {
            await using var modelStream = File.OpenRead(model);
            var actual = await SHA256.HashDataAsync(modelStream, cancellationToken);
            if (!actual.AsSpan().SequenceEqual(modelHash))
                throw new ToolException(
                    $"The local Whisper model checksum differs from {Section}ModelSha256. Restore the pinned model before retrying."
                );
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ToolException(
                $"The local Whisper model could not be read. Check {Section}ModelPath and the Health Lens account’s file access, then retry."
            );
        }

        using var pcm = await DecodeAsync(audio, format, cancellationToken);
        try
        {
            if (pcm.Length == 0 || pcm.Length % 2 != 0)
                throw new ToolException(
                    "FFmpeg did not decode valid audio. Check the source recording and try a supported audio file."
                );
            using var output = await RunAsync(
                whisper,
                "Whisper",
                WhisperArguments(model),
                async input =>
                {
                    // WAV over a pipe needs a real data length. Build only its 44-byte header.
                    using var header = new MemoryStream(capacity: 44);
                    using var writer = new BinaryWriter(header);
                    writer.Write("RIFF"u8);
                    writer.Write((int)pcm.Length + 36);
                    writer.Write("WAVEfmt "u8);
                    writer.Write(16);
                    writer.Write((short)1);
                    writer.Write((short)1);
                    writer.Write(16000);
                    writer.Write(32000);
                    writer.Write((short)2);
                    writer.Write((short)16);
                    writer.Write("data"u8);
                    writer.Write((int)pcm.Length);
                    writer.Flush();
                    header.Position = 0;
                    await header.CopyToAsync(input, cancellationToken);
                    pcm.Position = 0;
                    await pcm.CopyToAsync(input, cancellationToken);
                },
                1_048_576,
                TimeSpan.FromMinutes(10),
                cancellationToken
            );
            try
            {
                var text = new UTF8Encoding(false, true).GetString(
                    output.GetBuffer(),
                    0,
                    (int)output.Length
                );
                return new(
                    StripTimestamps(text),
                    "whisper.cpp 1.8.3",
                    $"ggml:{Convert.ToHexStringLower(modelHash)}",
                    Language: null
                );
            }
            catch (DecoderFallbackException)
            {
                throw new ToolException(
                    "Whisper printed text that was not valid UTF-8. Verify the pinned whisper.cpp v1.8.3 CLI with a synthetic recording and retry."
                );
            }
            finally
            {
                CryptographicOperations.ZeroMemory(
                    output.GetBuffer().AsSpan(0, (int)output.Length)
                );
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pcm.GetBuffer().AsSpan(0, (int)pcm.Length));
        }
    }

    /// <summary>Builds the whisper-cli arguments for audio on standard input and segments on standard output.</summary>
    /// <param name="model">Path to the local model.</param>
    /// <returns>The argument list.</returns>
    /// <remarks>
    /// Never add <c>-nt</c> (no timestamps): it changes how Whisper decodes, and recordings longer than
    /// 30 seconds can lose words with a successful exit. <see cref="StripTimestamps">StripTimestamps</see>
    /// removes the timestamps afterwards. v1.8.3 writes formatted stdout via the console on Windows. A
    /// non-dash output base enables the segment callback on redirected stdout. No file format flag is set.
    /// </remarks>
    internal static string[] WhisperArguments(string model) =>
        ["-m", model, "-ng", "-t", "4", "-l", "auto", "-f", "-", "-of", "unused"];

    /// <summary>Joins whisper-cli's timestamped segment lines into transcript text without the timestamps.</summary>
    /// <param name="output">The worker's standard output.</param>
    /// <returns>The segment text in order, trimmed.</returns>
    /// <exception cref="ToolException">A non-blank line is not a timestamped segment.</exception>
    internal static string StripTimestamps(string output)
    {
        var text = new StringBuilder(output.Length);
        foreach (var line in output.Split('\n'))
        {
            var content = line.TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(content))
                continue;
            var timestamp = SegmentTimestamp().Match(content);
            // The line itself is call content, so it stays out of the message.
            if (!timestamp.Success)
                throw new ToolException(
                    "Whisper printed a line without the expected segment timestamp. Verify that WhisperPath is the pinned whisper.cpp v1.8.3 CLI, then retry. No transcript was saved."
                );
            text.Append(content.AsSpan(timestamp.Length));
        }
        return text.ToString().Trim();
    }

    [GeneratedRegex(@"^\[\d{2,}:\d{2}:\d{2}\.\d{3} --> \d{2,}:\d{2}:\d{2}\.\d{3}\]  ")]
    private static partial Regex SegmentTimestamp();

    private async Task<MemoryStream> DecodeAsync(
        byte[] audio,
        string format,
        CancellationToken cancellationToken
    )
    {
        if (format != "mov")
            return await DecodeFromAsync(
                format,
                "pipe:0",
                ["-protocol_whitelist", "pipe"],
                input => input.WriteAsync(audio, cancellationToken).AsTask(),
                cancellationToken
            );

        DirectoryInfo? scratch = null;
        MemoryStream? decoded = null;
        try
        {
            // A moov atom at the end of a large M4A requires seeking backward after its index is read.
            scratch = CreateScratchDirectory();
            var source = Path.Combine(scratch.FullName, "source.m4a");
            await File.WriteAllBytesAsync(source, audio, cancellationToken);
            decoded = await DecodeFromAsync(
                format,
                source,
                [
                    "-protocol_whitelist",
                    "file,pipe",
                    "-enable_drefs",
                    "0",
                    "-use_absolute_path",
                    "0",
                ],
                _ => Task.CompletedTask,
                cancellationToken
            );
            return decoded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ToolException(
                "The private M4A scratch file could not be prepared. Check temporary disk space and permissions for the local Health Lens account, then retry."
            );
        }
        finally
        {
            try
            {
                if (scratch is not null)
                {
                    File.Delete(Path.Combine(scratch.FullName, "source.m4a"));
                    scratch.Delete();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (decoded is not null)
                {
                    CryptographicOperations.ZeroMemory(
                        decoded.GetBuffer().AsSpan(0, (int)decoded.Length)
                    );
                    decoded.Dispose();
                }
                throw new ToolException(
                    "The local Health Lens could not remove a private M4A scratch file. Ask the operator to clear guardianeye-call-* folders from the Lens account's temporary directory before retrying."
                );
            }
        }
    }

    private Task<MemoryStream> DecodeFromAsync(
        string format,
        string source,
        string[] inputOptions,
        Func<Stream, Task> stdin,
        CancellationToken cancellationToken
    ) =>
        RunAsync(
            ffmpeg,
            "FFmpeg",
            [
                "-hide_banner",
                "-nostdin",
                "-loglevel",
                "error",
                "-xerror",
                .. inputOptions,
                "-f",
                format,
                "-i",
                source,
                "-map",
                "0:a:0",
                "-t",
                "901",
                "-ac",
                "1",
                "-ar",
                "16000",
                "-f",
                "s16le",
                "pipe:1",
            ],
            stdin,
            PcmByteLimit,
            TimeSpan.FromMinutes(2),
            cancellationToken
        );

    private static DirectoryInfo CreateScratchDirectory()
    {
        if (!OperatingSystem.IsWindows())
            return Directory.CreateTempSubdirectory("guardianeye-call-");
        var temporaryRoot = Path.GetTempPath();
        if (temporaryRoot.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ToolException(
                "The local Health Lens temporary directory points to a network location. Configure a local encrypted temporary volume and restart the Lens."
            );
        using var identity = WindowsIdentity.GetCurrent();
        var owner = identity.User
            ?? throw new ToolException(
                "The local Health Lens account has no Windows identity for an owner-only scratch folder. Start the Lens from the household host account and try again."
            );
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(
            new FileSystemAccessRule(
                owner,
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow
            )
        );
        var directory = new DirectoryInfo(
            Path.Combine(temporaryRoot, "guardianeye-call-" + Guid.NewGuid().ToString("N"))
        );
        directory.Create(security);
        return directory;
    }

    private static string LocalPath(IConfiguration configuration, string name)
    {
        var value = configuration[Section + name];
        if (
            string.IsNullOrWhiteSpace(value)
            || !Path.IsPathFullyQualified(value)
            || value.StartsWith("//", StringComparison.Ordinal)
            || value.StartsWith(@"\\", StringComparison.Ordinal)
        )
            throw new ToolException(
                $"The {Section}{name} setting must be an absolute path to a local file. Correct the path and restart the local Health Lens."
            );
        return value;
    }

    private static async Task<MemoryStream> RunAsync(
        string executable,
        string name,
        string[] arguments,
        Func<Stream, Task> provideInput,
        int outputLimit,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        // Native workers have no access to credentials carried in the Health Lens environment.
        start.Environment.Clear();
        if (
            OperatingSystem.IsWindows()
            && Environment.GetEnvironmentVariable("SystemRoot") is { } systemRoot
        )
            start.Environment["SystemRoot"] = systemRoot;
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        try
        {
            if (!process.Start())
                throw new ToolException(
                    $"The local {name} worker could not start. Check its installation and try again."
                );
        }
        catch (Win32Exception ex)
        {
            throw new ToolException(
                $"The local {name} worker could not start (system error {ex.NativeErrorCode}). Check its configured executable and permissions."
            );
        }
        var input = SendAsync(process.StandardInput.BaseStream, provideInput);
        var discard = process.StandardError.BaseStream.CopyToAsync(Stream.Null, deadline.Token);
        var result = new MemoryStream();
        var completed = false;
        try
        {
            var buffer = new byte[8192];
            var stdout = process.StandardOutput.BaseStream;
            var read = 0;
            while ((read = await stdout.ReadAsync(buffer, deadline.Token)) != 0)
            {
                if (result.Length + read > outputLimit)
                    throw new ToolException(
                        $"The local {name} output exceeded its safe limit. Use a recording shorter than 15 minutes or check the local model; no transcript was saved."
                    );
                result.Write(buffer, 0, read);
            }
            await Task.WhenAll(input, discard, process.WaitForExitAsync(deadline.Token))
                .WaitAsync(deadline.Token);
            if (process.ExitCode != 0)
                throw new ToolException(
                    $"The local {name} worker exited with status {process.ExitCode}. Verify the local model and audio decoder with a synthetic clip; the recording was kept."
                );
            result.Position = 0;
            completed = true;
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ToolException(
                $"The local {name} worker exceeded its time limit. Try a shorter recording or verify worker performance on the host."
            );
        }
        catch (IOException)
        {
            throw new ToolException(
                $"The local {name} worker closed its audio pipe early. Verify the pinned tools and try a short synthetic recording."
            );
        }
        finally
        {
            if (!completed)
            {
                CryptographicOperations.ZeroMemory(
                    result.GetBuffer().AsSpan(0, (int)result.Length)
                );
                result.Dispose();
            }
            deadline.Cancel();
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                { /* The worker exited first. */
                }
            }
            try
            {
                await Task.WhenAll(input, discard);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException)
            { /* Original worker error is retained. */
            }
        }
    }

    private static async Task SendAsync(Stream stream, Func<Stream, Task> provideInput)
    {
        await using (stream)
            await provideInput(stream);
    }
}
