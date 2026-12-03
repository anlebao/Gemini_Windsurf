using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Repositories
{
    /// <summary>
    /// Guard Offline-First (RV L0-found bug 2026-12-03): pairing là AllowAnonymous —
    /// ambient TenantId = Guid.Empty → global TenantId query filter ẩn mọi GuardDevice
    /// → pair trên prod luôn 404. GetByIdAsync(id) (pairing overload) PHẢI
    /// IgnoreQueryFilters vì pairing key chính là credential.
    /// Precedent: CustomerRepositoryCrossTenantTests.
    /// </summary>
    public class GuardDeviceRepositoryPairingTests : IDisposable
    {
        private readonly TestContextScope _scope;
        private readonly GuardDeviceRepository _repository;

        public GuardDeviceRepositoryPairingTests()
        {
            _scope = VanAnDbContextTestFactory.Create();
            _repository = new GuardDeviceRepository(
                _scope.Context, NullLogger<GuardDeviceRepository>.Instance);
        }

        public void Dispose() => _scope.Dispose();

        [Fact(DisplayName = "Pairing path: GetByIdAsync finds device when ambient tenant is empty (anonymous)")]
        public async Task GetByIdAsync_PairingPath_FindsDevice_WhenAnonymousTenant()
        {
            var tenantA = new TenantId(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));
            var device = new GuardDevice(tenantA, "Kiosk cổng A", GuardCryptoTestHash("key-1"));
            _ = await _scope.Context.GuardDevices.AddAsync(device);
            _ = await _scope.Context.SaveChangesAsync();

            // Anonymous pairing request — không có tenant claim.
            _scope.TenantProvider!.SetTenant(Guid.Empty);

            var found = await _repository.GetByIdAsync(device.Id);

            _ = found.Should().NotBeNull("pairing phải tìm được device khi anonymous");
            _ = found!.Id.Should().Be(device.Id);
        }

        [Fact(DisplayName = "Pairing path: GetByIdAsync finds device across tenants (pairing key is the credential)")]
        public async Task GetByIdAsync_PairingPath_FindsDevice_AcrossTenants()
        {
            var tenantA = new TenantId(Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb"));
            var device = new GuardDevice(tenantA, "Kiosk cổng B", GuardCryptoTestHash("key-2"));
            _ = await _scope.Context.GuardDevices.AddAsync(device);
            _ = await _scope.Context.SaveChangesAsync();

            // Ambient tenant khác tenant của device — pairing vẫn phải tìm được
            // vì pairing key chính là credential (AllowAnonymous).
            _scope.TenantProvider!.SetTenant(Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"));

            var found = await _repository.GetByIdAsync(device.Id);

            _ = found.Should().NotBeNull("pairing không phụ thuộc ambient tenant");
            _ = found!.TenantId.Value.Should().Be(tenantA.Value);
        }

        [Fact(DisplayName = "Scoped path: GetByIdAsync(id, tenantId) still rejects wrong tenant")]
        public async Task GetByIdAsync_ScopedPath_RejectsWrongTenant()
        {
            var tenantA = new TenantId(Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"));
            var device = new GuardDevice(tenantA, "Kiosk cổng D", GuardCryptoTestHash("key-3"));
            _ = await _scope.Context.GuardDevices.AddAsync(device);
            _ = await _scope.Context.SaveChangesAsync();

            _scope.TenantProvider!.SetTenant(tenantA.Value);

            var wrongTenant = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
            var found = await _repository.GetByIdAsync(device.Id, wrongTenant);

            _ = found.Should().BeNull("overload tenant-scoped phải giữ tenant isolation");
        }

        private static string GuardCryptoTestHash(string key) =>
            VanAn.CoreHub.Services.Guard.GuardCrypto.Hash(key);
    }
}
