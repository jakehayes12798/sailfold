namespace Sailfold.Tests;

/// <summary>A clock that reports the instant in <see cref="Now">Now</see>, which a test may move.</summary>
/// <param name="now">The instant the clock starts at.</param>
internal sealed class TestClock(DateTimeOffset now) : TimeProvider
{
    /// <summary>The instant the clock reports.</summary>
    public DateTimeOffset Now { get; set; } = now;

    /// <inheritdoc/>
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>A clock that keeps running with the real time, set ahead by as much as a test chooses.</summary>
internal sealed class OffsetClock : TimeProvider
{
    /// <summary>How far ahead of the real time the clock is.</summary>
    public TimeSpan Ahead { get; set; }

    /// <summary>Moves the clock further ahead.</summary>
    /// <param name="by">How much further.</param>
    public void Advance(TimeSpan by) => Ahead += by;

    /// <inheritdoc/>
    public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + Ahead;
}
