using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Sailfold.Core.Tools;
using Sailfold.Lens.Health.Services;
using Microsoft.Extensions.Configuration;

namespace Sailfold.Tests;

/// <summary>Local worker setting validation does not require access to real audio or installed models.</summary>
public sealed class WhisperRecordingTranscriberTests
{
    private const string Prefix = "GuardianEye:Recordings:LocalTranscription:";

    /// <summary>Only explicitly enabled and well-formed local settings can activate inference.</summary>
    [Fact]
    public void Disabled_or_unsafe_configuration_cannot_run_a_worker()
    {
        Assert.Null(WhisperRecordingTranscriber.FromConfiguration(Settings()));
        Assert.Null(WhisperRecordingTranscriber.FromConfiguration(Settings(("Enabled", "false"))));
        var enabled = Assert.Throws<ToolException>(() =>
            WhisperRecordingTranscriber.FromConfiguration(Settings(("Enabled", "yes")))
        );
        Assert.Contains("Enabled setting must be true or false", enabled.Message);
        var hash = Assert.Throws<ToolException>(() =>
            WhisperRecordingTranscriber.FromConfiguration(
                Settings(("Enabled", "true"), ("ModelSha256", "wrong"))
            )
        );
        Assert.Contains("64-digit SHA-256", hash.Message);
        var path = Assert.Throws<ToolException>(() =>
            WhisperRecordingTranscriber.FromConfiguration(
                Settings(
                    ("Enabled", "true"),
                    ("ModelSha256", new string('0', 64)),
                    ("FfmpegPath", "relative.exe")
                )
            )
        );
        Assert.Contains(
            "FfmpegPath setting must be an absolute path to a local file",
            path.Message
        );
    }

