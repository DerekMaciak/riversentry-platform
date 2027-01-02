using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RiverSentry.Api.Issues;
using RiverSentry.Application.Interfaces;
using RiverSentry.Contracts.DTOs.V1;
using RiverSentry.Diagnostics;
using RiverSentry.Domain.Entities;
using RiverSentry.Domain.Enums;

namespace RiverSentry.Api.IntegrationTests;

/// <summary>Self-reported errors, the Issues list and what signed-in people send.</summary>
public sealed class IssueTests : IAsyncLifetime
{
    private const string Key = "test-report-key";

    private readonly SignedInHost _host = new(b =>
    {
        b.UseSetting("Diagnostics:ReportKey", Key);
        b.UseSetting(ErrorPump.SecondsSetting, "0");
    });

    private readonly AppUser _admin = Database.NewUser(admin: true);
    private readonly AppUser _one = Database.NewUser();
    private readonly AppUser _two = Database.NewUser();

    public Task InitializeAsync() => _host.SaveAsync(_admin, _one, _two);

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static ErrorItemDto Error(string operation = "POST api/v1/ingest", string message = "boom",
        string reference = "abc123abc123") =>
        new("web", "InvalidOperationException", message, "at RiverSentry.Web.X.Y() in X.cs:line 3", operation,
            "1.0", reference, 2, DateTime.UtcNow, DateTime.UtcNow);

    private async Task<HttpStatusCode> ReportAsync(ErrorItemDto error, string? key = Key)
    {
        var client = _host.Anonymous();
        if (key is not null) client.DefaultRequestHeaders.Add(ErrorReporting.KeyHeader, key);
        return (await client.PostAsJsonAsync("/api/v1/diagnostics/errors", new ErrorBatchDto([error]))).StatusCode;
    }

    private async Task<List<IssueDto>> IssuesAsync(string query = "") =>
        (await _host.As(_admin).GetFromJsonAsync<List<IssueDto>>("/api/v1/issues" + query))!;

