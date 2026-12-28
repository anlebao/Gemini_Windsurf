using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Infrastructure;
using VanAn.ShopERP.Services;
using DemoUser = VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;
using TenantStatus = VanAn.Shared.Domain.Aggregates.TenantAggregate.TenantStatus;

namespace VanAn.ShopERP.Components.Pages.Admin
{
    public partial class UserManagement : ComponentBase
    {
        private List<DemoUser> _users = new();
        // PR-D: id nhân viên được gán phục vụ VIP của tenant hiện tại (phân luồng cứng).
        private HashSet<Guid> _vipStaffIds = new();
        private bool _isLoading = true;
        private bool _isSaving = false;
        private bool _showCreateModal = false;
        private bool _showDeactivateModal = false;
        private bool _showRoleModal = false;
        private DemoUser? _selectedUser;
        private string _alertMessage = string.Empty;
        private string _alertType = "info";
        private UserRole _roleToAssign = UserRole.Staff;
        private readonly CreateUserForm _createForm = new();
        private bool _isSystemAdmin = false;
        private Dictionary<Guid, string> _tenantNames = new();
        private List<TenantApiDto> _allTenants = new();

        [Inject] private TenantApiClient TenantApi { get; set; } = default!;

        protected override async Task OnInitializedAsync()
        {
            // Bug 1: Check if current user is SystemAdmin (for role restriction in create form)
            try
            {
                var authState = await AuthStateProvider.GetAuthenticationStateAsync();
                _isSystemAdmin = authState.User.IsInRole("SystemAdmin");
            }
            catch { /* AuthStateProvider not available */ }

            // Fix 2026-10-09 (bug: combo tenant chỉ 5-6 tenant cũ): tenant selector phải đọc
            // PG (source of truth — Option C) qua Gateway admin API, KHÔNG đọc SQLite mirror
            // (TenantSyncSubscriber chỉ sync 5 tenant cũ). Lọc tenants ĐÃ VERIFY (Status != Pending).
            if (DbContext != null)
            {
                try
                {
                    var all = await TenantApi.ListAllAsync();
                    _allTenants = all
                        .Where(t => t.Status != TenantStatus.Pending)
                        .OrderBy(t => t.Name)
                        .ToList();
                    _tenantNames = _allTenants.ToDictionary(t => t.Id, t => t.Name);
                    Logger.LogInformation("UserManagement: loaded {Count} verified tenants from Gateway PG", _allTenants.Count);
                }
                catch (Exception ex)
                {
                    Logger.LogWarning(ex, "Failed to load tenants from Gateway — fallback SQLite mirror");
                    var local = await DbContext.Tenants.ToListAsync();
                    _allTenants = local.Select(t => new TenantApiDto { Id = t.Id.Value, Name = t.Name }).ToList();
                    _tenantNames = _allTenants.ToDictionary(t => t.Id, t => t.Name);
                }
            }

            // SystemAdmin: default EMPTY — no data loaded until filter selected
            // Non-SystemAdmin: load own tenant users immediately
            if (!_isSystemAdmin)
            {
                await LoadUsers();
            }
        }

        private async Task LoadUsers()
        {
            _isLoading = true;
            try
            {
                // Bug 3: Sysadmin without impersonation sees ALL users.
                // Sysadmin with impersonation (TenantProvider.TenantId set) sees only that tenant's users.
                // Non-sysadmin always has TenantProvider.TenantId set.
                if (_isSystemAdmin && TenantProvider.TenantId == Guid.Empty)
                {
                    // Sysadmin not impersonating — list all users across all tenants
                    _users = await DbContext.Users
                        .OrderBy(u => u.DisplayName)
                        .ToListAsync();
                }
                else
                {
                    var tenantId = GetTenantId();
                    _users = (await UserService.ListUsersAsync(tenantId)).ToList();
                }
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Failed to load users");
                ShowAlert("Không thể tải danh sách người dùng.", "error");
            }
            finally
            {
                _isLoading = false;
            }

            // PR-D: load vip staff ids — fail-open rỗng (toggle hiện trạng thái off).
            try
            {
                var tid = TenantProvider.TenantId;
                if (tid != Guid.Empty)
                    _vipStaffIds = (await VipStaff.GetVipStaffIdsAsync(tid, CancellationToken.None)).ToHashSet();
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "UserManagement: vip staff ids load failed");
            }
        }

        /// <summary>PR-D: owner toggle nhân viên phục vụ VIP — idempotent server-side.</summary>
        private async Task ToggleVipStaffAsync(DemoUser user)
        {
            var tid = TenantProvider.TenantId;
            if (tid == Guid.Empty) return;
            try
            {
                var auth = await AuthStateProvider.GetAuthenticationStateAsync();
                Guid.TryParse(auth.User.FindFirst("sub")?.Value
                    ?? auth.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var actorId);
                if (actorId == Guid.Empty) actorId = user.Id; // fallback an toàn — audit không block action

                if (_vipStaffIds.Contains(user.Id))
                {
                    if (await VipStaff.UnassignAsync(tid, user.Id, CancellationToken.None))
                        _vipStaffIds.Remove(user.Id);
                }
                else
                {
                    await VipStaff.AssignAsync(tid, user.Id, actorId, CancellationToken.None);
                    // false = đã active sẵn (idempotent) — UI vẫn show on đúng trạng thái.
                    _vipStaffIds.Add(user.Id);
                }
                StateHasChanged();
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Toggle VIP staff failed for {UserId}", user.Id);
                ShowAlert("Không đổi được trạng thái VIP. Thử lại.", "error");
            }
        }

