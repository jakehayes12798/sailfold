using System.Collections.Concurrent;
using Sailfold.Lens.Bills.Models;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Sailfold.Tests;

/// <summary>The console run of the Bills Lens shows bills and keeps their values out of the log.</summary>
public sealed class BillsConsoleTests
{
    /// <summary>Amounts, dates, addresses and messages go to the console; the log gets the source and outcome.</summary>
    [Fact]
    public void Bill_values_are_shown_and_not_logged()
    {
        var sink = new Sink();
        using var logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();
        var console = new StringWriter();

        Sailfold.Lens.Bills.Program.Report(
            [
                new BillReport
                {
                    Name = "Synthetic Power",
                    AmountDue = 4321.09m,
                    DueDate = new DateTime(2031, 7, 9),
                    PaymentUrl = "https://pay.example.test/synthetic",
                    Success = true,
                    Message = "synthetic-message",
                },
            ],
            console,
            logger
        );

        Assert.Contains("synthetic-message", console.ToString());
        Assert.Contains("https://pay.example.test/synthetic", console.ToString());
        var logged = sink.Events.Select(e => e.RenderMessage() + string.Join(' ', e.Properties.Values)).ToList();
        Assert.Contains("Synthetic Power", Assert.Single(logged));
        foreach (var value in new[] { "4321", "4,321", "2031", "pay.example", "synthetic-message" })
            Assert.DoesNotContain(value, logged[0]);
    }

    private sealed class Sink : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);
    }
}
