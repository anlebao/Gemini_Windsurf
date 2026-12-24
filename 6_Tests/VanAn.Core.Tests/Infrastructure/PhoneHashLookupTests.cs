using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure.Security;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Infrastructure;

/// <summary>
/// PHONE-HASH TDD (2026-12-23): deterministic lookup qua HMAC tail-9 — fix latent bug
/// random-IV encryption làm mọi SQL equality trên PhoneNumber không bao giờ match.
/// </summary>
public class PhoneHashLookupTests
{
    [Fact]
    public async Task T1_SaveCustomer_AutoComputesHash()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var c = new Customer(new TenantId(Guid.Empty), "Test", "0901234567", null);
        db.Customers.Add(c);
        await db.SaveChangesAsync();

        c.PhoneNumberHash.Should().NotBeNullOrEmpty("hook phải auto-compute khi save");
        c.PhoneNumberHash.Should().HaveLength(64);
        c.PhoneNumberHash.Should().Be(PhoneHashAccessor.ComputeHash("0901234567"));
    }

    [Fact]
    public async Task T2_Lookup_ByHash_MultiFormat()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        db.Customers.Add(new Customer(new TenantId(Guid.Empty), "Test", "0901234567", null));
        await db.SaveChangesAsync();

        // Mọi format input đều canonical về cùng tail-9 → cùng hash → match.
        foreach (var input in new[] { "0901234567", "+84901234567", "84901234567", "090 123 4567" })
        {
            var hash = PhoneHashAccessor.ComputeHash(input);
            var found = await db.Customers.IgnoreQueryFilters()
                .CountAsync(x => x.PhoneNumberHash == hash && !x.IsDeleted);
            found.Should().Be(1, $"input '{input}' phải resolve được qua hash");
        }
    }

    [Fact]
    public async Task T3_Lookup_WrongPhone_NoMatch()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        db.Customers.Add(new Customer(new TenantId(Guid.Empty), "Test", "0901234567", null));
        await db.SaveChangesAsync();

        var hash = PhoneHashAccessor.ComputeHash("0919999888");
        var found = await db.Customers.IgnoreQueryFilters()
            .CountAsync(x => x.PhoneNumberHash == hash);
        found.Should().Be(0);
    }

    [Fact]
    public async Task T4_PhoneUpdate_RecomputesHash()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var c = new Customer(new TenantId(Guid.Empty), "Test", "0901234567", null);
        db.Customers.Add(c);
        await db.SaveChangesAsync();
        var hashBefore = c.PhoneNumberHash;

        c.UpdateCustomerDetails("Test", "0919999888", null, "Gold", null, true);
        await db.SaveChangesAsync();

        c.PhoneNumberHash.Should().NotBe(hashBefore, "đổi phone phải recompute hash");
        c.PhoneNumberHash.Should().Be(PhoneHashAccessor.ComputeHash("0919999888"));
    }

    [Fact]
    public void T5_CanonicalTail9_EdgeCases()
    {
        PhoneHashAccessor.CanonicalTail9("0901234567").Should().Be("901234567");
        PhoneHashAccessor.CanonicalTail9("+84 901-234-567").Should().Be("901234567");
        PhoneHashAccessor.CanonicalTail9("12345").Should().BeNull("quá ngắn — không canonicalize được");
        PhoneHashAccessor.CanonicalTail9(null).Should().BeNull();
        PhoneHashAccessor.ComputeHash("12345").Should().BeNull();
    }

    [Fact]
    public async Task T7_Backfill_LegacyNullHashRows()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var c = new Customer(new TenantId(Guid.Empty), "Legacy", "0901234567", null);
        db.Customers.Add(c);
        await db.SaveChangesAsync();

        // Simulate legacy row: null hash bypass hook bằng raw SQL.
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE Customers SET PhoneNumberHash = NULL WHERE Id = {0}", c.Id);
        db.Entry(c).State = Microsoft.EntityFrameworkCore.EntityState.Detached;

        var updated = await VanAn.CoreHub.Infrastructure.Security.CustomerPhoneHashBackfill.RunAsync(db);
        updated.Should().BeGreaterThan(0, "backfill phải vá rows legacy");

        var hash = PhoneHashAccessor.ComputeHash("0901234567");
        var found = await db.Customers.IgnoreQueryFilters()
            .CountAsync(x => x.PhoneNumberHash == hash);
        found.Should().Be(1, "sau backfill row phải lookup được qua hash");
    }

    [Fact]
    public async Task T6_ShortPhone_NullHash_StillSaves()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var c = new Customer(new TenantId(Guid.Empty), "Test", "12345", null);
        db.Customers.Add(c);
        await db.SaveChangesAsync();
        c.PhoneNumberHash.Should().BeNull("phone invalid → null hash, không crash");
    }

    [Fact]
    public async Task T8_Backfill_InvalidPhoneRows_TerminatesWithoutLoop()
    {
        // DPDEFECT resilience follow-up: rows có phone không hash được (<9 digits → ComputeHash null)
        // không bao giờ update được — backfill phải break thay vì loop vô hạn.
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var c = new Customer(new TenantId(Guid.Empty), "ShortPhone", "12345", null);
        db.Customers.Add(c);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE Customers SET PhoneNumberHash = NULL WHERE Id = {0}", c.Id);
        db.Entry(c).State = Microsoft.EntityFrameworkCore.EntityState.Detached;

        // Nếu logic termination sai → test này hang/timeout. Hoàn thành = pass.
        var updated = await VanAn.CoreHub.Infrastructure.Security.CustomerPhoneHashBackfill.RunAsync(db);
        updated.Should().Be(0, "row phone invalid không update được");

        // Row vẫn null hash nhưng không crash/loop.
        var stillNull = await db.Customers.IgnoreQueryFilters()
            .CountAsync(x => x.PhoneNumberHash == null);
        stillNull.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task T9_Backfill_MixedRows_ValidUpdatedInvalidSkipped()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var valid = new Customer(new TenantId(Guid.Empty), "Valid", "0901234567", null);
        var invalid = new Customer(new TenantId(Guid.Empty), "Invalid", "12345", null);
        db.Customers.AddRange(valid, invalid);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("UPDATE Customers SET PhoneNumberHash = NULL");
        db.Entry(valid).State = Microsoft.EntityFrameworkCore.EntityState.Detached;
        db.Entry(invalid).State = Microsoft.EntityFrameworkCore.EntityState.Detached;

        var updated = await VanAn.CoreHub.Infrastructure.Security.CustomerPhoneHashBackfill.RunAsync(db);
        updated.Should().Be(1, "chỉ row valid được vá — invalid skip, không chặn batch");

        var hash = PhoneHashAccessor.ComputeHash("0901234567");
        var found = await db.Customers.IgnoreQueryFilters().CountAsync(x => x.PhoneNumberHash == hash);
        found.Should().Be(1);
    }
}