        private async Task OnFilterChanged(string filterValue)
        {
            if (filterValue == "EMPTY")
            {
                _users = new List<DemoUser>();
                StateHasChanged();
                return;
            }
            // "ALL" or specific tenant — load data
            await LoadUsers();
            StateHasChanged();
        }

        private void OpenCreateModal()
        {
            _createForm.Reset();
            _showCreateModal = true;
        }

        private void CloseCreateModal()
        {
            _showCreateModal = false;
        }

        private async Task HandleCreateSubmit()
        {
            if (string.IsNullOrWhiteSpace(_createForm.Username)
                || string.IsNullOrWhiteSpace(_createForm.Password)
                || string.IsNullOrWhiteSpace(_createForm.DisplayName))
            {
                ShowAlert("Vui lòng điền đầy đủ các trường bắt buộc.", "error");
                return;
            }

            _isSaving = true;
            try
            {
                // Bug 2: SystemAdmin can select target tenant; Owner uses own tenant
                var tenantId = _isSystemAdmin && _createForm.TenantId != Guid.Empty
                    ? new TenantId(_createForm.TenantId)
                    : GetTenantId();
                await UserService.CreateUserAsync(
                    tenantId,
                    _createForm.Username,
                    _createForm.Password,
                    _createForm.DisplayName,
                    _createForm.Role);
                ShowAlert("Người dùng đã được tạo thành công.", "success");
                CloseCreateModal();
                await LoadUsers();
            }
            catch (InvalidOperationException ex)
            {
                ShowAlert(ex.Message, "error");
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Failed to create user");
                ShowAlert("Không thể tạo người dùng.", "error");
            }
            finally
            {
                _isSaving = false;
            }
        }

        private void OpenDeactivateModal(DemoUser user)
        {
            _selectedUser = user;
            _showDeactivateModal = true;
        }

        private void CloseDeactivateModal()
        {
            _showDeactivateModal = false;
            _selectedUser = null;
        }

        private async Task ConfirmDeactivate()
        {
            if (_selectedUser is null) return;
            _isSaving = true;
            try
            {
                await UserService.DeactivateUserAsync(_selectedUser.Id, GetTenantId());
                ShowAlert("Người dùng đã bị vô hiệu hoá.", "success");
                CloseDeactivateModal();
                await LoadUsers();
            }
            catch (InvalidOperationException ex)
            {
                ShowAlert(ex.Message, "error");
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Failed to deactivate user");
                ShowAlert("Không thể vô hiệu hoá người dùng.", "error");
            }
            finally
            {
                _isSaving = false;
            }
        }

        private async Task ReactivateUser(DemoUser user)
        {
            _isSaving = true;
            try
            {
                await UserService.ReactivateUserAsync(user.Id, GetTenantId());
                ShowAlert("Người dùng đã được kích hoạt.", "success");
                await LoadUsers();
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Failed to reactivate user");
                ShowAlert("Không thể kích hoạt người dùng.", "error");
            }
            finally
            {
                _isSaving = false;
            }
        }

        private void OpenRoleModal(DemoUser user)
        {
            _selectedUser = user;
            _roleToAssign = UserRole.Staff;
            _showRoleModal = true;
        }

        private void CloseRoleModal()
        {
            _showRoleModal = false;
            _selectedUser = null;
        }

        private async Task ConfirmAssignRole()
        {
            if (_selectedUser is null) return;
            _isSaving = true;
            try
            {
                await RoleService.AssignRoleToUserAsync(_selectedUser.Id, GetTenantId(), _roleToAssign);
                ShowAlert("Vai trò đã được gán.", "success");
                CloseRoleModal();
                await LoadUsers();
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Failed to assign role");
                ShowAlert("Không thể gán vai trò.", "error");
            }
            finally
            {
                _isSaving = false;
            }
        }

        private void ShowAlert(string message, string type)
        {
            _alertMessage = message;
            _alertType = type;
        }

        private TenantId GetTenantId()
        {
            // Bug 3: No hardcoded fallback. Use TenantProvider.TenantId (set via impersonation for sysadmin).
            // If Guid.Empty, the caller should handle the "no tenant selected" case.
            return new TenantId(TenantProvider.TenantId);
        }

        private class CreateUserForm
        {
            public string Username { get; set; } = string.Empty;
            public string Password { get; set; } = string.Empty;
            public string DisplayName { get; set; } = string.Empty;
            public UserRole Role { get; set; } = UserRole.Staff;
            public Guid TenantId { get; set; } = Guid.Empty;

            public void Reset()
            {
                Username = string.Empty;
                Password = string.Empty;
                DisplayName = string.Empty;
                Role = UserRole.Staff;
                TenantId = Guid.Empty;
            }
        }
    }
}
