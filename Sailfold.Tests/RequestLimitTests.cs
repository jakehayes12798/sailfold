using System.Security.Cryptography;
using System.Text;
using Sailfold.Gateway;
using Sailfold.Lens.Finance.Interfaces;
using Sailfold.Lens.Finance.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;

namespace Sailfold.Tests;

/// <summary>What an anonymous request may cost: bytes read, uploads held and lookups sent to Plaid.</summary>
public sealed class RequestLimitTests
{
    /// <summary>The file is not read when the link token is refused.</summary>
    [Fact]
    public async Task An_upload_refused_at_admission_leaves_the_file_unread()
    {
        const string head =
            "--b\r\nContent-Disposition: form-data; name=\"state\"\r\n\r\nnot-a-live-token\r\n"
            + "--b\r\nContent-Disposition: form-data; name=\"report\"; filename=\"r.pdf\"\r\n\r\n";
        using var body = new MemoryStream(
            Encoding.ASCII.GetBytes(head + new string('x', 1_000_000) + "\r\n--b--\r\n")
        );
        var request = new DefaultHttpContext().Request;
        request.ContentType = "multipart/form-data; boundary=b";
        request.Body = body;
        string? seen = null;

        await Assert.ThrowsAsync<CreditReportImportException>(() =>
            CreditReportUploadReader.ReadAsync(
                request,
                token =>
                {
                    seen = token;
                    throw new CreditReportImportException("refused");
                },
                CancellationToken.None
            )
        );

        Assert.Equal("not-a-live-token", seen);
        Assert.True(body.Position < 100_000, $"Read {body.Position} bytes before refusing.");
    }

    /// <summary>Missing, malformed and unknown link tokens are refused.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("not a token")]
    [InlineData("abcdefghijklmnopqrstuvwxyz")]
    public void An_upload_link_that_is_not_live_is_refused(string? token)
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var flow = new CreditReportImportFlow(
            null!,
            null!,
            cache,
            null!,
            null!,
            "https://example.test"
        );

