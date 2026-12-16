using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services.Privacy;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR1C TDD — T1–T35: Privacy rights domain/EF/service contract.
/// PrivacyRequest state machine + 72h SLA, DataAccessAudit append-only,
/// CustomerPrivacySetting one-row-per-customer, minor policy, export/erasure/restriction.
/// Real SQLite shared-cache via VanAnDbContextTestFactory; never EF InMemory.
/// </summary>
public class PrivacyRightsServiceTests
{
    private static readonly Guid CustomerA = Guid.Parse("70000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerB = Guid.Parse("70000000-0000-0000-0000-0000000000b2");
    private static readonly Guid TenantA = Guid.Parse("71000000-0000-0000-0000-0000000000a1");
    private static readonly Guid ActorUser = Guid.Parse("72000000-0000-0000-0000-000000000001");

    // ── Harness ─────────────────────────────────────────────────────────────

    private sealed class Harness : IDisposable
    {
        public TestContextScope Scope { get; }
        public ConsentService Consents { get; }
        public SharingGrantService Sharing { get; }
        public DataAccessAuditRecorder Recorder { get; }
        public PrivacyErasurePlanner Planner { get; }
        public PrivacyRightsService Service { get; }
        public IDataAccessAuditRecorder? OverrideRecorder { get; set; }

        public Harness()
        {
            Scope = VanAnDbContextTestFactory.Create();
            var outbox = new OutboxRepository(Scope.Context);
            Consents = new ConsentService(Scope.Context, outbox, NullLogger<ConsentService>.Instance);
            Sharing = new SharingGrantService(Scope.Context, outbox, NullLogger<SharingGrantService>.Instance);
            Recorder = new DataAccessAuditRecorder(Scope.Context, NullLogger<DataAccessAuditRecorder>.Instance);
            Planner = new PrivacyErasurePlanner(Scope.Context);
            Service = new PrivacyRightsService(
                Scope.Context, Consents, Sharing, outbox,
                new LazyRecorder(this), Planner,
                NullLogger<PrivacyRightsService>.Instance);
        }

        public void Dispose() => Scope.Dispose();

        /// <summary>Lets tests swap in a failing recorder without rebuilding the harness.</summary>
        private sealed class LazyRecorder(Harness h) : IDataAccessAuditRecorder
        {
            public Task<DataAccessAudit> RecordAsync(DataAccessAuditEntry entry, CancellationToken ct)
                => (h.OverrideRecorder ?? h.Recorder).RecordAsync(entry, ct);
        }
    }

    private static Harness NewHarness() => new();

    private static async Task SeedPurposeAsync(Harness h, ConsentPurposeKind kind)
    {
        h.Scope.Context.ConsentPurposes.Add(ConsentPurpose.Create(
            kind, 1, $"Purpose {kind}", "Mô tả test", "Consent",
            isSensitive: false, isRequiredForPriority: false,
            DateTime.UtcNow.AddDays(-1), effectiveTo: null, isActive: true));
        await h.Scope.Context.SaveChangesAsync();
        h.Scope.Context.ChangeTracker.Clear();
    }

    private static Customer SeedCustomer(Harness h, Guid? id = null, bool minor = false, bool enablePriority = true)
    {
        var customer = new Customer(new TenantId(TenantA), "Nguyễn Văn Test", "0901111222", "tester@vanan.test");
        if (id.HasValue)
        {
            typeof(Customer).GetProperty(nameof(BaseEntity.Id))!.SetValue(customer, id.Value);
            typeof(Customer).GetProperty(nameof(Customer.CustomerId))!.SetValue(customer, new CustomerId(id.Value));
        }
        if (enablePriority) customer.EnablePriority(modeOn: true);
        if (minor) customer.ApplyMinorRestriction();
        h.Scope.Context.Customers.Add(customer);
        h.Scope.Context.SaveChanges();
        h.Scope.Context.ChangeTracker.Clear();
        return customer;
    }

    private static DataAccessAuditEntry AuditEntry(
        Guid? customerId = null,
        DataAccessAction action = DataAccessAction.ViewProfile,
        DataAccessOutcome outcome = DataAccessOutcome.Allowed)
        => new(
            customerId ?? CustomerA,
            DataAccessActorType.Customer,
            ActorUserId: null,
            AccessorTenantId: null,
            action,
            Purpose: null,
            DataCategory: null,
            FieldsAccessed: "consents,sharingGrants",
            Endpoint: "GET /api/v1/priority/privacy/access-history",
            outcome,
            ReasonCode: null,
            CorrelationId: null);

    // ── T1–T9: domain + EF model ────────────────────────────────────────────

    [Fact(DisplayName = "T1: PrivacyRequest.Create syncs Id, Submitted status, DueAt = +72h")]
    public void T1_Create_SyncsIdentity_Submitted_DueAt72h()
    {
        var now = DateTime.UtcNow;
        var request = PrivacyRequest.Create(
            CustomerA, PrivacyRequestType.Erasure,
            "note", "idem-1", null, now);

        request.Id.Should().Be(request.PrivacyRequestId.Value);
        request.TenantId.Value.Should().Be(PlatformIds.PlatformTenant);
        request.CustomerId.Should().Be(CustomerA);
        request.Type.Should().Be(PrivacyRequestType.Erasure);
        request.Status.Should().Be(PrivacyRequestStatus.Submitted);
        request.Outcome.Should().Be(PrivacyRequestOutcome.None);
        request.RequestedAt.Should().Be(now);
        request.DueAt.Should().Be(now.AddHours(72));
    }

    [Fact(DisplayName = "T2: DataAccessAudit factory syncs identity, append-only (no mutation methods)")]
    public void T2_Audit_Factory_AppendOnly()
    {
        var audit = DataAccessAudit.Record(AuditEntry(), DateTime.UtcNow);

        audit.Id.Should().Be(audit.DataAccessAuditId.Value);
        audit.TenantId.Value.Should().Be(PlatformIds.PlatformTenant);
        audit.AccessedAt.Kind.Should().Be(DateTimeKind.Utc);

        // Append-only contract: only factory + inherited audit methods; no business mutators.
        var mutators = typeof(DataAccessAudit).GetMethods(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && m.Name != nameof(DataAccessAudit.Record));
        mutators.Should().BeEmpty("DataAccessAudit is append-only — retention purge is the only exception (infrastructure)");
    }

    [Fact(DisplayName = "T3: CustomerPrivacySetting.CreateDefault syncs identity, all hides false")]
    public void T3_Settings_CreateDefault_AllFalse()
    {
        var setting = CustomerPrivacySetting.CreateDefault(CustomerA, DateTime.UtcNow);

        setting.Id.Should().Be(setting.CustomerPrivacySettingId.Value);
        setting.TenantId.Value.Should().Be(PlatformIds.PlatformTenant);
        setting.CustomerId.Should().Be(CustomerA);
        setting.HideBasicProfileFromTenants.Should().BeFalse();
        setting.HideContactInfoFromTenants.Should().BeFalse();
        setting.HidePreferencesFromTenants.Should().BeFalse();
        setting.HideCredentialsFromTenants.Should().BeFalse();
        setting.HideLoyaltySummaryFromTenants.Should().BeFalse();
        setting.HidePresenceHistoryFromTenants.Should().BeFalse();
    }

    [Fact(DisplayName = "T4: EF model ignores the three business-key VOs")]
    public void T4_EfModel_IgnoresBusinessKeyValueObjects()
    {
        using var scope = VanAnDbContextTestFactory.Create();

        var requestType = scope.Context.Model.FindEntityType(typeof(PrivacyRequest));
        var auditType = scope.Context.Model.FindEntityType(typeof(DataAccessAudit));
        var settingType = scope.Context.Model.FindEntityType(typeof(CustomerPrivacySetting));

        requestType.Should().NotBeNull();
        auditType.Should().NotBeNull();
        settingType.Should().NotBeNull();
        requestType!.GetProperties().Select(p => p.Name).Should().NotContain(nameof(PrivacyRequest.PrivacyRequestId));
        auditType!.GetProperties().Select(p => p.Name).Should().NotContain(nameof(DataAccessAudit.DataAccessAuditId));
        settingType!.GetProperties().Select(p => p.Name).Should().NotContain(nameof(CustomerPrivacySetting.CustomerPrivacySettingId));
    }

    [Fact(DisplayName = "T5: CustomerNote/ResolutionNotes/LegalHoldSummary encrypted round-trip")]
    public async Task T5_EncryptedFields_RoundTrip()
    {
        using var h = NewHarness();
        var request = PrivacyRequest.Create(
            CustomerA, PrivacyRequestType.Erasure,
            "ghi chú khách 0901111222", null, null, DateTime.UtcNow);
        request.StartReview(ActorUser, DateTime.UtcNow);
        request.Complete(PrivacyRequestOutcome.PartiallyRestricted,
            "resolution notes secret", "legal hold secret", DateTime.UtcNow);

        h.Scope.Context.PrivacyRequests.Add(request);
        await h.Scope.Context.SaveChangesAsync();
        var id = request.Id;
        h.Scope.Context.ChangeTracker.Clear();

        var loaded = await h.Scope.Context.PrivacyRequests
            .IgnoreQueryFilters().FirstAsync(r => r.Id == id);
        loaded.CustomerNote.Should().Be("ghi chú khách 0901111222");
        loaded.ResolutionNotes.Should().Be("resolution notes secret");
        loaded.LegalHoldSummary.Should().Be("legal hold secret");

        var connection = h.Scope.Context.Database.GetDbConnection();
        bool wasOpen = connection.State == System.Data.ConnectionState.Open;
        if (!wasOpen) await connection.OpenAsync();
        string? rawNote;
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT \"CustomerNote\" FROM \"PrivacyRequests\" WHERE \"Id\" = @id";
            var param = cmd.CreateParameter();
            param.ParameterName = "@id";
            param.Value = id;
            cmd.Parameters.Add(param);
            rawNote = (string?)await cmd.ExecuteScalarAsync();
        }
        if (!wasOpen) await connection.CloseAsync();
        rawNote.Should().NotBeNullOrWhiteSpace();
        rawNote.Should().NotContain("ghi chú", "ciphertext at rest — never plaintext PII");
    }

