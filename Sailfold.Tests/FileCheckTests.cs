using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Sailfold.Core.Import;
using Sailfold.Core.Logging;
using Sailfold.Data;
using Sailfold.Gateway;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol;

namespace Sailfold.Tests;

/// <summary>The stored-file check: what it reports, that it changes nothing and who may read it. Synthetic files, no database.</summary>
public sealed class FileCheckTests : IDisposable
{
    private const string Admin = "https://test.example/|admin";
    private const string Member = "https://test.example/|member";
    private static readonly DateTimeOffset Now = new(2030, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly string root = Path.Combine(Path.GetTempPath(), $"ge-file-check-{Guid.NewGuid():N}");
    private readonly DocumentFiles files = new(RandomNumberGenerator.GetBytes(32));

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Accessor(HttpContext context) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = context;
    }

    private string Documents => Path.Combine(root, "documents");
    private string Attachments => Path.Combine(root, "attachments");
    private string ReportFile => Path.Combine(root, "file-check.json");
    private FileCheck Check => new(files, Documents, Attachments);

    public FileCheckTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, recursive: true);

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private async Task<StoredFile> Document(string name, string kind = "document")
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("synthetic " + name);
        await files.VerifyOrRestoreAsync(Documents, name, bytes, Hash(bytes));
        return new(kind, Guid.NewGuid(), "application/pdf", Hash(bytes), bytes.Length, name);
    }

    private async Task<StoredFile> Video(string name)
    {
        var bytes = RandomNumberGenerator.GetBytes(200_000);
        Directory.CreateDirectory(Attachments);
        var written = await files.WriteSegmentedAsync(
            default,
            new MemoryStream(bytes),
            Path.Combine(Attachments, name),
            1_000_000
        );
        return new("attachment", Guid.NewGuid(), "video/mp4", written!.Sha256, written.Length, name);
    }

    private Task<FileCheckReport> Run(params StoredFile[] listed) =>
        Check.RunAsync(_ => Task.FromResult(listed.ToList()), new FixedClock(), default);

    private Dictionary<string, (long Length, string Hash)> Contents() =>
        Directory
            .GetFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => f, f => (new FileInfo(f).Length, Hash(File.ReadAllBytes(f))));

    /// <summary>Encrypted documents, recordings and videos that match are not reported, including ones just added.</summary>
    [Fact]
    public async Task Matching_files_are_not_reported()
    {
        var document = await Document("a.pdf");
        var recording = await Document("call.m4a", "recording");
        var video = await Video("clip.mp4");

        var first = await Run(document, video);
        var second = await Run(document, video, recording);

        Assert.Empty(first.Problems);
        Assert.Empty(second.Problems);
        Assert.Equal(3, second.FilesChecked);
        Assert.DoesNotContain(FileCheck.Conditions(second), c => c.Active);
    }

    /// <summary>Altered, replaced and missing files are each classified, and nothing on disk changes.</summary>
    [Fact]
    public async Task Damage_is_classified_and_nothing_is_changed()
    {
        var altered = await Document("altered.pdf");
        var replaced = await Document("replaced.pdf");
        var other = await Document("other.pdf");
        var missing = await Document("missing.pdf");
        var video = await Video("damaged.mp4");
        var gone = await Video("gone.mp4");
        Flip(Path.Combine(Documents, altered.StoragePath));
        Flip(Path.Combine(Attachments, video.StoragePath));
        File.Copy(Path.Combine(Documents, other.StoragePath), Path.Combine(Documents, replaced.StoragePath), true);
        File.Delete(Path.Combine(Documents, missing.StoragePath));
        File.Delete(Path.Combine(Attachments, gone.StoragePath));
        var before = Contents();

        var report = await Run(altered, replaced, other, missing, video, gone);

        Assert.Equal(
            [
                (altered.Id, "altered"),
                (replaced.Id, "altered"),
                (missing.Id, "missing"),
                (video.Id, "altered"),
                (gone.Id, "missing"),
            ],
            report.Problems.Select(p => (p.Id, p.Condition))
        );
        Assert.Equal(before, Contents());
        Assert.Equal(["files:missing", "files:altered"], FileCheck.Conditions(report).Where(c => c.Active).Select(c => c.Key));
        Assert.All(
            FileCheck.Conditions(report),
            c => Assert.DoesNotContain(".pdf", c.Problem + c.Recovery)
        );
    }

    /// <summary>Without the key an encrypted file is unreadable, not damaged, and the cause holds no host path.</summary>
    [Fact]
    public async Task A_missing_key_is_unreadable_rather_than_altered()
    {
        var document = await Document("a.pdf");

        var problem = await new FileCheck(new DocumentFiles(), Documents, Attachments).CheckAsync(document);

        Assert.Equal("unreadable", problem!.Condition);
        Assert.DoesNotContain(root, problem.Cause);
    }

    /// <summary>A record deleted while the check ran is not reported as missing.</summary>
    [Fact]
    public async Task A_record_removed_during_the_check_is_not_damage()
    {
        var removed = new StoredFile("document", Guid.NewGuid(), "application/pdf", new string('0', 64), 1, "x.pdf");
        var passes = 0;

        var report = await Check.RunAsync(
            _ => Task.FromResult<List<StoredFile>>(passes++ == 0 ? [removed] : []),
            new FixedClock(),
            default
        );

        Assert.Empty(report.Problems);
    }

    /// <summary>An administrator gets the report with a next step; another member is refused.</summary>
    [Fact]
    public async Task Only_an_administrator_reads_the_report()
    {
        var missing = await Document("missing.pdf");
        File.Delete(Path.Combine(Documents, missing.StoragePath));
        await FileCheck.WriteReportAsync(ReportFile, await Run(missing), default);

        var reply = JsonDocument.Parse(await Tools(Admin).GetFileCheck()).RootElement;

        Assert.False(reply.GetProperty("outOfDate").GetBoolean());
        Assert.Equal(1, reply.GetProperty("problemCount").GetInt32());
        Assert.Contains("Restore", reply.GetProperty("problems")[0].GetProperty("nextStep").GetString());
        Assert.False(GatewayPolicy.MayCall(Options(), Caller(Member), HostStatusTools.FileCheckToolName));
        Assert.True(GatewayPolicy.MayCall(Options(), Caller(Admin), HostStatusTools.FileCheckToolName));
        var refusal = await Assert.ThrowsAsync<McpException>(() => Tools(Member).GetFileCheck());
        Assert.Contains("administrators", refusal.Message);
        Assert.DoesNotContain("missing.pdf", refusal.Message);
    }

    /// <summary>Every problem past the first hundred can be read, and a negative offset is refused.</summary>
    [Fact]
    public async Task All_problems_can_be_paged_through()
    {
        var problems = Enumerable
            .Range(0, 205)
            .Select(i => new FileProblem("missing", "document", Guid.NewGuid(), $"p/{i}", "No file."))
            .ToList();
        await FileCheck.WriteReportAsync(ReportFile, new(Now, 1, 205, problems), default);
        List<Guid> seen = [];
        int? offset = 0;

        while (offset is { } from)
        {
            var reply = JsonDocument.Parse(await Tools(Admin).GetFileCheck(from)).RootElement;
            seen.AddRange(reply.GetProperty("problems").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()));
            var next = reply.GetProperty("nextOffset");
            offset = next.ValueKind == JsonValueKind.Null ? null : next.GetInt32();
        }

        Assert.Equal(problems.Select(p => p.Id), seen);
        var refusal = await Assert.ThrowsAsync<McpException>(() => Tools(Admin).GetFileCheck(-1));
        Assert.Contains("cannot be negative", refusal.Message);
    }

    /// <summary>The default report sits in the folder the log is really written to.</summary>
    [Fact]
    public void The_default_report_is_beside_the_resolved_log()
    {
        var path = FileCheck.ReportPath(new ConfigurationBuilder().Build());

        Assert.Equal(
            Path.GetDirectoryName(SerilogSetup.ResolveLogPath("C:/Dev/logs/guardianeye-gateway.log")),
            Path.GetDirectoryName(path)
        );
        Assert.Equal("file-check.json", Path.GetFileName(path));
    }

    /// <summary>No report yet, or a damaged one, names the next step.</summary>
    [Theory]
    [InlineData(null, "No file check has finished yet")]
    [InlineData("not json", "could not be read")]
    [InlineData("{}", "incomplete")]
    public async Task An_unusable_report_names_the_next_step(string? content, string expected)
    {
        if (content is not null)
            await File.WriteAllTextAsync(ReportFile, content);

        var failure = await Assert.ThrowsAsync<McpException>(() => Tools(Admin).GetFileCheck());

        Assert.Contains(expected, failure.Message);
    }

    private static void Flip(string path)
    {
        var bytes = File.ReadAllBytes(path);
        bytes[^1] ^= 0xFF;
        File.WriteAllBytes(path, bytes);
    }

    private static GatewayOptions Options() =>
        new() { HostWatch = new() { Administrators = [Admin] } };

    private static HttpContext Caller(string login)
    {
        var parts = login.Split('|', 2);
        return new DefaultHttpContext
        {
            User = new ClaimsPrincipal(
                new ClaimsIdentity(
                    [new("iss", parts[0]), new("sub", parts[1]), new(GatewayPolicy.AccessClaim, "write")],
                    "test"
                )
            ),
        };
    }

    private HostStatusTools Tools(string login) =>
        new(
            Options(),
            new ConfigurationBuilder()
                .AddInMemoryCollection([new("Gateway:FileCheck:ReportPath", ReportFile)])
                .Build(),
            new Accessor(Caller(login)),
            new FixedClock()
        );
}

/// <summary>The stored-file check reads every table that records a stored file.</summary>
public sealed class FileCheckListTests(DbFixture fx) : IClassFixture<DbFixture>
{
    /// <summary>A document row is listed with its recorded fingerprint and path.</summary>
    [DbFact]
    public async Task Stored_rows_are_listed()
    {
        var person = fx.NewPerson();
        await using var db = fx.Core();
        var row = new SourceDocument
        {
            HouseholdId = await db.DataSubjects.Where(s => s.Id == person.Id).Select(s => s.HouseholdId).SingleAsync(),
            SubjectId = person.Id,
            Domain = "pets",
            FileName = "synthetic.pdf",
            ContentType = "application/pdf",
            Sha256 = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(),
            SizeBytes = 1,
            StoragePath = "pets/synthetic",
        };
        db.SourceDocuments.Add(row);
        await db.SaveChangesAsync();

        var listed = await FileCheck.ListAsync(db, default);

        Assert.Contains(
            new StoredFile("document", row.Id, row.ContentType, row.Sha256, 1, row.StoragePath),
            listed
        );
    }
}
