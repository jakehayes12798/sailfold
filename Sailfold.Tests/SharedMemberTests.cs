using Sailfold.Core.Text;
using Sailfold.Core.Tools;
using Sailfold.Lens.Bills.Interfaces;
using Sailfold.Lens.Bills.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Sailfold.Tests;

/// <summary>Checks for the members that replaced copied code: one-use links, id and date parsing, and the Bills registration.</summary>
public sealed class SharedMemberTests
{
    private sealed record Link(string Owner, DateTimeOffset ExpiresAt);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();

    private PendingLinks<Link> Store() => new(_clock, l => l.ExpiresAt);

    private Link New(string owner = "a") => new(owner, _clock.Now.AddMinutes(10));

    /// <summary>A link is taken once, and an expired one is neither shown nor taken.</summary>
    [Fact]
    public void LinksAreOneUseAndExpire()
    {
        var store = Store();
        var link = New();
        Assert.True(store.TryAdd("s", link));
        Assert.Same(link, store.Peek("s"));
        Assert.Same(link, store.Take("s"));
        Assert.Null(store.Take("s"));
        Assert.Null(store.Peek(null));

        store.TryAdd("t", New());
        _clock.Now = _clock.Now.AddMinutes(10);
        Assert.Null(store.Peek("t"));
        Assert.Null(store.Attempt("t", 5, dropWhenExceeded: true));
        Assert.Null(store.Take("t"));
        Assert.False(store.Remove("t"));
    }

    /// <summary>Replacement and expiry free room before the cap is applied, and a full store adds nothing.</summary>
    [Fact]
    public void CapAppliesAfterReplacementAndExpiry()
    {
        var store = Store();
        Assert.True(store.TryAdd("1", New("a"), capacity: 1));
        Assert.False(store.TryAdd("2", New("b"), l => l.Owner == "b", capacity: 1));
        Assert.Null(store.Peek("2"));
        Assert.True(store.TryAdd("3", New("a"), l => l.Owner == "a", capacity: 1));
        Assert.Null(store.Peek("1"));
        _clock.Now = _clock.Now.AddMinutes(10);
        Assert.True(store.TryAdd("4", New("b"), capacity: 1));
    }

    /// <summary>Passing the attempt limit either refuses the reader or removes the link, as the store chooses.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AttemptLimitRefusesOrDrops(bool drop)
    {
        var store = Store();
        store.TryAdd("s", New());
        Assert.NotNull(store.Attempt("s", 2, drop));
        Assert.NotNull(store.Attempt("s", 2, drop));
        Assert.Null(store.Attempt("s", 2, drop));
        Assert.Equal(drop, store.Peek("s") is null);
    }

    /// <summary>Matching links are cancelled and the others stay.</summary>
    [Fact]
    public void RemoveWhereCancelsOnlyMatches()
    {
        var store = Store();
        store.TryAdd("1", New("a"));
        store.TryAdd("2", New("b"));
        store.RemoveWhere(l => l.Owner == "a");
        Assert.Null(store.Peek("1"));
        Assert.NotNull(store.Peek("2"));
    }

    /// <summary>A bad id throws exactly what the caller built.</summary>
    [Fact]
    public void ToolIdsThrowTheCallersException()
    {
        var id = Guid.NewGuid();
        var error = new ArgumentException("synthetic");
        Assert.Equal(id, ToolIds.Parse(id.ToString(), () => error));
        Assert.Same(error, Assert.Throws<ArgumentException>(() => ToolIds.Parse("nope", () => error)));
        Assert.Same(error, Assert.Throws<ArgumentException>(() => ToolIds.Parse(null, () => error)));
    }

    /// <summary>Only the exact yyyy-MM-dd form parses, without trimming.</summary>
    [Theory]
    [InlineData("2026-01-31", true)]
    [InlineData(" 2026-01-31", false)]
    [InlineData("2026-1-31", false)]
    [InlineData("01/31/2026", false)]
    [InlineData(null, false)]
    public void IsoDateIsStrict(string? text, bool parses) =>
        Assert.Equal(parses, IsoDate.TryParse(text, out _));

    /// <summary>One method registers the history, orchestrator and both sources for either mode.</summary>
    [Fact]
    public void AddBillsRegistersTheSharedServices()
    {
        var services = Sailfold.Lens.Bills.Program.AddBills(new ServiceCollection());
        Assert.Single(services, s => s.ServiceType == typeof(BillHistory));
        Assert.Single(services, s => s.ServiceType == typeof(BillsOrchestrator));
        Assert.Equal(2, services.Count(s => s.ServiceType == typeof(IBillSource)));
    }
}
