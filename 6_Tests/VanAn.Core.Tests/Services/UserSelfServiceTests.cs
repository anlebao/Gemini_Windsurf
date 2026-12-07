using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using DemoUser = VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;
using Xunit;

namespace VanAn.Tests.Services
{
    /// <summary>
    /// PA-9 — self-service password change (offline-capable on cell).
    /// Works against IVanAnDbContext → SQLite on cell, PG on gateway — same code path.
    /// Propagation: local save + UserPasswordChanged outbox event (cell→central) +
    /// direct vanan.cloud.user.upserted publish (central→cells / local refresh).
    /// </summary>
    public class UserSelfServiceTests : IDisposable
    {
        private readonly TestContextScope _scope;
        private readonly VanAnDbContext _db;
        private readonly CapturingOutbox _outbox = new();
        private readonly CapturingPublisher _publisher = new();
        private readonly UserSelfService _sut;
        private readonly TenantId _tenantId = new(Guid.Parse("00000000-0000-0000-0000-000000000009"));

        public UserSelfServiceTests()
        {
            _scope = VanAnDbContextTestFactory.Create();
            _scope.TenantProvider!.SetTenant(_tenantId.Value);
            _db = _scope.Context;
            _sut = new UserSelfService(_db, _outbox, _publisher, NullLogger<UserSelfService>.Instance);
        }

        public void Dispose() => _scope.Dispose();

        private async Task<DemoUser> SeedUserAsync(string username, string password)
        {
            var user = new DemoUser(
                new TenantId(_tenantId.Value),
                username,
                BCrypt.Net.BCrypt.HashPassword(password, 12),
                "Nhân Viên A",
                UserRole.Staff);
            _db.Users.Add(user);
            await _db.SaveChangesAsync();
            return user;
        }

        [Fact(DisplayName = "PA-9: wrong current password → InvalidCurrentPassword, hash + outbox untouched")]
        public async Task ChangeOwnPassword_WrongCurrent_NoChangeNoEvent()
        {
            var user = await SeedUserAsync("staff1@cell.local", "OldPass@123");

            var result = await _sut.ChangeOwnPasswordAsync(user.Id, "WRONG", "NewPass@456");

            result.Should().Be(ChangeOwnPasswordResult.InvalidCurrentPassword);
            var reloaded = await _db.Users.FindAsync(user.Id);
            BCrypt.Net.BCrypt.Verify("NewPass@456", reloaded!.PasswordHash).Should().BeFalse();
            _outbox.Events.Should().BeEmpty("không được enqueue event khi verify fail");
            _publisher.Published.Should().BeEmpty();
        }

        [Fact(DisplayName = "PA-9: new password too short → WeakPassword")]
        public async Task ChangeOwnPassword_WeakNewPassword_Rejected()
        {
            var user = await SeedUserAsync("staff2@cell.local", "OldPass@123");

            var result = await _sut.ChangeOwnPasswordAsync(user.Id, "OldPass@123", "abc");

            result.Should().Be(ChangeOwnPasswordResult.WeakPassword);
            _outbox.Events.Should().BeEmpty();
        }

        [Fact(DisplayName = "PA-9: unknown user → UserNotFound")]
        public async Task ChangeOwnPassword_UnknownUser_NotFound()
        {
            var result = await _sut.ChangeOwnPasswordAsync(Guid.NewGuid(), "x", "NewPass@456");

            result.Should().Be(ChangeOwnPasswordResult.UserNotFound);
        }