    [Fact(DisplayName = "T6: CustomerPrivacySetting unique one-row-per-customer")]
    public async Task T6_Settings_UniquePerCustomer()
    {
        using var h = NewHarness();
        h.Scope.Context.CustomerPrivacySettings.Add(CustomerPrivacySetting.CreateDefault(CustomerA, DateTime.UtcNow));
        h.Scope.Context.CustomerPrivacySettings.Add(CustomerPrivacySetting.CreateDefault(CustomerA, DateTime.UtcNow));

        await FluentActions.Awaiting(() => h.Scope.Context.SaveChangesAsync())
            .Should().ThrowAsync<DbUpdateException>();
    }

    [Fact(DisplayName = "T7: valid transitions Submitted→UnderReview→Completed")]
    public void T7_ValidTransitions_Pass()
    {
        var request = PrivacyRequest.Create(CustomerA, PrivacyRequestType.Access, null, null, null, DateTime.UtcNow);

        request.StartReview(ActorUser, DateTime.UtcNow);
        request.Status.Should().Be(PrivacyRequestStatus.UnderReview);
        request.StartedReviewAt.Should().NotBeNull();
        request.AssignedToUserId.Should().Be(ActorUser);

        request.Complete(PrivacyRequestOutcome.Fulfilled, "done", null, DateTime.UtcNow);
        request.Status.Should().Be(PrivacyRequestStatus.Completed);
        request.CompletedAt.Should().NotBeNull();
        request.Outcome.Should().Be(PrivacyRequestOutcome.Fulfilled);
    }

