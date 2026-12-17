using System;
using Microsoft.Extensions.Logging;

namespace AlsoAsked.Tests.Conformance;

/// <summary>A logger whose logging entry point throws, as the conformance scenario's <c>seams.logger</c> says.</summary>
internal sealed class ThrowingLogger : ILogger
{
    public bool Called { get; private set; }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
    {
        Called = true;
        throw new InvalidOperationException("The conformance logger throws.");
    }

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter
    )
    {
        Called = true;
        throw new InvalidOperationException("The conformance logger throws.");
    }
}
