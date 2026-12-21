using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using System.Text.Json;
using Testcontainers.PostgreSql;
using VanAn.Voice.Api.Services;
using Xunit;

namespace VanAn.Voice.Tests;

/// <summary>
/// PR4A T21–T25 (task_pr4a §7.2): integration test của `Voice:ContextVerifySql:priority`
/// trên PostgreSQL thật (Testcontainers). SQL được load TỪ appsettings.json của
/// VanAn.Voice.Api — test verify đúng production SQL, không cho phép drift.
/// </summary>
public sealed class PrioritySqlVerifierTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("voice_verify_test")
        .WithUsername("test")
        .WithPassword("test-pw")
        .Build();

    private static readonly Guid TenantA = Guid.NewGuid();
    private static readonly Guid TenantB = Guid.NewGuid();
    private static readonly Guid Customer = Guid.NewGuid();
    private static readonly Guid Staff = Guid.NewGuid();
    private static readonly Guid ConversationId = Guid.NewGuid();
    private static readonly Guid GrantId = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        await using var conn = new NpgsqlConnection(_pg.GetConnectionString());
        await conn.OpenAsync();

        // Minimal schema — columns exactly as the verifier SQL + EF config reference them.
        await Exec(conn, """
            CREATE TABLE "Conversations" (
                "Id" uuid PRIMARY KEY,
                "TenantId" uuid NOT NULL,
                "SubjectType" text NOT NULL,
                "SubjectId" uuid NOT NULL,
                "CustomerId" uuid,
                "IsDeleted" boolean NOT NULL DEFAULT false
            );
            CREATE TABLE "ConversationParticipants" (
                "Id" uuid PRIMARY KEY,
                "ConversationId" uuid NOT NULL,
                "ParticipantId" uuid NOT NULL,
                "RoleCode" text NOT NULL,
                "JoinedAt" timestamptz NOT NULL,
                "IsActive" boolean NOT NULL DEFAULT true,
                "IsDeleted" boolean NOT NULL DEFAULT false
            );
            CREATE TABLE "PriorityConciergeCallGrants" (
                "Id" uuid PRIMARY KEY,
                "TenantId" uuid NOT NULL,
                "PrioritySessionId" uuid NOT NULL,
                "ConversationId" uuid NOT NULL,
                "CustomerId" uuid NOT NULL,
                "CallerUserId" uuid NOT NULL,
                "TargetUserId" uuid NOT NULL,
                "Direction" integer NOT NULL,
                "Media" integer NOT NULL,
                "EscalationLevel" integer NOT NULL,
                "RouteReason" text NOT NULL,
                "Status" integer NOT NULL,
                "ExpiresAt" timestamptz NOT NULL,
                "RevokedAt" timestamptz,
                "RevokeReason" text,
                "IsDeleted" boolean NOT NULL DEFAULT false
            );
            """);

        // Seed: conversation (tenant A) + both participants + active grant.
        await Exec(conn, """
            INSERT INTO "Conversations" ("Id", "TenantId", "SubjectType", "SubjectId", "CustomerId")
            VALUES (@cid, @tid, 'Shop', @tid, @cust);
            """, ("cid", ConversationId), ("tid", TenantA), ("cust", Customer));
        await Exec(conn, """
            INSERT INTO "ConversationParticipants" ("Id", "ConversationId", "ParticipantId", "RoleCode", "JoinedAt", "IsActive")
            VALUES (@id, @cid, @pid, @role, now(), true);
            """, ("id", Guid.NewGuid()), ("cid", ConversationId), ("pid", Customer), ("role", "Customer"));
        await Exec(conn, """
            INSERT INTO "ConversationParticipants" ("Id", "ConversationId", "ParticipantId", "RoleCode", "JoinedAt", "IsActive")
            VALUES (@id, @cid, @pid, @role, now(), true);
            """, ("id", Guid.NewGuid()), ("cid", ConversationId), ("pid", Staff), ("role", "Shop"));
        await InsertGrant(conn, GrantId, TenantA, ConversationId, Customer, Customer, Staff, status: 1, expiresAt: DateTime.UtcNow.AddMinutes(10));
    }

    public async Task DisposeAsync() => await _pg.DisposeAsync();

    private IContextVerifier Verifier()
    {
        var sql = LoadPrioritySql();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Voice:GatewayDb"] = _pg.GetConnectionString(),
                ["Voice:ContextVerifySql:priority"] = sql,
            })
            .Build();
        return new PostgresContextVerifier(config, NullLogger<PostgresContextVerifier>.Instance);
    }

    /// <summary>Load the SHIPPED priority SQL from the API appsettings.json (no drift).</summary>
    private static string LoadPrioritySql()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "VanAn.Voice.Api", "appsettings.json");
            if (File.Exists(candidate))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(candidate));
                var sql = doc.RootElement
                    .GetProperty("Voice").GetProperty("ContextVerifySql")
                    .GetProperty("priority").GetString();
                Assert.False(string.IsNullOrWhiteSpace(sql),
                    "Voice:ContextVerifySql:priority missing from appsettings.json");
                return sql!;
            }
            dir = dir.Parent;
        }
        throw new FileNotFoundException("Cannot locate VanAn.Voice.Api/appsettings.json above test output.");
    }

    private static Task<int> Exec(NpgsqlConnection conn, string sql, params (string Name, object Value)[] ps)
    {
        using var cmd = new NpgsqlCommand(sql, conn);
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v);
        return cmd.ExecuteNonQueryAsync();
    }

    private static Task<int> InsertGrant(NpgsqlConnection conn, Guid id, Guid tenantId,
        Guid conversationId, Guid customerId, Guid caller, Guid target, int status, DateTime expiresAt)
        => Exec(conn, """
            INSERT INTO "PriorityConciergeCallGrants"
                ("Id", "TenantId", "PrioritySessionId", "ConversationId", "CustomerId",
                 "CallerUserId", "TargetUserId", "Direction", "Media", "EscalationLevel",
                 "RouteReason", "Status", "ExpiresAt")
            VALUES (@id, @tid, @sid, @cid, @cust, @caller, @target, 1, 1, 0, 'assigned_staff', @status, @exp);
            """,
            ("id", id), ("tid", tenantId), ("sid", Guid.NewGuid()), ("cid", conversationId),
            ("cust", customerId), ("caller", caller), ("target", target),
            ("status", status), ("exp", expiresAt));

    [Fact]
    public async Task T21_Valid_grant_returns_conversation_tenant()
    {
        var verifier = Verifier();
        var result = await verifier.VerifyAsync("priority", GrantId.ToString(), Customer, Staff);

        result.Should().NotBeNull();
        result!.Verified.Should().BeTrue();
        result.TenantId.Should().Be(TenantA);
    }

    [Fact]
    public async Task T22_Wrong_caller_or_target_denies()
    {
        var verifier = Verifier();
        var wrongCaller = await verifier.VerifyAsync("priority", GrantId.ToString(), Guid.NewGuid(), Staff);
        var wrongTarget = await verifier.VerifyAsync("priority", GrantId.ToString(), Customer, Guid.NewGuid());

        wrongCaller!.Verified.Should().BeFalse();
        wrongTarget!.Verified.Should().BeFalse();
    }

    [Fact]
    public async Task T23_Expired_or_revoked_grant_denies()
    {
        var verifier = Verifier();
        await using var conn = new NpgsqlConnection(_pg.GetConnectionString());
        await conn.OpenAsync();

        var expiredId = Guid.NewGuid();
        await InsertGrant(conn, expiredId, TenantA, ConversationId, Customer, Customer, Staff, 1, DateTime.UtcNow.AddMinutes(-1));
        (await verifier.VerifyAsync("priority", expiredId.ToString(), Customer, Staff))!
            .Verified.Should().BeFalse();

        var revokedId = Guid.NewGuid();
        await InsertGrant(conn, revokedId, TenantA, ConversationId, Customer, Customer, Staff, 3, DateTime.UtcNow.AddMinutes(10));
        (await verifier.VerifyAsync("priority", revokedId.ToString(), Customer, Staff))!
            .Verified.Should().BeFalse();
    }

    [Fact]
    public async Task T24_Tenant_mismatch_grant_conversation_denies()
    {
        var verifier = Verifier();
        await using var conn = new NpgsqlConnection(_pg.GetConnectionString());
        await conn.OpenAsync();

        // Conversation belongs to tenant B; grant says tenant A → tenant-trust deny.
        var convB = Guid.NewGuid();
        await Exec(conn, """
            INSERT INTO "Conversations" ("Id", "TenantId", "SubjectType", "SubjectId", "CustomerId")
            VALUES (@cid, @tid, 'Shop', @tid, @cust);
            """, ("cid", convB), ("tid", TenantB), ("cust", Customer));
        await Exec(conn, """
            INSERT INTO "ConversationParticipants" ("Id", "ConversationId", "ParticipantId", "RoleCode", "JoinedAt", "IsActive")
            VALUES (@id, @cid, @pid, 'Customer', now(), true);
            """, ("id", Guid.NewGuid()), ("cid", convB), ("pid", Customer));
        await Exec(conn, """
            INSERT INTO "ConversationParticipants" ("Id", "ConversationId", "ParticipantId", "RoleCode", "JoinedAt", "IsActive")
            VALUES (@id, @cid, @pid, 'Shop', now(), true);
            """, ("id", Guid.NewGuid()), ("cid", convB), ("pid", Staff));

        var grantId = Guid.NewGuid();
        await InsertGrant(conn, grantId, TenantA, convB, Customer, Customer, Staff, 1, DateTime.UtcNow.AddMinutes(10));

        (await verifier.VerifyAsync("priority", grantId.ToString(), Customer, Staff))!
            .Verified.Should().BeFalse();
    }

    [Fact]
    public async Task T25_Inactive_participant_denies()
    {
        var verifier = Verifier();
        await using var conn = new NpgsqlConnection(_pg.GetConnectionString());
        await conn.OpenAsync();

        // Deactivate the staff participant row.
        await Exec(conn, """
            UPDATE "ConversationParticipants" SET "IsActive" = false
            WHERE "ConversationId" = @cid AND "ParticipantId" = @pid;
            """, ("cid", ConversationId), ("pid", Staff));

        (await verifier.VerifyAsync("priority", GrantId.ToString(), Customer, Staff))!
            .Verified.Should().BeFalse();
    }
}
