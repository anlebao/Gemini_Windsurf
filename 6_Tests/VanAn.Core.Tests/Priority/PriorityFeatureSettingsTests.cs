using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Gateway.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR1D TDD — Priority_Enabled feature flag on ShopFeatureSettings (T13–T20).
/// DTO coalesce, upsert round-trip, IsEnabledAsync, up/down sync payload compat,
/// and round-trip preservation (unrelated saves must never reset the flag).
/// </summary>
public class PriorityFeatureSettingsTests
{
    private static readonly Guid TenantA = Guid.Parse("70000000-0000-0000-0000-0000000000a1");

    private static (TestContextScope Scope, ShopFeatureSettingsService Service) CreateService()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var service = new ShopFeatureSettingsService(
            scope.Context, NullLogger<ShopFeatureSettingsService>.Instance, outboxRepository: null);
        return (scope, service);
    }

    [Fact(DisplayName = "T13: default DTO coalesces missing/legacy Priority_Enabled to false")]
    public async Task T13_DefaultDto_FlagFalse()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            var dto = await sut.GetSettingsAsync(TenantA);

            dto.Priority_Enabled.Should().BeFalse("tenant without row → pilot off");
        }
    }

    [Fact(DisplayName = "T14: UpdateSettingsAsync persists Priority_Enabled=true")]
    public async Task T14_Upsert_PersistsFlagTrue()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            var saved = await sut.UpdateSettingsAsync(TenantA,
                new ShopFeatureSettingsDto { Priority_Enabled = true });

            saved.Priority_Enabled.Should().BeTrue();

            scope.Context.ChangeTracker.Clear();
            var entity = await scope.Context.ShopFeatureSettings
                .IgnoreQueryFilters()
                .FirstAsync(s => s.TenantId == new TenantId(TenantA));
            entity.Priority_Enabled.Should().BeTrue();
        }
    }

    [Fact(DisplayName = "T15: entity with null Priority_Enabled (legacy row) coalesces to false in DTO")]
    public async Task T15_LegacyNullEntity_CoalescesFalse()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            // Seed a legacy row without touching Priority_Enabled (stays null).
            var entity = new ShopFeatureSettingsEntity(new TenantId(TenantA));
            scope.Context.ShopFeatureSettings.Add(entity);
            await scope.Context.SaveChangesAsync();
            entity.Priority_Enabled.Should().BeNull("legacy rows carry null");

            var dto = await sut.GetSettingsAsync(TenantA);

            dto.Priority_Enabled.Should().BeFalse("null must coalesce to false, never true");
        }
    }

    [Fact(DisplayName = "T16: IsEnabledAsync resolves Priority_Enabled both ways")]
    public async Task T16_IsEnabled_PriorityFlag()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            (await sut.IsEnabledAsync(TenantA, nameof(ShopFeatureSettingsDto.Priority_Enabled)))
                .Should().BeFalse("default off");

            await sut.UpdateSettingsAsync(TenantA, new ShopFeatureSettingsDto { Priority_Enabled = true });

            (await sut.IsEnabledAsync(TenantA, nameof(ShopFeatureSettingsDto.Priority_Enabled)))
                .Should().BeTrue();

            await sut.UpdateSettingsAsync(TenantA, new ShopFeatureSettingsDto { Priority_Enabled = false });

            (await sut.IsEnabledAsync(TenantA, nameof(ShopFeatureSettingsDto.Priority_Enabled)))
                .Should().BeFalse();
        }
    }

    [Fact(DisplayName = "T17: see TenantSyncSubscriberFeatureSettingsTests.PriorityFlag_DownSync_AppliesToSqlite")]
    public void T17_DownSync_SeeSubscriberTests()
    {
        // Covered in 6_Tests/VanAn.Core.Tests/Services/TenantSyncSubscriberFeatureSettingsTests.cs
        true.Should().BeTrue();
    }

    [Fact(DisplayName = "T18: up-sync payload carrying Priority_Enabled=true upserts PG without losing the flag")]
    public async Task T18_UpSync_PayloadRoundTrip()
    {
        var (scope, settingsService) = CreateService();
        using (scope)
        {
            var services = new ServiceCollection();
            services.AddSingleton<IVanAnDbContext>(scope.Context);
            services.AddSingleton<IShopFeatureSettingsService>(settingsService);
            services.AddSingleton<ITenantProvider>(scope.TenantProvider!);
            services.AddLogging();
            var sp = services.BuildServiceProvider();

            var subscriber = new DataSyncSubscriber(
                sp, new ConfigurationBuilder().Build(), NullLogger<DataSyncSubscriber>.Instance);

            var payload = JsonDocument.Parse(JsonSerializer.Serialize(new
            {
                tenantId = TenantA,
                settings = new ShopFeatureSettingsDto { Priority_Enabled = true, Voice_Note_Enabled = true }
            }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

            await subscriber.SyncShopFeatureSettingsAsync(payload.RootElement, sp, CancellationToken.None);

            var entity = await scope.Context.ShopFeatureSettings
                .IgnoreQueryFilters()
                .FirstAsync(s => s.TenantId == new TenantId(TenantA));
            entity.Priority_Enabled.Should().BeTrue("up-sync payload must not lose Priority_Enabled");
            entity.Voice_Note_Enabled.Should().BeTrue();
        }
    }

    [Fact(DisplayName = "T19: old payload missing the property still deserializes + upserts with flag=false")]
    public async Task T19_OldPayload_MissingProperty_FlagFalse()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            // Simulate a pre-PR1D payload: serialized without Priority_Enabled at all.
            const string oldPayloadJson = """{"qr_TableNumber_Enabled":false,"kitchen_Workflow_Enabled":true,"voice_Note_Enabled":true,"loyalty_Program_Enabled":true,"accounting_Sync_Enabled":true,"eInvoice_Auto_Export_Enabled":false,"vaT_Display_Enabled":true,"price_Validation_Enabled":false,"pollingIntervalSeconds":15}""";
            var dto = JsonSerializer.Deserialize<ShopFeatureSettingsDto>(
                oldPayloadJson, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

            dto.Should().NotBeNull();
            dto!.Priority_Enabled.Should().BeFalse("missing property → coalesce false");

            var act = () => sut.UpsertSyncedSettingsAsync(TenantA, dto);
            await act.Should().NotThrowAsync();

            var entity = await scope.Context.ShopFeatureSettings
                .IgnoreQueryFilters()
                .FirstAsync(s => s.TenantId == new TenantId(TenantA));
            entity.Voice_Note_Enabled.Should().BeTrue("other flags from old payload still apply");
        }
    }

    [Fact(DisplayName = "T20: saving unrelated toggles must NOT reset Priority_Enabled (round-trip preservation)")]
    public async Task T20_UnrelatedSave_PreservesFlag()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            // 1. Tenant turns the pilot ON.
            await sut.UpdateSettingsAsync(TenantA, new ShopFeatureSettingsDto { Priority_Enabled = true });

            // 2. UI round-trip: owner later flips an unrelated toggle. The DTO carries the
            //    previously loaded flag back — same guarantee as the livestream pattern.
            var current = await sut.GetSettingsAsync(TenantA);
            current.Priority_Enabled.Should().BeTrue("GET must round-trip the flag so saves carry it back");

            current.Voice_Note_Enabled = true;
            var saved = await sut.UpdateSettingsAsync(TenantA, current);

            saved.Priority_Enabled.Should().BeTrue();
            scope.Context.ChangeTracker.Clear();
            var entity = await scope.Context.ShopFeatureSettings
                .IgnoreQueryFilters()
                .FirstAsync(s => s.TenantId == new TenantId(TenantA));
            entity.Priority_Enabled.Should().BeTrue("unrelated toggle save must never reset the flag");
        }
    }

    [Fact(DisplayName = "T20b: UpdateToggles called WITHOUT the priority param preserves the stored value (null = preserve)")]
    public async Task T20b_UpdateTogglesNullParam_Preserves()
    {
        var (scope, sut) = CreateService();
        using (scope)
        {
            await sut.UpdateSettingsAsync(TenantA, new ShopFeatureSettingsDto { Priority_Enabled = true });
            var entity = await scope.Context.ShopFeatureSettings
                .IgnoreQueryFilters()
                .FirstAsync(s => s.TenantId == new TenantId(TenantA));

            // Legacy call site: all positional args, priorityEnabled omitted → null → preserve.
            entity.UpdateToggles(
                qrTableNumber: true,
                kitchenWorkflow: true,
                voiceNote: true,
                loyaltyProgram: true,
                accountingSync: true,
                einvoiceAutoExport: false);
            await scope.Context.SaveChangesAsync();

            entity.Priority_Enabled.Should().BeTrue("omitting the optional param must preserve, never reset");
        }
    }
}
