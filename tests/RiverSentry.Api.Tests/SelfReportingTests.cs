using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenTelemetry;
using OpenTelemetry.Logs;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Diagnostics;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Api.Tests;

public sealed class SelfReportingTests
{
    [Theory]
    [InlineData("Could not mail camp.owner@example.org", "camp.owner@example.org")]
    [InlineData("Header Authorization: Bearer abc.def-123 refused", "abc.def-123")]
    [InlineData("token eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.sig_part", "eyJzdWIiOiIxIn0")]
    [InlineData("Server=db;User Id=admin;Password=Hunter2!;", "Hunter2")]
    [InlineData("AccountKey=bXlrZXk=;x", "bXlrZXk")]
    [InlineData("pairing code: 482913 rejected", "482913")]
    [InlineData("GET https://x.test/auth?code=SplxlOBeZQQYbYS6WxSbIA&state=1", "SplxlOBeZQQYbYS6WxSbIA")]
    [InlineData("Cannot insert duplicate key. The duplicate key value is (Jane Roe, 5550100).", "Jane Roe")]
    [InlineData("No user named 'Jane Roe' exists", "Jane Roe")]
    [InlineData("Call (830) 555-0134 now", "555-0134")]
    [InlineData("from 203.0.113.9", "203.0.113.9")]
    [InlineData("at 30.123456, -99.654321", "30.123456")]
    [InlineData("key 3f9a8c1d2e4b5a6978c0d1e2f3a4b5c6 failed", "3f9a8c1d2e4b5a6978c0d1e2f3a4b5c6")]
    public void Secrets_and_personal_data_are_removed(string text, string secret)
    {
        Assert.DoesNotContain(secret, Scrubber.Text(text));
    }

    [Fact]
    public void Ordinary_error_text_and_code_names_are_kept()
    {
        const string text = "InvalidOperationException in RiverSentry.Api.Controllers.V1.TowersController: can't read status 503";
        Assert.Equal(text, Scrubber.Text(text));
        var stack = Scrubber.Stack(@"   at RiverSentry.Api.Program.Main() in C:\Users\someone\repo\Program.cs:line 12");
        Assert.Equal("   at RiverSentry.Api.Program.Main() in Program.cs:line 12", stack);
        Assert.Equal("/a/b", Scrubber.Path("/a/b?email=x@y.org#frag"));
    }

    [Theory]
    [InlineData("SqlException", "GET api/v1/areas", "A network-related error", IssueSeverity.Critical)]
    [InlineData("InvalidOperationException", "POST api/v1/ingest", "boom", IssueSeverity.Critical)]
    [InlineData("Error", "RiverSentry.Api.Notifications.NotificationWorker", "boom", IssueSeverity.Critical)]
    [InlineData("HttpRequestException", "RiverSentry.Web.Services.PlatformApi", "The service could not be reached.", IssueSeverity.Critical)]
    [InlineData("InvalidOperationException", "POST api/v1/remote/commands", "boom", IssueSeverity.High)]
    [InlineData("Error", "RiverSentry.Web.Services.Auth.TokenStore", "Sign-in failed", IssueSeverity.High)]
    [InlineData("InvalidOperationException", "GET api/v1/areas", "boom", IssueSeverity.Normal)]
    public void Severity_follows_what_failed(string type, string operation, string message, IssueSeverity severity) =>
        Assert.Equal(severity, Classifier.Severity(type, operation, message, null));

    [Fact]
    public void The_same_fault_has_one_fingerprint_whatever_the_line_or_numbers()
    {
        string Print(string stack, string message = "boom 1") => Classifier.Fingerprint("api", "X", "GET a", message, stack);
        Assert.Equal(Print("at RiverSentry.A.B() in B.cs:line 1"), Print("at RiverSentry.A.B() in B.cs:line 9", "other"));
        Assert.NotEqual(Print("at RiverSentry.A.B()"), Print("at RiverSentry.A.C()"));
        Assert.Equal(Print("", "row 12 failed"), Print("", "row 99 failed"));
    }

    private sealed class Sink : IErrorSink
    {
        public bool Down { get; set; }
        public List<ErrorItemDto> Sent { get; } = [];

        public Task SendAsync(IReadOnlyList<ErrorItemDto> errors, CancellationToken ct)
        {
            if (Down) throw new InvalidOperationException("down");
            Sent.AddRange(errors);
            return Task.CompletedTask;
        }
    }

    private static (ErrorQueue, Sink, ErrorPump, ILogger) Capture()
    {
        var queue = new ErrorQueue("test");
        var sink = new Sink();
        var pump = new ErrorPump(queue, sink, new ConfigurationBuilder().Build(), NullLogger<ErrorPump>.Instance);
        var logger = new ErrorCaptureProvider(queue, new HttpContextAccessor()).CreateLogger("RiverSentry.Test");
        return (queue, sink, pump, logger);
    }

