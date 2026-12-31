using ModelContextProtocol;
using Serilog;

namespace Sailfold.Core.Tools;

/// <summary>
/// A failure whose message was written for the person or assistant who made the call: it says what failed, why, and what to do
/// next, and holds no secret or personal data. The MCP library replaces the message of any other exception with a generic
/// "An error occurred invoking" text, so <see cref="ToolErrors">ToolErrors</see> turns this type into an error the caller can read.
/// </summary>
/// <param name="message">What failed, the specific cause, and the next step.</param>
/// <param name="inner">The underlying exception, kept for the log and never shown to the caller.</param>
public class ToolException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Marks an exception type whose message is always written for the caller, so <see cref="ToolErrors">ToolErrors</see> shows it as it
/// is. Implement it only on exceptions whose every message says what failed and what to do next and holds no secret or personal data.
/// </summary>
public interface ICallerFacingException;

/// <summary>Makes tool failures readable to the caller without exposing server internals.</summary>
public static class ToolErrors
{
    /// <summary>
    /// Runs a tool body and converts its failures into <see cref="McpException">McpException</see>, the only exception type whose message the MCP library
    /// returns to the caller. A <see cref="ToolException">ToolException</see> or <see cref="ICallerFacingException">ICallerFacingException</see>
    /// keeps its own message, and so does an <see cref="ArgumentException">ArgumentException</see> or
    /// <see cref="UnauthorizedAccessException">UnauthorizedAccessException</see> thrown by Sailfold code, because those are written for the
    /// caller. A write the database refused under an integrity rule is reported as <see cref="IntegrityRules">IntegrityRules</see>
    /// describes it. Any other exception, including those two types when the .NET runtime or a library throws them (whose messages are not written for
    /// a caller), is logged in full and reported with its type and a reference, so the caller knows it was a server fault and the operator can
    /// find the detail in the server log.
    /// </summary>
    /// <typeparam name="T">The tool's result type.</typeparam>
    /// <param name="tool">The tool name, used in the message and the log.</param>
    /// <param name="body">The tool's work.</param>
    /// <returns>The result of <paramref name="body">body</paramref>.</returns>
    /// <exception cref="McpException">The call failed; the message names the cause and the next step.</exception>
    public static async Task<T> RunAsync<T>(string tool, Func<Task<T>> body)
    {
        try
        {
            return await body();
        }
        catch (McpException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (IsCallerFacing(ex))
        {
            throw new McpException(ex.Message, ex);
        }
        catch (Exception ex) when (IntegrityRules.Describe(ex) is { } clash)
        {
            throw new McpException(clash, ex);
        }
        catch (Exception ex)
        {
            throw new McpException(CallerText(tool, ex), ex);
        }
    }

    /// <summary>
    /// Whether an exception's message was written for the caller, so it may be returned or saved where a caller reads it.
    /// </summary>
    /// <param name="ex">The failure.</param>
    /// <returns>
    /// True for a <see cref="ToolException">ToolException</see> or <see cref="ICallerFacingException">ICallerFacingException</see>,
    /// and for an <see cref="ArgumentException">ArgumentException</see> or <see cref="UnauthorizedAccessException">UnauthorizedAccessException</see>
    /// that Sailfold code threw.
    /// </returns>
    public static bool IsCallerFacing(Exception ex) =>
        ex is ToolException or ICallerFacingException
        || ex is ArgumentException or UnauthorizedAccessException && IsThrownBySailfold(ex);

    /// <summary>Whether Sailfold code threw the exception, rather than the .NET runtime or a library.</summary>
    /// <param name="ex">The failure.</param>
    /// <returns>True when the throwing method is in a Sailfold assembly.</returns>
    public static bool IsThrownBySailfold(Exception ex) =>
        ex.TargetSite?.Module.Assembly.GetName().Name?.StartsWith("Sailfold.", StringComparison.Ordinal) == true;

    /// <summary>
    /// The text of a failure that may be returned to a caller or saved where one reads it. A message written for the caller is kept;
    /// any other failure is logged in full and described by its type and a log reference.
    /// </summary>
    /// <param name="operation">What was being done, used in the text and the log; it must hold no secret, path or personal data.</param>
    /// <param name="ex">The failure.</param>
    /// <param name="nextStep">
    /// A complete sentence naming the step that finishes this operation, so the text gives one next step rather than a general
    /// "try again" followed by a second one. Omit it to advise trying again.
    /// </param>
    /// <returns>The caller's text.</returns>
    public static string CallerText(string operation, Exception ex, string? nextStep = null)
    {
        if (IsCallerFacing(ex))
            return nextStep is null ? ex.Message : $"{ex.Message} {nextStep}";
        var text = LoggedText($"{operation} failed because of an unexpected server error ({ex.GetType().Name}).", operation, ex);
        return nextStep is null
            ? text + " Next step: try again; if it keeps failing, give the household administrator this reference and the time of the call."
            : $"{text} Next step: {nextStep} If it keeps failing, give the household administrator this reference and the time of the call.";
    }

    /// <summary>
    /// Logs a failure in full under a new reference and returns a caller-safe description that names that reference.
    /// </summary>
    /// <param name="problem">What the caller is told; a complete sentence holding nothing from the exception's message.</param>
    /// <param name="operation">What was being done, used in the log; it must hold no secret, path or personal data.</param>
    /// <param name="ex">The failure.</param>
    /// <returns>The problem followed by where to find the detail.</returns>
    public static string LoggedText(string problem, string operation, Exception ex)
    {
        var reference = Guid.NewGuid().ToString("N")[..8];
        Log.Error(ex, "{Operation} failed (reference {Reference})", operation, reference);
        return $"{problem} The full detail is in the server log under reference {reference}.";
    }
}