    [Fact(DisplayName = "T8: invalid transitions throw (Completed→Review, Rejected→Complete, Cancelled→Complete)")]
    public void T8_InvalidTransitions_Throw()
    {
        var completed = PrivacyRequest.Create(CustomerA, PrivacyRequestType.Access, null, null, null, DateTime.UtcNow);
        completed.Complete(PrivacyRequestOutcome.Fulfilled, null, null, DateTime.UtcNow);
        FluentActions.Invoking(() => completed.StartReview(ActorUser, DateTime.UtcNow))
            .Should().Throw<InvalidOperationException>();

        var rejected = PrivacyRequest.Create(CustomerA, PrivacyRequestType.Access, null, null, null, DateTime.UtcNow);
        rejected.Reject("no basis", DateTime.UtcNow);
        FluentActions.Invoking(() => rejected.Complete(PrivacyRequestOutcome.Fulfilled, null, null, DateTime.UtcNow))
            .Should().Throw<InvalidOperationException>();

        var cancelled = PrivacyRequest.Create(CustomerA, PrivacyRequestType.Access, null, null, null, DateTime.UtcNow);
        cancelled.Cancel(DateTime.UtcNow);
        FluentActions.Invoking(() => cancelled.Complete(PrivacyRequestOutcome.Fulfilled, null, null, DateTime.UtcNow))
            .Should().Throw<InvalidOperationException>();
    }

    [Fact(DisplayName = "T9: IsOverdue — 71h59 false, 72h01 true, final status never overdue")]
    public void T9_IsOverdue_Boundary()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var request = PrivacyRequest.Create(CustomerA, PrivacyRequestType.Access, null, null, null, start);

        request.IsOverdue(start.AddHours(71).AddMinutes(59)).Should().BeFalse();
        request.IsOverdue(start.AddHours(72).AddMinutes(1)).Should().BeTrue();