        [Fact(DisplayName = "PA-9: success → hash updated locally + UserPasswordChanged outbox + upserted republish")]
        public async Task ChangeOwnPassword_Success_UpdatesHash_And_Propagates()
        {
            var user = await SeedUserAsync("staff3@cell.local", "OldPass@123");

            var result = await _sut.ChangeOwnPasswordAsync(user.Id, "OldPass@123", "NewPass@456");

            result.Should().Be(ChangeOwnPasswordResult.Success);

            // Local store updated — offline login on cell accepts new password immediately.
            var reloaded = await _db.Users.FindAsync(user.Id);
            BCrypt.Net.BCrypt.Verify("NewPass@456", reloaded!.PasswordHash).Should().BeTrue(
                "hash mới phải verify được ngay trên local store (offline login)");

            // Outbox event for cell→central sync (PA-7 resend-until-ACK carries it).
            _outbox.Events.Should().ContainSingle();
            var ev = _outbox.Events[0];
            ev.EventType.Should().Be("UserPasswordChanged");
            var payload = JsonDocument.Parse(ev.EventData).RootElement;
            payload.GetProperty("UserId").GetGuid().Should().Be(user.Id);
            BCrypt.Net.BCrypt.Verify("NewPass@456", payload.GetProperty("PasswordHash").GetString()!).Should().BeTrue(
                "payload phải mang hash mới (bcrypt) để central/cells cập nhật");

            // Direct republish vanan.cloud.user.upserted — full payload shape (tenant sync contract).
            _publisher.Published.Should().ContainSingle();
            _publisher.Published[0].Subject.Should().Be("vanan.cloud.user.upserted");
            var upsert = JsonDocument.Parse(_publisher.Published[0].Payload).RootElement;
            upsert.GetProperty("UserId").GetGuid().Should().Be(user.Id);
            upsert.GetProperty("TenantId").GetGuid().Should().Be(_tenantId.Value);
            upsert.GetProperty("Username").GetString().Should().Be("staff3@cell.local");
            BCrypt.Net.BCrypt.Verify("NewPass@456", upsert.GetProperty("PasswordHash").GetString()!).Should().BeTrue();
        }

        [Fact(DisplayName = "PA-9: success without outbox/publisher still updates local hash (degraded but functional)")]
        public async Task ChangeOwnPassword_NoSyncDeps_LocalOnly()
        {
            var user = await SeedUserAsync("staff4@cell.local", "OldPass@123");
            var bare = new UserSelfService(_db, null, null, NullLogger<UserSelfService>.Instance);

            var result = await bare.ChangeOwnPasswordAsync(user.Id, "OldPass@123", "NewPass@456");

            result.Should().Be(ChangeOwnPasswordResult.Success);
            var reloaded = await _db.Users.FindAsync(user.Id);
            BCrypt.Net.BCrypt.Verify("NewPass@456", reloaded!.PasswordHash).Should().BeTrue();
        }

        // ── test doubles ─────────────────────────────────────────────────
        private sealed class CapturingOutbox : IOutboxRepository
        {
            public List<OutboxEvent> Events { get; } = new();
            public Task EnqueueAsync(OutboxEvent e, CancellationToken ct = default)
            { Events.Add(e); return Task.CompletedTask; }
            public Task<List<OutboxEvent>> GetPendingEventsAsync(int batchSize = 50, CancellationToken ct = default)
                => Task.FromResult(new List<OutboxEvent>());
            public Task MarkAsProcessedAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
            public Task MarkAsFailedAsync(Guid id, string errorDetails, CancellationToken ct = default) => Task.CompletedTask;
            public Task<OutboxEvent?> GetByIdAsync(Guid id, CancellationToken ct = default)
                => Task.FromResult<OutboxEvent?>(null);
            public Task<List<OutboxEvent>> GetUnackedEventsAsync(DateTime processedBefore, int maxResends, int batchSize = 50, CancellationToken ct = default)
                => Task.FromResult(new List<OutboxEvent>());
            public Task MarkSyncedAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
            public Task BumpSyncResendAsync(Guid id, CancellationToken ct = default) => Task.CompletedTask;
        }

        private sealed class CapturingPublisher : INatsEventPublisher
        {
            public List<(string Subject, string Payload)> Published { get; } = new();
            public bool IsConnected => true;
            public Task PublishAsync(string subject, byte[] payload,
                IReadOnlyDictionary<string, string>? headers, CancellationToken cancellationToken = default)
            { Published.Add((subject, System.Text.Encoding.UTF8.GetString(payload))); return Task.CompletedTask; }
            public void Dispose() { }
        }
    }
}