    [Fact]
    public async Task Errors_need_the_report_key()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await ReportAsync(Error(), null));
        Assert.Equal(HttpStatusCode.Unauthorized, await ReportAsync(Error(), "wrong"));
        Assert.Empty(await IssuesAsync());
    }

    [Fact]
    public async Task Errors_group_into_issues_reopen_after_a_fix_and_tell_administrators()
    {
        Assert.Equal(HttpStatusCode.NoContent, await ReportAsync(Error()));
        Assert.Equal(HttpStatusCode.NoContent, await ReportAsync(Error(message: "mail to jane@example.org",
            reference: "def456def456")));

        var issue = Assert.Single(await IssuesAsync());
        Assert.Equal((IssueSeverity.Critical, IssueStatus.New, 4L), (issue.Severity, issue.Status, issue.Count));
        Assert.Single(await IssuesAsync("?reference=def456def456"));
        Assert.Empty(await IssuesAsync("?reference=000000000000"));

        var admin = _host.As(_admin);
        var notices = await admin.GetFromJsonAsync<List<AdminNoticeDto>>("/api/v1/admin-notices");
        Assert.Equal((IssueStore.NewNotice, issue.Id), (Assert.Single(notices!).Kind, notices![0].TowerId));

        await admin.PutAsJsonAsync($"/api/v1/issues/{issue.Id}", new IssueChangeRequest(IssueStatus.Fixed, null));
        await admin.PostAsJsonAsync($"/api/v1/issues/{issue.Id}/notes", new IssueNoteRequest("fixed by jane@example.org"));
        Assert.Empty(await IssuesAsync());
        await ReportAsync(Error());

        var detail = await admin.GetFromJsonAsync<IssueDetailDto>($"/api/v1/issues/{issue.Id}");
        Assert.Equal(IssueStatus.New, detail!.Issue.Status);
        Assert.Equal([IssueEntry.Reopened, IssueEntry.Note, IssueEntry.StatusChanged, IssueEntry.Created],
            detail.History.Select(h => h.Kind));
        Assert.Equal(2, (await admin.GetFromJsonAsync<List<AdminNoticeDto>>("/api/v1/admin-notices"))!.Count);

        var bundle = await admin.GetFromJsonAsync<IssueBundleDto>($"/api/v1/issues/{issue.Id}/bundle");
        Assert.Contains("POST api/v1/ingest", bundle!.Text);
        Assert.DoesNotContain("jane@", bundle.Text);
    }

    [Fact]
    public async Task Only_administrators_see_issues_and_all_reports()
    {
        await ReportAsync(Error());
        var id = (await IssuesAsync())[0].Id;
        var user = _host.As(_one);

        foreach (var route in new[] { "/api/v1/issues", $"/api/v1/issues/{id}", $"/api/v1/issues/{id}/bundle", "/api/v1/reports" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync(route)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await _host.Anonymous().GetAsync(route)).StatusCode);
        }

        var change = new IssueChangeRequest(IssueStatus.Fixed, null);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PutAsJsonAsync($"/api/v1/issues/{id}", change)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await user.PostAsJsonAsync($"/api/v1/issues/{id}/notes", new IssueNoteRequest("x"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _host.Anonymous().PostAsJsonAsync("/api/v1/reports",
            new NewReportRequest(ReportKind.Problem, "hello", null, null))).StatusCode);
    }

    [Fact]
    public async Task People_see_only_their_own_reports_and_the_reply()
    {
        var sent = await _host.As(_one).PostAsJsonAsync("/api/v1/reports", new NewReportRequest(
            ReportKind.Problem, "<script>alert(1)</script> call 555-0134", "/towers?secret=1", "ABC123abc123"));
        var mine = await sent.Content.ReadFromJsonAsync<MyReportDto>();
        Assert.Equal((ReportStatus.Received, "/towers", "abc123abc123"), (mine!.Status, mine.Page, mine.Reference));

        Assert.Empty((await _host.As(_two).GetFromJsonAsync<List<MyReportDto>>("/api/v1/reports/mine"))!);
        var reply = new ReportChangeRequest(ReportStatus.Planned, "We will.");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await _host.As(_two).PutAsJsonAsync($"/api/v1/reports/{mine.Id}", reply)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _host.As(_two).GetAsync($"/api/v1/reports/{mine.Id}/bundle")).StatusCode);

        var admin = _host.As(_admin);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/v1/reports/{mine.Id}", reply)).StatusCode);
        var seen = Assert.Single((await _host.As(_one).GetFromJsonAsync<List<MyReportDto>>("/api/v1/reports/mine"))!);
        Assert.Equal((ReportStatus.Planned, "We will."), (seen.Status, seen.Reply));
        Assert.StartsWith("<script>", seen.Text); // stored as written; screens encode it

        var bundle = await admin.GetFromJsonAsync<IssueBundleDto>($"/api/v1/reports/{mine.Id}/bundle");
        Assert.DoesNotContain("555-0134", bundle!.Text);
        var audit = await _host.DbAsync(db => db.AuditEntries.Where(a => a.EntityType == nameof(UserReport)).ToListAsync());
        Assert.NotEmpty(audit);
        Assert.DoesNotContain(audit, a => (a.NewValues + a.OldValues).Contains("555-0134"));
    }

    [Fact]
    public async Task Reports_are_limited_in_size_and_number()
    {
        var user = _host.As(_one);
        Task<HttpResponseMessage> Send(string text) =>
            user.PostAsJsonAsync("/api/v1/reports", new NewReportRequest(ReportKind.Suggestion, text, null, null));

        Assert.Equal(HttpStatusCode.BadRequest, (await Send(new string('x', ReportLimits.Text + 1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send("  ")).StatusCode);
        for (var i = 0; i < ReportLimits.PerHour; i++) Assert.Equal(HttpStatusCode.OK, (await Send("more maps")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Send("more maps")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _host.As(_two).PostAsJsonAsync("/api/v1/reports",
            new NewReportRequest(ReportKind.Suggestion, "mine", null, null))).StatusCode);
    }

    private sealed class BrokenAccess : IAccessQuery
    {
        public Task<EffectiveAccess> GetAsync(Guid userId, CancellationToken ct = default) =>
            throw new InvalidOperationException("no rows for 'jane@example.org'");
    }

    [Fact]
    public async Task An_unhandled_error_is_answered_with_a_reference_and_becomes_an_issue()
    {
        await using var broken = _host.Factory.WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddScoped<IAccessQuery, BrokenAccess>()));
        var client = broken.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-User", _admin.ExternalId);

        var response = await client.GetAsync("/api/v1/issues");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var reference = Assert.Single(response.Headers.GetValues(ErrorReference.Header));
        Assert.DoesNotContain("jane", await response.Content.ReadAsStringAsync());
        await broken.Services.GetRequiredService<ErrorPump>().FlushAsync();
        var issue = Assert.Single(await IssuesAsync("?reference=" + reference));
        Assert.Equal("GET api/v1/issues", issue.Operation);
        Assert.DoesNotContain("jane", issue.Message);
    }
}