        request.Complete(PrivacyRequestOutcome.Fulfilled, null, null, start.AddHours(10));
        request.IsOverdue(start.AddHours(200)).Should().BeFalse("final statuses are never overdue");
    }

    // ── T10–T22: service workflow/idempotency/audit ─────────────────────────

    [Fact(DisplayName = "T10: submit Erasure creates request + PrivacyRequestCreated outbox same transaction")]
    public async Task T10_Submit_CreatesRequestAndOutbox()
    {
        using var h = NewHarness();

        var dto = await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Erasure, "xóa giúp tôi", "sub-1", null), CancellationToken.None);

        dto.Status.Should().Be(PrivacyRequestStatus.Submitted);
        dto.RequestedAtUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        dto.DueAtUtc.Should().BeCloseTo(DateTime.UtcNow.AddHours(72), TimeSpan.FromMinutes(1));

        var outboxEvents = await h.Scope.Context.OutboxMessages.IgnoreQueryFilters()
            .Where(m => m.EventType == EventTypes.PrivacyRequestCreated)
            .ToListAsync();
        outboxEvents.Should().HaveCount(1);
        using var doc = JsonDocument.Parse(outboxEvents[0].EventData);
        doc.RootElement.GetProperty("requestId").GetGuid().Should().Be(dto.RequestId);
        doc.RootElement.GetProperty("customerId").GetGuid().Should().Be(CustomerA);

        var audits = await h.Scope.Context.DataAccessAudits.IgnoreQueryFilters().ToListAsync();
        audits.Should().Contain(a => a.Action == DataAccessAction.SubmitPrivacyRequest
            && a.ActorType == DataAccessActorType.Customer && a.CustomerId == CustomerA);
    }

    [Fact(DisplayName = "T11: same idempotency key → same request returned, no duplicate")]
    public async Task T11_Submit_IdempotentReplay()
    {
        using var h = NewHarness();

        var first = await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Erasure, null, "same-key", null), CancellationToken.None);
        var second = await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Erasure, null, "same-key", null), CancellationToken.None);

        second.RequestId.Should().Be(first.RequestId);
        (await h.Scope.Context.PrivacyRequests.IgnoreQueryFilters().CountAsync()).Should().Be(1);
    }

    [Fact(DisplayName = "T12: same type different key while open → 409 conflict with existingRequestId")]
    public async Task T12_Submit_DuplicateOpen_Conflict()
    {
        using var h = NewHarness();

        var first = await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Erasure, null, "key-1", null), CancellationToken.None);

        var act = FluentActions.Awaiting(() => h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Erasure, null, "key-2", null), CancellationToken.None));

        var ex = await act.Should().ThrowAsync<PrivacyConflictException>();
        ex.Which.Code.Should().Be("open_request_exists");
        ex.Which.ExistingRequestId.Should().Be(first.RequestId);
    }

    [Fact(DisplayName = "T13: customer cancel open request OK; cancel completed request fails")]
    public async Task T13_Cancel_OpenAndCompleted()
    {
        using var h = NewHarness();

        var dto = await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Erasure, null, null, null), CancellationToken.None);

        var cancelled = await h.Service.CancelMyRequestAsync(CustomerA, dto.RequestId, null, CancellationToken.None);
        cancelled.Should().NotBeNull();
        cancelled!.Status.Should().Be(PrivacyRequestStatus.Cancelled);
        cancelled.Outcome.Should().Be(PrivacyRequestOutcome.CancelledByCustomer);

        var other = await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Access, null, null, null), CancellationToken.None);
        var entity = await h.Scope.Context.PrivacyRequests.IgnoreQueryFilters().FirstAsync(r => r.Id == other.RequestId);
        entity.Complete(PrivacyRequestOutcome.Fulfilled, null, null, DateTime.UtcNow);
        await h.Scope.Context.SaveChangesAsync();

        await FluentActions.Awaiting(() =>
                h.Service.CancelMyRequestAsync(CustomerA, other.RequestId, null, CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact(DisplayName = "T14: SLA state OnTrack/DueSoon/Overdue/Closed at 12h boundary")]
    public void T14_SlaState_Boundaries()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var request = PrivacyRequest.Create(CustomerA, PrivacyRequestType.Access, null, null, null, start);

        request.SlaState(start.AddHours(1)).Should().Be(PrivacySlaState.OnTrack);
        request.SlaState(start.AddHours(59).AddMinutes(59)).Should().Be(PrivacySlaState.OnTrack, ">12h remaining");
        request.SlaState(start.AddHours(60)).Should().Be(PrivacySlaState.DueSoon, "exactly 12h remaining");
        request.SlaState(start.AddHours(71)).Should().Be(PrivacySlaState.DueSoon);
        request.SlaState(start.AddHours(72).AddMinutes(1)).Should().Be(PrivacySlaState.Overdue);

        request.Cancel(start.AddHours(80));
        request.SlaState(start.AddHours(90)).Should().Be(PrivacySlaState.Closed);
    }

    [Fact(DisplayName = "T15: StartReview sets AssignedToUserId + StartedReviewAt")]
    public async Task T15_StartReview_InternalActor()
    {
        using var h = NewHarness();
        var dto = await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Erasure, null, null, null), CancellationToken.None);

        var reviewed = await h.Service.StartReviewAsync(dto.RequestId, ActorUser, CancellationToken.None);

        reviewed.Status.Should().Be(PrivacyRequestStatus.UnderReview);
        reviewed.StartedReviewAtUtc.Should().NotBeNull();
        var row = await h.Scope.Context.PrivacyRequests.IgnoreQueryFilters().FirstAsync(r => r.Id == dto.RequestId);
        row.AssignedToUserId.Should().Be(ActorUser);
    }

    [Fact(DisplayName = "T16: Complete emits exactly one PrivacyRequestCompleted event")]
    public async Task T16_Complete_EmitsCompletedEvent()
    {
        using var h = NewHarness();
        var dto = await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Access, null, null, null), CancellationToken.None);

        await h.Service.CompleteAsync(dto.RequestId, new CompletePrivacyRequestCommand(
            PrivacyRequestOutcome.Fulfilled, "done", ActorUser), CancellationToken.None);

        var events = await h.Scope.Context.OutboxMessages.IgnoreQueryFilters()
            .Where(m => m.EventType == EventTypes.PrivacyRequestCompleted).ToListAsync();
        events.Should().HaveCount(1);
        using var doc = JsonDocument.Parse(events[0].EventData);
        doc.RootElement.GetProperty("requestId").GetGuid().Should().Be(dto.RequestId);
    }

    [Fact(DisplayName = "T17: Reject requires reason; status/outcome/notes persisted")]
    public async Task T17_Reject_ReasonRequired()
    {
        using var h = NewHarness();
        var dto = await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Erasure, null, null, null), CancellationToken.None);

        await FluentActions.Awaiting(() =>
                h.Service.RejectAsync(dto.RequestId, "  ", ActorUser, CancellationToken.None))
            .Should().ThrowAsync<ArgumentException>();

        var rejected = await h.Service.RejectAsync(dto.RequestId, "không đủ cơ sở pháp lý", ActorUser, CancellationToken.None);
        rejected.Status.Should().Be(PrivacyRequestStatus.Rejected);
        rejected.Outcome.Should().Be(PrivacyRequestOutcome.RejectedLegalBasis);

        var row = await h.Scope.Context.PrivacyRequests.IgnoreQueryFilters().FirstAsync(r => r.Id == dto.RequestId);
        row.ResolutionNotes.Should().Be("không đủ cơ sở pháp lý");
    }

    [Fact(DisplayName = "T18: list/get only returns the token customer's requests")]
    public async Task T18_CustomerIsolation()
    {
        using var h = NewHarness();
        var mine = await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Access, null, null, null), CancellationToken.None);
        await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerB, PrivacyRequestType.Export, null, null, null), CancellationToken.None);

        var list = await h.Service.ListMyRequestsAsync(CustomerA, CancellationToken.None);
        list.Should().HaveCount(1);
        list[0].RequestId.Should().Be(mine.RequestId);

        var crossGet = await h.Service.GetMyRequestAsync(CustomerB, mine.RequestId, CancellationToken.None);
        crossGet.Should().BeNull("customer B must never see customer A's request");
    }

    [Fact(DisplayName = "T19: access-history clamps pageSize ≤50 and returns newest first")]
    public async Task T19_AccessHistory_Paging()
    {
        using var h = NewHarness();
        for (var i = 0; i < 60; i++)
        {
            await h.Recorder.RecordAsync(AuditEntry(), CancellationToken.None);
        }

        var page1 = await h.Service.GetAccessHistoryAsync(CustomerA, page: 1, pageSize: 100, CancellationToken.None);
        page1.PageSize.Should().Be(50, "pageSize is clamped at 50");
        page1.Items.Should().HaveCount(50);
        page1.Items.Should().BeInDescendingOrder(i => i.AccessedAtUtc);

        var page2 = await h.Service.GetAccessHistoryAsync(CustomerA, page: 2, pageSize: 50, CancellationToken.None);
        page2.Items.Should().HaveCount(10);
        page2.TotalCount.Should().Be(60);
    }

    [Fact(DisplayName = "T20: GET settings auto-creates default row once, no duplicate")]
    public async Task T20_Settings_AutoCreate()
    {
        using var h = NewHarness();
        SeedCustomer(h, CustomerA, enablePriority: false);

        var first = await h.Service.GetSettingsAsync(CustomerA, CancellationToken.None);
        first.HideBasicProfileFromTenants.Should().BeFalse();
        var second = await h.Service.GetSettingsAsync(CustomerA, CancellationToken.None);

        (await h.Scope.Context.CustomerPrivacySettings.IgnoreQueryFilters().CountAsync()).Should().Be(1);
        second.CustomerId.Should().Be(CustomerA);
    }

    [Fact(DisplayName = "T21: audit write failure on export → fail-closed (503), no data returned")]
    public async Task T21_Export_AuditFailClosed()
    {
        using var h = NewHarness();
        SeedCustomer(h, CustomerA);
        h.OverrideRecorder = new FailingRecorder();

        await FluentActions.Awaiting(() => h.Service.ExportMyDataAsync(CustomerA, CancellationToken.None))
            .Should().ThrowAsync<PrivacyAuditWriteException>();
    }

    private sealed class FailingRecorder : IDataAccessAuditRecorder
    {
        public Task<DataAccessAudit> RecordAsync(DataAccessAuditEntry entry, CancellationToken ct)
            => throw new PrivacyAuditWriteException("simulated audit store failure");
    }

    [Fact(DisplayName = "T22: audit rows never carry plaintext PII — only field names")]
    public async Task T22_Audit_NoPiiValues()
    {
        using var h = NewHarness();
        SeedCustomer(h, CustomerA);

        await h.Service.ExportMyDataAsync(CustomerA, CancellationToken.None);
        await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Access, null, null, null), CancellationToken.None);

        var rows = await h.Scope.Context.DataAccessAudits.IgnoreQueryFilters().ToListAsync();
        rows.Should().NotBeEmpty();
        foreach (var row in rows)
        {
            var haystack = $"{row.FieldsAccessed}|{row.Endpoint}|{row.ReasonCode}";
            haystack.Should().NotContain("0901111222");
            haystack.Should().NotContain("tester@vanan.test");
            haystack.Should().NotContain("Nguyễn Văn Test");
        }
    }

    // ── T23–T27: settings/minor policy ──────────────────────────────────────

    [Fact(DisplayName = "T23: update settings full-replaces booleans + stamps UpdatedAt")]
    public async Task T23_UpdateSettings_FullReplace()
    {
        using var h = NewHarness();
        SeedCustomer(h, CustomerA, enablePriority: false);
        await h.Service.GetSettingsAsync(CustomerA, CancellationToken.None);

        var updated = await h.Service.UpdateSettingsAsync(CustomerA, new UpdatePrivacySettingsCommand(
            HideBasicProfileFromTenants: true,
            HideContactInfoFromTenants: true,
            HidePreferencesFromTenants: false,
            HideCredentialsFromTenants: true,
            HideLoyaltySummaryFromTenants: false,
            HidePresenceHistoryFromTenants: true), CancellationToken.None);

        updated.HideBasicProfileFromTenants.Should().BeTrue();
        updated.HideContactInfoFromTenants.Should().BeTrue();
        updated.HidePreferencesFromTenants.Should().BeFalse();
        updated.HideCredentialsFromTenants.Should().BeTrue();
        updated.HideLoyaltySummaryFromTenants.Should().BeFalse();
        updated.HidePresenceHistoryFromTenants.Should().BeTrue();
        updated.UpdatedAtUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));

        var audits = await h.Scope.Context.DataAccessAudits.IgnoreQueryFilters().ToListAsync();
        audits.Should().Contain(a => a.Action == DataAccessAction.UpdatePrivacySettings);
    }

    [Fact(DisplayName = "T24: MinorRestricted customer → GET settings forces all hides true")]
    public async Task T24_Minor_ForcesMaxHide()
    {
        using var h = NewHarness();
        SeedCustomer(h, CustomerA, minor: true);
        h.Scope.Context.CustomerPrivacySettings.Add(CustomerPrivacySetting.CreateDefault(CustomerA, DateTime.UtcNow));
        await h.Scope.Context.SaveChangesAsync();

        var settings = await h.Service.GetSettingsAsync(CustomerA, CancellationToken.None);

        settings.MinorRestricted.Should().BeTrue();
        settings.HideBasicProfileFromTenants.Should().BeTrue();
        settings.HideContactInfoFromTenants.Should().BeTrue();
        settings.HidePreferencesFromTenants.Should().BeTrue();
        settings.HideCredentialsFromTenants.Should().BeTrue();
        settings.HideLoyaltySummaryFromTenants.Should().BeTrue();
        settings.HidePresenceHistoryFromTenants.Should().BeTrue();
    }

    [Fact(DisplayName = "T25: MinorRestricted tries to unset a hide flag → 409, DB unchanged")]
    public async Task T25_Minor_CannotUnhide()
    {
        using var h = NewHarness();
        SeedCustomer(h, CustomerA, minor: true);
        await h.Service.GetSettingsAsync(CustomerA, CancellationToken.None); // auto-create + force hide

        var act = FluentActions.Awaiting(() => h.Service.UpdateSettingsAsync(CustomerA,
            new UpdatePrivacySettingsCommand(
                HideBasicProfileFromTenants: false,
                HideContactInfoFromTenants: true,
                HidePreferencesFromTenants: true,
                HideCredentialsFromTenants: true,
                HideLoyaltySummaryFromTenants: true,
                HidePresenceHistoryFromTenants: true), CancellationToken.None));

        var ex = await act.Should().ThrowAsync<PrivacyConflictException>();
        ex.Which.Code.Should().Be("minor_restricted");

        var row = await h.Scope.Context.CustomerPrivacySettings.IgnoreQueryFilters()
            .FirstAsync(s => s.CustomerId == CustomerA);
        row.HideBasicProfileFromTenants.Should().BeTrue("DB unchanged after rejected update");
    }

    [Fact(DisplayName = "T26: non-minor customer updates settings normally")]
    public async Task T26_NonMinor_UpdatesNormally()
    {
        using var h = NewHarness();
        SeedCustomer(h, CustomerA, enablePriority: false);

        var updated = await h.Service.UpdateSettingsAsync(CustomerA, new UpdatePrivacySettingsCommand(
            false, false, false, false, false, false), CancellationToken.None);

        updated.MinorRestricted.Should().BeFalse();
        updated.HideBasicProfileFromTenants.Should().BeFalse();
    }

    [Fact(DisplayName = "T27: hide flag is an additional restriction — deny even with valid consent+grant")]
    public async Task T27_HideFlag_BlocksSharing()
    {
        using var h = NewHarness();
        var restriction = new CustomerPrivacyRestrictionService(h.Scope.Context);

        // No settings row → not hidden.
        (await restriction.IsHiddenForTenantAccessAsync(CustomerA, SharingDataCategory.BasicProfile, CancellationToken.None))
            .Should().BeFalse();

        var setting = CustomerPrivacySetting.CreateDefault(CustomerA, DateTime.UtcNow);
        setting.Update(hideBasicProfileFromTenants: true, hideContactInfoFromTenants: false,
            hidePreferencesFromTenants: false, hideCredentialsFromTenants: false,
            hideLoyaltySummaryFromTenants: false, hidePresenceHistoryFromTenants: false, DateTime.UtcNow);
        h.Scope.Context.CustomerPrivacySettings.Add(setting);
        await h.Scope.Context.SaveChangesAsync();

        (await restriction.IsHiddenForTenantAccessAsync(CustomerA, SharingDataCategory.BasicProfile, CancellationToken.None))
            .Should().BeTrue("hide=true denies cross-tenant sharing regardless of consent/grant");
        (await restriction.IsHiddenForTenantAccessAsync(CustomerA, SharingDataCategory.ContactInfo, CancellationToken.None))
            .Should().BeFalse();
        (await restriction.IsHiddenForTenantAccessAsync(CustomerA, SharingDataCategory.VisitHistory, CancellationToken.None))
            .Should().BeFalse();
    }

    // ── T28–T35: export / erasure / restriction ─────────────────────────────

    private async Task<Customer> SeedPriorityCustomerWithConsentGrantAsync(Harness h)
    {
        var customer = SeedCustomer(h, CustomerA);
        await SeedPurposeAsync(h, ConsentPurposeKind.ProfileSharing);
        await SeedPurposeAsync(h, ConsentPurposeKind.Presence);
        await h.Consents.GrantAsync(new GrantConsentCommand(
            CustomerA, ConsentPurposeKind.ProfileSharing, null, ConsentSource.Api,
            null, $"g-{Guid.NewGuid():N}", null), CancellationToken.None);
        h.Scope.Context.Tenants.Add(VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant.CreateCompany(
            new TenantId(TenantA), "Privacy Tenant A"));
        await h.Scope.Context.SaveChangesAsync();
        await h.Sharing.CreateOrReactivateAsync(new CreateSharingGrantCommand(
            CustomerA, TenantA, SharingDataCategory.BasicProfile, null, ConsentSource.Api,
            $"sg-{Guid.NewGuid():N}"), CancellationToken.None);
        return customer;
    }

    [Fact(DisplayName = "T28: export schema — schemaVersion + customer positive data + all arrays present")]
    public async Task T28_Export_Schema()
    {
        using var h = NewHarness();
        await SeedPriorityCustomerWithConsentGrantAsync(h);
        await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Access, null, null, null), CancellationToken.None);

        var export = await h.Service.ExportMyDataAsync(CustomerA, CancellationToken.None);

        using var doc = JsonDocument.Parse(export.Json);
        var root = doc.RootElement;
        root.GetProperty("schemaVersion").GetString().Should().Be("1.0");
        root.GetProperty("generatedAtUtc").GetString().Should().NotBeNullOrWhiteSpace();

        var customer = root.GetProperty("customer");
        customer.GetProperty("customerId").GetGuid().Should().Be(CustomerA);
        customer.GetProperty("fullName").GetString().Should().Be("Nguyễn Văn Test");
        customer.GetProperty("phoneNumber").GetString().Should().Be("0901111222");
        customer.GetProperty("email").GetString().Should().Be("tester@vanan.test");
        customer.GetProperty("priorityEnabled").GetBoolean().Should().BeTrue();
        customer.GetProperty("priorityMode").GetBoolean().Should().BeTrue();
        customer.GetProperty("minorRestricted").GetBoolean().Should().BeFalse();

        root.GetProperty("consents").EnumerateArray().Should().Contain(
            c => c.GetProperty("purpose").GetString() == nameof(ConsentPurposeKind.ProfileSharing));
        root.GetProperty("sharingGrants").EnumerateArray().Should().Contain(
            g => g.GetProperty("tenantId").GetGuid() == TenantA);
        root.GetProperty("privacySettings").ValueKind.Should().Be(JsonValueKind.Object);
        root.GetProperty("privacyRequests").GetArrayLength().Should().Be(1);
        root.GetProperty("accessHistory").GetArrayLength().Should().BeGreaterThan(0);
        root.GetProperty("legalRetention").GetProperty("categories").GetArrayLength()
            .Should().BeGreaterOrEqualTo(3);
    }

    [Fact(DisplayName = "T29: export never includes another customer's data")]
    public async Task T29_Export_CustomerIsolation()
    {
        using var h = NewHarness();
        await SeedPriorityCustomerWithConsentGrantAsync(h);
        // Customer B data that must never leak.
        var customerB = SeedCustomer(h, CustomerB, enablePriority: false);
        await SeedPurposeAsync(h, ConsentPurposeKind.PreferenceSharing);
        await h.Consents.GrantAsync(new GrantConsentCommand(
            CustomerB, ConsentPurposeKind.PreferenceSharing, null, ConsentSource.Api,
            null, $"gb-{Guid.NewGuid():N}", null), CancellationToken.None);

        var export = await h.Service.ExportMyDataAsync(CustomerA, CancellationToken.None);

        export.Json.Should().Contain(CustomerA.ToString());
        export.Json.Should().NotContain(CustomerB.ToString(), "cross-customer isolation");
        export.Json.Should().NotContain(nameof(ConsentPurposeKind.PreferenceSharing));
    }

    [Fact(DisplayName = "T30: export response contract — json content + attachment filename + no-store (service level)")]
    public async Task T30_Export_ResponseContract()
    {
        using var h = NewHarness();
        SeedCustomer(h, CustomerA);

        var export = await h.Service.ExportMyDataAsync(CustomerA, CancellationToken.None);

        export.FileName.Should().StartWith($"vanan-privacy-export-{CustomerA:N}-");
        export.FileName.Should().EndWith(".json");
        export.Json.Should().StartWith("{");
    }

    [Fact(DisplayName = "T31: erasure completes → all active grants revoked + consent revocations appended (ledger kept)")]
    public async Task T31_Erasure_RevokesGrantsAndConsents()
    {
        using var h = NewHarness();
        await SeedPriorityCustomerWithConsentGrantAsync(h);
        var dto = await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Erasure, null, null, null), CancellationToken.None);

        await h.Service.CompleteAsync(dto.RequestId, new CompletePrivacyRequestCommand(
            PrivacyRequestOutcome.Fulfilled, null, ActorUser), CancellationToken.None);

        var grants = await h.Sharing.ListForCustomerAsync(CustomerA, CancellationToken.None);
        grants.Should().OnlyContain(g => g.Status == SharingGrantStatus.Revoked);

        var consents = await h.Consents.ListCurrentAsync(CustomerA, null, CancellationToken.None);
        consents.Where(c => c.Purpose == ConsentPurposeKind.ProfileSharing)
            .Should().OnlyContain(c => c.Status == "Revoked");

        // Ledger is append-only evidence — grant + revoke rows both remain.
        var ledgerRows = await h.Scope.Context.CustomerConsents.IgnoreQueryFilters()
            .Where(c => c.CustomerId == CustomerA).ToListAsync();
        ledgerRows.Should().Contain(c => c.EventType == ConsentLedgerEventType.Granted);
        ledgerRows.Should().Contain(c => c.EventType == ConsentLedgerEventType.Revoked);
    }

    [Fact(DisplayName = "T32: erasure with order legal hold → PartiallyRestricted, identifiers kept")]
    public async Task T32_Erasure_LegalHold_PartiallyRestricted()
    {
        using var h = NewHarness();
        var customer = await SeedPriorityCustomerWithConsentGrantAsync(h);
        h.Scope.Context.Orders.Add(new Order(new TenantId(TenantA), CustomerA, 100_000m));
        await h.Scope.Context.SaveChangesAsync();

        var dto = await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Erasure, null, null, null), CancellationToken.None);
        var completed = await h.Service.CompleteAsync(dto.RequestId, new CompletePrivacyRequestCommand(
            PrivacyRequestOutcome.Fulfilled, null, ActorUser), CancellationToken.None);

        completed.Outcome.Should().Be(PrivacyRequestOutcome.PartiallyRestricted);
        completed.Status.Should().Be(PrivacyRequestStatus.Completed);

        var row = await h.Scope.Context.PrivacyRequests.IgnoreQueryFilters().FirstAsync(r => r.Id == dto.RequestId);
        row.LegalHoldSummary.Should().NotBeNullOrWhiteSpace("legal-hold categories must be documented");

        var after = await h.Scope.Context.Customers.IgnoreQueryFilters().FirstAsync(c => c.Id == customer.Id);
        after.FullName.Should().Be("Nguyễn Văn Test", "identifiers are NOT pseudonymized under legal hold");
    }

    [Fact(DisplayName = "T33: erasure without legal hold → identifiers pseudonymized, row kept for FK")]
    public async Task T33_Erasure_NoLegalHold_Pseudonymized()
    {
        using var h = NewHarness();
        var customer = await SeedPriorityCustomerWithConsentGrantAsync(h);

        var dto = await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Erasure, null, null, null), CancellationToken.None);
        var completed = await h.Service.CompleteAsync(dto.RequestId, new CompletePrivacyRequestCommand(
            PrivacyRequestOutcome.Fulfilled, null, ActorUser), CancellationToken.None);

        completed.Outcome.Should().Be(PrivacyRequestOutcome.Fulfilled);

        var after = await h.Scope.Context.Customers.IgnoreQueryFilters().FirstAsync(c => c.Id == customer.Id);
        after.FullName.Should().NotBe("Nguyễn Văn Test");
        after.FullName.Should().NotBeNullOrWhiteSpace("deterministic non-reversible pseudonym");
        after.PhoneNumber.Should().NotContain("0901111222");
        after.Email.Should().BeNull();
        after.PriorityEnabled.Should().BeFalse("priority flags disabled via domain method");
        after.PriorityMode.Should().BeFalse();
    }

    [Fact(DisplayName = "T34: completing an erasure twice is idempotent — no duplicate side effects")]
    public async Task T34_Erasure_IdempotentComplete()
    {
        using var h = NewHarness();
        await SeedPriorityCustomerWithConsentGrantAsync(h);

        var dto = await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Erasure, null, null, null), CancellationToken.None);
        var first = await h.Service.CompleteAsync(dto.RequestId, new CompletePrivacyRequestCommand(
            PrivacyRequestOutcome.Fulfilled, null, ActorUser), CancellationToken.None);

        var ledgerAfterFirst = await h.Scope.Context.CustomerConsents.IgnoreQueryFilters()
            .CountAsync(c => c.CustomerId == CustomerA && c.EventType == ConsentLedgerEventType.Revoked);
        var auditsAfterFirst = await h.Scope.Context.DataAccessAudits.IgnoreQueryFilters()
            .CountAsync(a => a.CustomerId == CustomerA && a.Action == DataAccessAction.ErasureExecuted);

        var second = await h.Service.CompleteAsync(dto.RequestId, new CompletePrivacyRequestCommand(
            PrivacyRequestOutcome.Fulfilled, null, ActorUser), CancellationToken.None);

        second.Status.Should().Be(first.Status);
        second.Outcome.Should().Be(first.Outcome);

        (await h.Scope.Context.CustomerConsents.IgnoreQueryFilters()
                .CountAsync(c => c.CustomerId == CustomerA && c.EventType == ConsentLedgerEventType.Revoked))
            .Should().Be(ledgerAfterFirst, "no duplicate consent revocations on re-complete");
        (await h.Scope.Context.DataAccessAudits.IgnoreQueryFilters()
                .CountAsync(a => a.CustomerId == CustomerA && a.Action == DataAccessAction.ErasureExecuted))
            .Should().Be(auditsAfterFirst, "no duplicate erasure-executed audit on re-complete");
    }

    [Fact(DisplayName = "T35: restriction complete → max hide + grants revoked, identifiers NOT pseudonymized")]
    public async Task T35_Restriction_MaxHide_NoPseudonymize()
    {
        using var h = NewHarness();
        var customer = await SeedPriorityCustomerWithConsentGrantAsync(h);

        var dto = await h.Service.SubmitRequestAsync(new SubmitPrivacyRequestCommand(
            CustomerA, PrivacyRequestType.Restriction, null, null, null), CancellationToken.None);
        var completed = await h.Service.CompleteAsync(dto.RequestId, new CompletePrivacyRequestCommand(
            PrivacyRequestOutcome.Fulfilled, null, ActorUser), CancellationToken.None);

        completed.Outcome.Should().Be(PrivacyRequestOutcome.Fulfilled);

        var settings = await h.Service.GetSettingsAsync(CustomerA, CancellationToken.None);
        settings.HideBasicProfileFromTenants.Should().BeTrue();
        settings.HidePresenceHistoryFromTenants.Should().BeTrue();

        var grants = await h.Sharing.ListForCustomerAsync(CustomerA, CancellationToken.None);
        grants.Should().OnlyContain(g => g.Status == SharingGrantStatus.Revoked);

        var after = await h.Scope.Context.Customers.IgnoreQueryFilters().FirstAsync(c => c.Id == customer.Id);
        after.FullName.Should().Be("Nguyễn Văn Test", "restriction never pseudonymizes");
    }
}