    [Fact]
    public async Task Errors_are_grouped_scrubbed_and_kept_while_the_sink_is_down()
    {
        var (_, sink, pump, logger) = Capture();
        for (var i = 0; i < 3; i++) logger.LogError("No mail to {Email}", "jane@example.org");
        logger.LogWarning("not an error");
        sink.Down = true;
        await pump.FlushAsync();
        Assert.Empty(sink.Sent);

        sink.Down = false;
        await pump.FlushAsync();
        var sent = Assert.Single(sink.Sent);
        Assert.Equal(3, sent.Count);
        Assert.DoesNotContain("jane", sent.Message);
    }

    [Fact]
    public void Logging_never_blocks_or_throws_when_nothing_takes_the_errors()
    {
        var (_, _, _, logger) = Capture();
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 20_000; i++) logger.LogError("failed {Number}", i);
        logger.Log<object>(LogLevel.Error, default, new object(), null, (_, _) => throw new InvalidOperationException());
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), watch.Elapsed.ToString());
    }

    [Fact]
    public void An_exception_logged_twice_is_counted_once_and_its_message_scrubbed()
    {
        var (queue, sink, pump, logger) = Capture();
        var error = new InvalidOperationException("no account for 'Jane Roe'");
        logger.LogError(error, "failed");
        logger.LogError(error, "failed again");
        pump.FlushAsync().GetAwaiter().GetResult();
        var sent = Assert.Single(sink.Sent);
        Assert.Equal(1, sent.Count);
        Assert.DoesNotContain("Jane", sent.Message);
        Assert.Equal("test", queue.App);
    }

    private sealed class Keep : BaseProcessor<LogRecord>
    {
        public List<(string? Body, Exception? Exception, string Values)> Records { get; } = [];

        public override void OnEnd(LogRecord data) => Records.Add((data.FormattedMessage + data.Body, data.Exception,
            string.Join(';', data.Attributes?.Select(a => $"{a.Key}={a.Value}") ?? [])));
    }

    [Fact]
    public void Log_records_are_scrubbed_before_they_are_exported()
    {
        var keep = new Keep();
        using var factory = LoggerFactory.Create(b => b.AddOpenTelemetry(o =>
        {
            o.IncludeFormattedMessage = true;
            o.ParseStateValues = true;
            o.AddProcessor(new ScrubbingLogProcessor());
            o.AddProcessor(keep);
        }));
        factory.CreateLogger("x").LogError(new InvalidOperationException("bad password=Hunter2"),
            "Sign-in of {Email} with {Password} and {Note} from {ChatText}",
            "jane@example.org", "Hunter2", "call 555-0134", "help me at the house");

        var record = Assert.Single(keep.Records);
        var all = record.Body + record.Values;
        foreach (var secret in new[] { "jane@", "Hunter2", "555-0134", "help me" }) Assert.DoesNotContain(secret, all);
        Assert.Null(record.Exception);
        Assert.Contains("InvalidOperationException", all);
    }

    [Fact]
    public void Request_and_dependency_records_lose_queries_statements_and_identities()
    {
        using var activity = new Activity("GET /a").Start();
        activity.SetTag("url.query", "email=jane@example.org");
        activity.SetTag("url.full", "https://x.test/a?sig=secret");
        activity.SetTag("url.path", "/api/v1/users/3f9a8c1d-2e4b-5a69-78c0-d1e2f3a4b5c6");
        activity.SetTag("db.query.text", "SELECT * FROM Users WHERE Email = 'jane@example.org'");
        activity.SetTag("enduser.id", "someone");
        activity.SetTag("http.request.body", "anything");
        activity.SetStatus(ActivityStatusCode.Error, "no user jane@example.org");

        new ScrubbingActivityProcessor().OnEnd(activity);

        var all = string.Join(';', activity.TagObjects.Select(t => $"{t.Key}={t.Value}")) + activity.StatusDescription;
        foreach (var secret in new[] { "jane@", "secret", "3f9a8c1d", "someone", "anything", "SELECT" })
            Assert.DoesNotContain(secret, all);
    }

    [Fact]
    public async Task With_a_connection_string_the_scrubbers_run_before_export_and_an_unreachable_service_blocks_nothing()
    {
        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder();
        builder.Configuration[TelemetrySetup.ConnectionSetting] =
            "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=http://127.0.0.1:9/";
        builder.AddRiverSentryTelemetry("test");
        var keep = new Keep();
        builder.Services.AddOpenTelemetry().WithLogging(l => l.AddProcessor(keep));
        await using var app = builder.Build();

        var watch = Stopwatch.StartNew();
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("x");
        logger.LogInformation("not exported");
        logger.LogError("No mail to {Email}", "jane@example.org");

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
        var record = Assert.Single(keep.Records);
        Assert.DoesNotContain("jane", record.Body + record.Values);
    }
}
