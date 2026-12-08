using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Display;

namespace Atlas.Auto.Tests.TestHelpers.Logging;

/// <summary>
/// Writes the log lines to the output of the test that is running now.
/// A line looks like <c>[HH:mm:ss] [INF] text</c>, the levels as Serilog writes them: VRB, DBG, INF, WRN, ERR, FTL.
/// </summary>
internal class NUnitSink : ILogEventSink
{
    // ":l": a text argument as it is, without quotes, so the templates need no ":l".
    // Not ":lj": "j" writes an enum, a Guid or a date as JSON, in quotes (CommandType='"Text"' in the EF Core lines).
    private const string Template = "[{Timestamp:HH:mm:ss}] [{Level:u3}] {Message:l}{NewLine}{Exception}";

    private readonly MessageTemplateTextFormatter formatter = new(Template);

    public void Emit(LogEvent logEvent)
    {
        // The formatter writes a line in parts: one Write, so the lines of two threads at once do not mix.
        var line = new StringWriter();
        formatter.Format(logEvent, line);
        TestContext.Out.Write(line.ToString());
    }
}