    /// <summary>Unsupported input or a replaced model is rejected before any child process is launched.</summary>
    [Fact]
    public async Task Worker_rejects_invalid_type_and_model_integrity()
    {
        var directory = Directory.CreateTempSubdirectory("guardianeye-transcript-fixture-");
        try
        {
            var model = Path.Combine(directory.FullName, "fixture-model.bin");
            var fixtureBytes = RandomNumberGenerator.GetBytes(32);
            await File.WriteAllBytesAsync(model, fixtureBytes);
            var unused = Path.Combine(directory.FullName, "missing-fixture-program.exe");
            var transcriber = WhisperRecordingTranscriber.FromConfiguration(
                Settings(
                    ("Enabled", "true"),
                    ("ModelSha256", new string('0', 64)),
                    ("FfmpegPath", unused),
                    ("WhisperPath", unused),
                    ("ModelPath", model)
                )
            )!;
            var type = await Assert.ThrowsAsync<ToolException>(() =>
                transcriber.TranscribeAsync([], "text/plain", default)
            );
            Assert.Contains("Use a WAV, MP3, or M4A recording", type.Message);
            var hash = await Assert.ThrowsAsync<ToolException>(() =>
                transcriber.TranscribeAsync([], "audio/wav", default)
            );
            Assert.Contains("Restore the pinned model", hash.Message);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Running without timestamps drops words from long recordings, so the flag stays off.</summary>
    [Fact]
    public void Worker_keeps_timestamps_on_so_long_audio_is_not_cut_off()
    {
        var arguments = WhisperRecordingTranscriber.WhisperArguments("fixture-model.bin");
        Assert.DoesNotContain("-nt", arguments);
        Assert.DoesNotContain("--no-timestamps", arguments);
    }

    /// <summary>Stored text carries every segment and none of the timestamps.</summary>
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Segment_timestamps_are_removed_from_the_transcript(string newline)
    {
        var output = string.Join(
            newline,
            "",
            "[00:00:00.000 --> 00:00:04.800]   First synthetic sentence.",
            "[00:00:04.800 --> 00:00:31.500]   Meet at [10:30] by the blue door,",
            "[100:00:31.500 --> 100:00:40.000]   then the final word.",
            ""
        );
        Assert.Equal(
            "First synthetic sentence. Meet at [10:30] by the blue door, then the final word.",
            WhisperRecordingTranscriber.StripTimestamps(output)
        );
        Assert.Equal("", WhisperRecordingTranscriber.StripTimestamps(newline));
    }

    /// <summary>Unrecognized worker output is refused without repeating what was said.</summary>
    [Fact]
    public void Output_without_segment_timestamps_is_refused_without_echoing_it()
    {
        var refused = Assert.Throws<ToolException>(() =>
            WhisperRecordingTranscriber.StripTimestamps("Synthetic unformatted words.")
        );
        Assert.Contains("pinned whisper.cpp v1.8.3 CLI", refused.Message);
        Assert.DoesNotContain("unformatted words", refused.Message);
    }

    /// <summary>
    /// The pinned worker returns the end of a synthetic clip longer than one 30 second Whisper window.
    /// </summary>
    [WhisperFact]
    public async Task Real_worker_transcribes_a_long_clip_to_the_end()
    {
        var model = Environment.GetEnvironmentVariable(WhisperFactAttribute.Model)!;
        var directory = Directory.CreateTempSubdirectory("guardianeye-transcript-fixture-");
        try
        {
            var clip = Path.Combine(directory.FullName, "long.wav");
            await SpeakAsync(
                string.Join(
                    " ",
                    Enumerable
                        .Range(1, 10)
                        .Select(item =>
                            $"Item {item}. The synthetic reminder is to bring the blue folder to the appointment."
                        )
                ) + " The final code word is lighthouse.",
                clip
            );
            await using var modelStream = File.OpenRead(model);
            var transcriber = WhisperRecordingTranscriber.FromConfiguration(
                Settings(
                    ("Enabled", "true"),
                    ("ModelSha256", Convert.ToHexString(await SHA256.HashDataAsync(modelStream))),
                    (
                        "FfmpegPath",
                        Environment.GetEnvironmentVariable(WhisperFactAttribute.Ffmpeg)!
                    ),
                    (
                        "WhisperPath",
                        Environment.GetEnvironmentVariable(WhisperFactAttribute.Whisper)!
                    ),
                    ("ModelPath", model)
                )
            )!;
            var transcript = await transcriber.TranscribeAsync(
                await File.ReadAllBytesAsync(clip),
                "audio/wav",
                default
            );
            Assert.Contains("lighthouse", transcript.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(10, Regex.Matches(transcript.Text, "blue folder").Count);
            Assert.DoesNotContain("-->", transcript.Text);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>Writes a phone-rate clip with the offline Windows voice that exposed the lost words.</summary>
    private static async Task SpeakAsync(string text, string path)
    {
        var script = $"""
            Add-Type -AssemblyName System.Speech
            $s = New-Object System.Speech.Synthesis.SpeechSynthesizer
            $s.SelectVoice('Microsoft Zira Desktop')
            $f = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(8000, 'Sixteen', 'Mono')
            $s.SetOutputToWaveFile('{path.Replace("'", "''")}', $f)
            $s.Speak('{text}')
            $s.Dispose()
            """;
        using var process = Process.Start(
            new ProcessStartInfo(
                "powershell.exe",
                [
                    "-NoProfile",
                    "-NonInteractive",
                    "-EncodedCommand",
                    Convert.ToBase64String(Encoding.Unicode.GetBytes(script)),
                ]
            )
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            }
        )!;
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));
        Assert.True(
            process.ExitCode == 0 && File.Exists(path),
            $"Windows speech synthesis exited with status {process.ExitCode}. Install the Microsoft Zira Desktop voice and retry."
        );
    }

    private static IConfiguration Settings(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(
                values.Select(pair =>
                    KeyValuePair.Create<string, string?>(Prefix + pair.Key, pair.Value)
                )
            )
            .Build();
}

/// <summary>Runs a test only on Windows when the paths to the installed local transcription tools are set.</summary>
public sealed class WhisperFactAttribute : FactAttribute
{
    /// <summary>Environment variable naming the FFmpeg executable.</summary>
    public const string Ffmpeg = "GUARDIANEYE_TEST_FFMPEG";

    /// <summary>Environment variable naming the whisper-cli executable.</summary>
    public const string Whisper = "GUARDIANEYE_TEST_WHISPER";

    /// <summary>Environment variable naming the Whisper model file.</summary>
    public const string Model = "GUARDIANEYE_TEST_WHISPER_MODEL";

    /// <summary>Sets the skip reason when the tools are not available.</summary>
    public WhisperFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1
    )
        : base(sourceFilePath, sourceLineNumber)
    {
        if (
            !OperatingSystem.IsWindows()
            || new[] { Ffmpeg, Whisper, Model }.Any(name =>
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name))
            )
        )
            Skip = $"On Windows, set {Ffmpeg}, {Whisper} and {Model} to run the real local worker.";
    }
}