        Assert.Throws<CreditReportImportException>(() => flow.RequireActiveUploadLink(token, Guid.NewGuid()));
    }

    /// <summary>A third upload waits for a slot, and freeing a slot twice adds none.</summary>
    [Fact]
    public void Only_so_many_uploads_are_read_at_once()
    {
        var slots = new CreditReportUploadSlots(2);
        var first = slots.Enter();
        using var second = slots.Enter();

        Assert.Throws<CreditReportImportException>(() => slots.Enter());
        first.Dispose();
        first.Dispose();
        using var third = slots.Enter();
        Assert.Throws<CreditReportImportException>(() => slots.Enter());
    }

    /// <summary>A public IPv6 subscriber is one caller; IPv4 and tailnet addresses stay separate.</summary>
    [Theory]
    [InlineData("2001:db8:1:2:aaaa::1", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2:bbbb::2", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:3::1", "2001:db8:1:3::/64")]
    [InlineData("fd7a:115c:a1e0::5", "fd7a:115c:a1e0::5")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::1", "::1")]
    [InlineData(null, "unknown")]
    public void Addresses_are_counted_by_subscriber(string? address, string expected) =>
        Assert.Equal(
            expected,
            GatewayRateLimit.AddressPartition(
                address is null ? null : System.Net.IPAddress.Parse(address)
            )
        );

    /// <summary>The body limit holds with and without a declared length.</summary>
    [Theory]
    [InlineData(BoundedRequestBody.PlaidWebhookBytes, true)]
    [InlineData(BoundedRequestBody.PlaidWebhookBytes + 1, false)]
    public async Task A_webhook_body_is_bounded_whether_or_not_its_length_is_declared(
        int length,
        bool accepted
    )
    {
        foreach (long? declared in new long?[] { length, null })
        {
            var request = new DefaultHttpContext().Request;
            request.Body = new MemoryStream(Encoding.ASCII.GetBytes(new string('a', length)));
            request.ContentLength = declared;

            var body = await BoundedRequestBody.ReadAsync(
                request,
                BoundedRequestBody.PlaidWebhookBytes,
                CancellationToken.None
            );

            Assert.Equal(accepted ? length : null, body?.Length);
        }
    }

    /// <summary>A lookup Plaid refuses rejects the webhook and is not repeated at once.</summary>
    [Fact]
    public async Task A_failed_key_lookup_refuses_the_webhook_and_is_remembered_for_a_minute()
    {
        var source = new FakeFinanceSource
        {
            KeyFailure = new FinanceSourceException("INVALID_FIELD", "no such key"),
        };
        var clock = new Clock();
        var verifier = new PlaidWebhookVerifier(source, clock);

        Assert.False(await verifier.VerifyAsync(Jwt("unknown"), "{}", default));
        Assert.False(await verifier.VerifyAsync(Jwt("unknown"), "{}", default));
        Assert.Equal(1, source.KeyLookups);

        clock.Now += TimeSpan.FromMinutes(2);
        Assert.False(await verifier.VerifyAsync(Jwt("unknown"), "{}", default));
        Assert.Equal(2, source.KeyLookups);
    }

    /// <summary>Invented key ids cannot drive an unbounded number of lookups.</summary>
    [Fact]
    public async Task Many_unknown_key_ids_reach_Plaid_only_so_often()
    {
        var source = new FakeFinanceSource
        {
            KeyFailure = new FinanceSourceException("INVALID_FIELD", "no such key"),
        };
        var verifier = new PlaidWebhookVerifier(source, new Clock());

        for (var i = 0; i < 50; i++)
            await verifier.VerifyAsync(Jwt($"unknown-{i}"), "{}", default);
        await verifier.VerifyAsync(Jwt(new string('k', 200)), "{}", default);

        Assert.Equal(10, source.KeyLookups);
    }

    /// <summary>A real key is reused.</summary>
    [Fact]
    public async Task A_found_key_is_fetched_once()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var point = ecdsa.ExportParameters(false).Q;
        var source = new FakeFinanceSource
        {
            Key = new WebhookKey(B64(point.X!), B64(point.Y!)),
        };
        var verifier = new PlaidWebhookVerifier(source, new Clock());

        for (var i = 0; i < 20; i++)
            await verifier.VerifyAsync(Jwt("known"), "{}", default);

        Assert.Equal(1, source.KeyLookups);
    }

    /// <summary>Invented key ids cannot stop a key that was found before from being fetched again when it expires.</summary>
    [Fact]
    public async Task Unknown_key_ids_do_not_block_refreshing_a_found_key()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var point = ecdsa.ExportParameters(false).Q;
        var source = new FakeFinanceSource
        {
            Key = new WebhookKey(B64(point.X!), B64(point.Y!)),
        };
        var clock = new Clock();
        var verifier = new PlaidWebhookVerifier(source, clock);
        await verifier.VerifyAsync(Jwt("known"), "{}", default);

        clock.Now += TimeSpan.FromHours(2);
        source.KeyFailure = new FinanceSourceException("INVALID_FIELD", "no such key");
        for (var i = 0; i < 50; i++)
            await verifier.VerifyAsync(Jwt($"unknown-{i}"), "{}", default);
        source.KeyFailure = null;
        var before = source.KeyLookups;
        await verifier.VerifyAsync(Jwt("known"), "{}", default);

        Assert.Equal(before + 1, source.KeyLookups);
    }

    private static string Jwt(string keyId) =>
        B64(Encoding.UTF8.GetBytes($"{{\"alg\":\"ES256\",\"kid\":\"{keyId}\"}}"))
        + "."
        + B64("{}"u8.ToArray())
        + "."
        + B64(new byte[64]);

    private static string B64(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch.AddDays(20_000);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
