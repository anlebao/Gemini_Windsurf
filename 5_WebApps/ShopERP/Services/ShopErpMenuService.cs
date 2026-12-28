using System.Security.Claims;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using VanAn.UI.Platform.Models;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;

namespace VanAn.ShopERP.Services;

/// <summary>
/// Single Source of Truth for the ShopERP sidebar menu.
/// All layouts (MainLayout/NavMenu, AdminLayout, AccountingLayout, EInvoiceLayout)
/// call <see cref="BuildAsync"/> so the SAME role always sees the SAME menu,
/// regardless of which page/layout they navigate to.
/// Merged from the former NavMenu.razor + AdminLayout.razor definitions, plus
/// missing items (Tài chính for Owner/SystemAdmin, Claims/Crawl for SystemAdmin, ...).
/// </summary>
public interface IShopErpMenuService
{
    Task<List<NavigationItem>> BuildAsync(ClaimsPrincipal user);
}

/// <inheritdoc cref="IShopErpMenuService" />
public sealed class ShopErpMenuService : IShopErpMenuService
{
    private readonly ITenantProvider _tenantProvider;
    private readonly IVasFeatureFlagService _featureFlagService;
    private readonly IShopFeatureSettingsService? _shopFeatureSettings;

    // PR2B: optional param — DI injects IShopFeatureSettingsService (registered in Program.cs);
    // null (unit tests) → fail-closed, Priority menu item hidden.
    public ShopErpMenuService(ITenantProvider tenantProvider, IVasFeatureFlagService featureFlagService,
        IShopFeatureSettingsService? shopFeatureSettings = null)
    {
        _tenantProvider = tenantProvider;
        _featureFlagService = featureFlagService;
        _shopFeatureSettings = shopFeatureSettings;
    }

    public async Task<List<NavigationItem>> BuildAsync(ClaimsPrincipal user)
    {
        var items = new List<NavigationItem>();
        if (user.Identity?.IsAuthenticated != true)
        {
            return items;
        }

        var isMasterchef = user.IsInRole("Masterchef");
        var isStaff = user.IsInRole("Staff");
        var isStoreKeeper = user.IsInRole("StoreKeeper");
        var isOwner = user.IsInRole("Owner");
        var isGuard = user.IsInRole("Guard");
        // 2026-10-09 (user directive): 2 role kế toán — kế toán trưởng (3 nhóm), kế toán công nợ (Kế toán subset).
        var isChiefAccountant = user.IsInRole(UserRole.ChiefAccountant.ToString());
        var isDebtAccountant = user.IsInRole(UserRole.DebtAccountant.ToString());
        var isSystemAdmin = user.IsInRole("SystemAdmin");
        // Member-as-User (2026-12-30): thành viên HTX login ShopERP — không phải nhân viên vận hành.
        var isHtxMember = user.IsInRole(UserRole.HtxMember.ToString());
        // Issue #103: When SystemAdmin is impersonating, treat as Owner for menu visibility.
        // Hide platform-admin menus (Hệ thống, CRM Global, Hướng dẫn) and show Owner menus instead.
        if (user.FindFirst("impersonating")?.Value == "true")
        {
            isSystemAdmin = false;
            isOwner = true;
        }

        // Issue #192 (2026-10-15): menu "Thành viên HTX" CHỈ hiển thị khi tenant là Hợp tác xã
        // (Type=HTX — đọc PG source of truth qua IVasFeatureFlagService, pattern P6b).
        bool isHtxTenant = false;
        if (_tenantProvider.HasTenant)
        {
            try
            {
                isHtxTenant = await _featureFlagService.GetTenantTypeAsync(new TenantId(_tenantProvider.TenantId)) == TenantType.HTX;
            }
            catch
            {
                isHtxTenant = false;
            }
        }

        // Home / Sitemap
        items.Add(new() { Title = "Home", Icon = "house-door-fill", Url = isMasterchef ? "/kitchen" : "/sitemap" });

        // Masterchef: Kitchen ONLY
        if (isMasterchef)
        {
            items.Add(new() { Title = "Bếp", Icon = "fire", Url = "/kitchen" });
        }

        // PR2B: Priority_Enabled flag (per-tenant SQLite shop settings) — gate menu item.
        bool priorityOn = false;
        if (_shopFeatureSettings is not null && _tenantProvider.HasTenant)
        {
            try { priorityOn = await _shopFeatureSettings.IsEnabledAsync(_tenantProvider.TenantId, "Priority_Enabled"); }
            catch { priorityOn = false; }
        }

        // Vận hành: Staff, StoreKeeper, Owner
        if (isStaff || isStoreKeeper || isOwner)
        {
            var opsChildren = new List<NavigationItem>
            {
                new() { Title = "POS", Icon = "bag", Url = "/pos" },
                // VS2 (venue-slots): sơ đồ bàn/phòng/ghế — trống/đang dùng/chưa TT
                new() { Title = "Sơ đồ chỗ ngồi", Icon = "grid-3x3", Url = "/pos/tables" },
                // BREAKFAST COMBO BC2: trừ suất combo (quét thẻ) + quản lý gói
                new() { Title = "Combo — Giao suất", Icon = "ticket-perforated", Url = "/pos/combo-redeem" },
                new() { Title = "Combo — Gói đã bán", Icon = "gift", Url = "/pos/combos" },
                // Feature 3 (2026-10-08): đặt lịch nhanh — Owner/StoreKeeper/Staff tạo thay khách
                new() { Title = "Đặt lịch nhanh", Icon = "calendar-plus", Url = "/booking/create" },
                new() { Title = "Bếp", Icon = "fire", Url = "/kitchen" },
                new() { Title = "Đơn hàng", Icon = "list-check", Url = "/orders" },
                // Customer Context CC-W2 (2026-12-02): ngữ cảnh khách tại quầy (SRS §7.2)
                new() { Title = "Khách tại quầy", Icon = "person-badge", Url = "/counter/customer-context" },
            };
            // PR2B: staff Priority Inbox — Owner/Staff only + Priority_Enabled ON
            // (Guard/Masterchef/StoreKeeper không đủ điều kiện phục vụ theo eligibility B6).
            if (priorityOn && (isStaff || isOwner))
            {
                opsChildren.Add(new() { Title = "Priority Inbox", Icon = "star", Url = "/priority/inbox" });
            }
            items.Add(new() { Title = "Vận hành", Icon = "bag-fill", Children = opsChildren });
        }

        // VA-IIE (Sprint B, 2026-10-03): Kiểm kê / Inventory Intelligence — Owner + StoreKeeper + Kế toán trưởng (SRS §2).
        if (isOwner || isStoreKeeper || isChiefAccountant)
        {
            items.Add(new()
            {
                Title = "Kiểm kê", Icon = "clipboard-data",
                Children = new()
                {
                    new() { Title = "Báo cáo ca", Icon = "journal-check", Url = "/inventory/shifts" },
                    new() { Title = "Công thức pha chế", Icon = "cup-hot", Url = "/inventory/recipes" },
                    // Issue #188 bug 3 (2026-10-08): CRUD + nhập/xuất nguyên liệu thủ công (không phụ thuộc seed F&B)
                    new() { Title = "Nguyên liệu", Icon = "box2", Url = "/inventory/ingredients" },
                    // SRS v1.2 W6 tiếp (GĐ2, 2026-10-31): báo cáo NXT từ StockMovement
                    new() { Title = "Nhập Xuất Tồn", Icon = "arrow-left-right", Url = "/inventory/stock-report" },
                    new() { Title = "Tồn kho", Icon = "box-seam", Url = "/inventory/dashboard" },
                    new() { Title = "Cảnh báo", Icon = "bell", Url = "/inventory/alerts" },
                    new() { Title = "Dự báo", Icon = "graph-up-arrow", Url = "/inventory/forecast" },
                }
            });
        }

        // Booking P5 (2026-10-06, SRS v1.1 MVP): Đặt lịch hẹn — Owner + StoreKeeper
        // (queue ops + staff/schedules/availability; QR/commission là tenant ops đặt lịch).
        if (isOwner || isStoreKeeper)
        {
            items.Add(new()
            {
                Title = "Đặt lịch hẹn", Icon = "calendar2-check",
                Children = new()
                {
                    new() { Title = "Hàng đợi đặt lịch", Icon = "inbox", Url = "/booking/queue" },
                    new() { Title = "Ai đang rảnh", Icon = "people", Url = "/booking/availability" },
                    new() { Title = "Lịch hẹn", Icon = "calendar3", Url = "/booking/calendar" },
                    new() { Title = "Nhân viên", Icon = "person-badge", Url = "/booking/staff" },
                    new() { Title = "Lịch làm việc", Icon = "calendar-week", Url = "/booking/schedules" },
                    new() { Title = "Đặt cọc", Icon = "cash-coin", Url = "/booking/deposits" },
                    new() { Title = "Mã QR đặt lịch", Icon = "qr-code", Url = "/booking/qr-channels" },
                    new() { Title = "Hoa hồng CTV", Icon = "cash-stack", Url = "/booking/commission" },
                    // Issue #188 P1 (2026-10-08): UI kích hoạt đặt lịch — bật/tắt + chính sách cọc + hủy + hóa đơn
                    new() { Title = "Cấu hình đặt lịch", Icon = "gear", Url = "/booking/config" },
                    // Fix 2026-10-09 (bug 2): quản lý dịch vụ đặt lịch — tạo offering/category/add-on để gắn staff skills
                    new() { Title = "Dịch vụ đặt lịch", Icon = "grid", Url = "/booking/services" },
                }
            });
        }

        // Sản phẩm: Owner — NAV-UX Đợt 1 P5 (2026-12-13): collapse nhóm 1 con thành link đơn.
        if (isOwner)
        {
            items.Add(new() { Title = "Sản phẩm", Icon = "box-seam", Url = "/products" });
        }

        // Kế Toán: Owner + Kế toán trưởng (đầy đủ) + Kế toán công nợ (subset — ẩn Lịch sử giao dịch,
        // Import Excel, Đóng kỳ kế toán, Sổ HKD, Báo cáo tài chính — user directive 2026-10-09).
        if (isOwner || isChiefAccountant || isDebtAccountant)
        {
            bool fullAccounting = isOwner || isChiefAccountant;
            var accountingChildren = new List<NavigationItem>
            {
                new() { Title = "Kế Toán", Icon = "journal-text", Url = "/accounting" },
            };
            if (fullAccounting)
            {
                accountingChildren.Add(new() { Title = "Lịch Sử Giao Dịch", Icon = "clock-history", Url = "/accounting/history" });
            }

            // NAV-UX Đợt 1 P2 (2026-12-13): gom ~13 phiếu chứng từ phẳng vào sub-group
            // "Phiếu chứng từ" — giữ nguyên thứ tự + gating fullAccounting y hệt.
            var voucherChildren = new List<NavigationItem>
            {
                // 2026-11-01: link nhập liệu trực tiếp (trước chỉ qua Quick Action trên dashboard).
                // AccountingAccess — cả Kế toán công nợ (phiếu thu/chi chứa loại công nợ).
                new() { Title = "Nhập Doanh Thu", Icon = "plus-circle", Url = "/accounting/revenue" },
                new() { Title = "Nhập Chi Phí", Icon = "dash-circle", Url = "/accounting/expenses" },
                // Task PH (Voucher Platform): phiếu chứng từ qua registry (advance/stock-issue/asset-disposal)
                new() { Title = "Chuyển Tiền Nội Bộ", Icon = "arrow-left-right", Url = "/accounting/transfers" },
                new() { Title = "Tạm Ứng / Hoàn Ứng", Icon = "cash-coin", Url = "/vouchers/advance" },
                new() { Title = "Phiếu Xuất Kho", Icon = "box-seam", Url = "/vouchers/stock-issue" },
                new() { Title = "Thanh Lý TSCĐ", Icon = "building-gear", Url = "/vouchers/asset-disposal" },
                // PH2 (2026-11-03): phiếu vay — coverage nghiệp vụ vay/trả nợ vay (311/341)
                new() { Title = "Phiếu Vay Nhận Tiền", Icon = "bank", Url = "/vouchers/loan-in" },
                new() { Title = "Phiếu Trả Nợ Vay", Icon = "bank", Url = "/vouchers/loan-repayment" },
                // PH3 (2026-11-03): khấu hao TSCĐ + ký quỹ/ký cược (generic registry)
                new() { Title = "Phiếu Khấu Hao", Icon = "hourglass-split", Url = "/vouchers/depreciation" },
                new() { Title = "Phiếu Ký Quỹ / Ký Cược", Icon = "shield-lock", Url = "/vouchers/deposit" },
            };
            if (fullAccounting)
            {
                voucherChildren.Add(new() { Title = "Phiếu Hạch Toán (CTGS)", Icon = "receipt", Url = "/accounting/journal-voucher" });
            }
            // SRS v1.2 W6 tiếp (GĐ1, 2026-10-31): phiếu nhập mua — lập/duyệt/ghi sổ/trả hàng
            // (kế toán công nợ cũng được xem + lập draft — duyệt/post gate AccountingFullAccess).
            voucherChildren.Add(new() { Title = "Phiếu Nhập Mua", Icon = "basket", Url = "/accounting/purchase-receipts" });
            accountingChildren.Add(new() { Title = "Phiếu chứng từ", Icon = "journal-plus", Children = voucherChildren });

            // NAV-UX Đợt 1 P2: sub-group "Kỳ & Cấu hình" — số dư/import/rà soát/đóng kỳ/mapping.
            var periodChildren = new List<NavigationItem>
            {
                // NHẬP LIỆU & SỔ SÁCH P3 (2026-10-07): khai báo số dư đầu kỳ (dữ liệu cũ từ Excel)
                new() { Title = "Số Dư Đầu Kỳ", Icon = "flag-fill", Url = "/accounting/opening-balance" },
            };
            if (fullAccounting)
            {
                // NHẬP LIỆU & SỔ SÁCH P4 (2026-10-08): import Excel hàng loạt (xlsx+csv — dry-run 0 lỗi mới lưu)
                periodChildren.Add(new() { Title = "Import Excel", Icon = "file-earmark-arrow-up", Url = "/accounting/import" });
                // TUÂN THỦ PHÁP LÝ P0 (2026-10-16): Rà soát tiền mặt ≥ 20tr (P0.1)
                periodChildren.Add(new() { Title = "Rà Soát Tiền Mặt ≥ 20tr", Icon = "cash-stack", Url = "/accounting/cash-payment-review" });
            }
            periodChildren.Add(new() { Title = "Số Dư Tài Khoản", Icon = "currency-exchange", Url = "/accounting/balance" });
            if (fullAccounting)
            {
                periodChildren.Add(new() { Title = "Đóng Kỳ Kế Toán", Icon = "lock-fill", Url = "/accounting/period-closing" });
                // Quy tắc định khoản — đang được link từ preview trên form thu/chi, bổ sung menu.
                periodChildren.Add(new() { Title = "Quy Tắc Định Khoản", Icon = "diagram-2", Url = "/accounting/mapping-rules" });
            }
            accountingChildren.Add(new() { Title = "Kỳ & Cấu hình", Icon = "calendar2-gear", Children = periodChildren });

            // 2026-10-17 (user directive): nhóm menu con trong "Kế Toán" —
            // 1/ Sổ Sách · 2/ Báo Cáo Tài Chính · 3/ Báo Cáo Quản Trị · 4/ Sổ HKD (tenant HKD).
            if (fullAccounting)
            {
                // 1/ Sổ Sách — Nhật ký chung (P0.2-Đ1) + Sổ Cái + Sổ Chi Tiết (P0.2-Đ2, Mẫu S38-DN)
                accountingChildren.Add(new()
                {
                    Title = "Sổ Sách",
                    Icon = "journal-bookmark",
                    Children =
                    {
                        new() { Title = "Sổ Nhật Ký Chung", Icon = "journal-text", Url = "/accounting/journal" },
                        new() { Title = "Sổ Cái", Icon = "book", Url = "/accounting/ledger" },
                        new() { Title = "Sổ Chi Tiết", Icon = "book-half", Url = "/accounting/sub-ledger" },
                        new() { Title = "Sổ Tiền Mặt", Icon = "cash", Url = "/accounting/cash-book" },
                        new() { Title = "Sổ Ngân Hàng", Icon = "bank", Url = "/accounting/bank-book" },
                    }
                });
            }

            // 3/ Báo Cáo Quản Trị — công nợ 131/331 + tuổi nợ FIFO (THU CHI & CÔNG NỢ MVP).
            // KHÔNG gate fullAccounting: Kế toán công nợ được xem báo cáo công nợ (2026-10-09).
            accountingChildren.Add(new()
            {
                Title = "Báo Cáo Quản Trị",
                Icon = "clipboard2-data",
                Children =
                {
                    new() { Title = "Công Nợ", Icon = "people", Url = "/accounting/cong-no" },
                }
            });

            // Preserve AccountingLayout behavior: HKD tenants see "Sổ HKD", Enterprise tenants see "Báo Cáo Tài Chính"
            if (fullAccounting && _tenantProvider.HasTenant)
            {
                try
                {
                    var isEnterprise = await _featureFlagService.CanAccessVasReportsAsync(new TenantId(_tenantProvider.TenantId));
                    if (isEnterprise)
                    {
                        // 2/ Báo Cáo Tài Chính — chỉ tenant DN/HTX (HTX render B01-HTX/B02-HTX/B09-HTX)
                        accountingChildren.Add(new()
                        {
                            Title = "Báo Cáo Tài Chính",
                            Icon = "bar-chart",
                            Children =
                            {
                                new() { Title = "Báo Cáo Tài Chính", Icon = "bar-chart", Url = "/accounting/financial-reports" },
                            }
                        });
                    }
                    else
                    {
                        // 4/ Sổ HKD — sổ sách/báo cáo riêng cho tenant loại hình Hộ Kinh Doanh (TT 152)
                        accountingChildren.Add(new()
                        {
                            Title = "Sổ HKD",
                            Icon = "book",
                            Children =
                            {
                                new() { Title = "Sổ HKD (TT 152)", Icon = "book", Url = "/accounting/hkd-books" },
                            }
                        });
                    }
                }
                catch
                {
                    // Safe default: HKD is the common case
                    accountingChildren.Add(new()
                    {
                        Title = "Sổ HKD",
                        Icon = "book",
                        Children =
                        {
                            new() { Title = "Sổ HKD (TT 152)", Icon = "book", Url = "/accounting/hkd-books" },
                        }
                    });
                }
            }

            items.Add(new() { Title = "Kế Toán", Icon = "journal-text", Children = accountingChildren });
        }

        // Hóa Đơn Điện Tử: Owner, StoreKeeper, SystemAdmin
        if (isOwner || isStoreKeeper || isSystemAdmin)
        {
            var einvoiceChildren = new List<NavigationItem>
            {
                new() { Title = "Dashboard", Icon = "file-earmark-text", Url = "/einvoice" },
                new() { Title = "Quản Lý Hóa Đơn", Icon = "receipt", Url = "/einvoice/invoices" },
                new() { Title = "Quản Lý Cảnh Báo", Icon = "bell", Url = "/einvoice/alerts" },
                new() { Title = "Health Monitoring", Icon = "heart-pulse", Url = "/einvoice/health" },
            };

            // Provider Config: Owner + SystemAdmin only
            if (isOwner || isSystemAdmin)
            {
                einvoiceChildren.Add(new() { Title = "Quản Lý Provider", Icon = "gear-fill", Url = "/einvoice/providers" });
                einvoiceChildren.Add(new() { Title = "Cấu Hình Provider", Icon = "sliders", Url = "/einvoice/configuration" });
            }

            items.Add(new()
            {
                Title = "Hóa Đơn Điện Tử", Icon = "file-earmark-text",
                Children = einvoiceChildren
            });
        }

        // CRM & Loyalty (per-tenant): Owner
        if (isOwner)
        {
            items.Add(new()
            {
                Title = "CRM & Loyalty", Icon = "award",
                Children = new()
                {
                    new() { Title = "Khách hàng (CRM)", Icon = "people-fill", Url = "/admin/customers" },
                    new() { Title = "Chiến dịch khuyến mãi", Icon = "megaphone-fill", Url = "/admin/promo-campaigns" },
                    new() { Title = "Quản lý Nhiệm vụ", Icon = "trophy-fill", Url = "/admin/missions" },
                    new() { Title = "Đổi điểm (Catalog)", Icon = "gift-fill", Url = "/admin/redemption-catalog" },
                    new() { Title = "Lịch sử đổi điểm", Icon = "clock-history", Url = "/admin/redemption-history" },
                    new() { Title = "Đối soát điểm liên minh", Icon = "arrow-repeat", Url = "/admin/loyalty-reconcile" },
                    // ATRS-9 (Wave 3): dispute queue — RBAC enforce ở vanan-atrs (dispute.* grants)
                    new() { Title = "Khiếu nại khách hàng", Icon = "shield-exclamation", Url = "/admin/disputes" },
                    // ATRS-10 (Wave 5): recovery ops + dashboard — RBAC enforce ở vanan-atrs
                    new() { Title = "Bảng điều hành ATRS", Icon = "speedometer2", Url = "/admin/atrs" },
                    new() { Title = "Yêu cầu khôi phục", Icon = "arrow-counterclockwise", Url = "/admin/recovery" },
                    new() { Title = "Nhật ký bảo mật", Icon = "journal-check", Url = "/admin/atrs-audit" },
                    new() { Title = "Phân quyền ATRS", Icon = "person-lock", Url = "/admin/atrs-roles" },
                    new() { Title = "Chính sách bảo mật", Icon = "shield-lock", Url = "/admin/atrs-policy" },
                    new() { Title = "Quản lý cộng tác viên", Icon = "people-fill", Url = "/community/owner-panel" },
                    // Realtime Platform P5 (2026-09-18): hộp thư tin nhắn chủ shop (Shop chat)
                    new() { Title = "Hộp thư tin nhắn", Icon = "chat-dots-fill", Url = "/community/messages" },
                    new() { Title = "Cấu hình tính năng", Icon = "toggles", Url = "/settings/shop-features" },
                    new() { Title = "Thống kê điểm thưởng", Icon = "bar-chart-fill", Url = "/loyalty/dashboard" },
                }
            });
        }

        // Người dùng & Phân quyền (HR): Owner — NAV-UX Đợt 1 P5 (2026-12-13):
        // rename từ "Quản trị" (dễ nhầm "Hệ thống"/"Cấu hình & thiết lập").
        if (isOwner)
        {
            items.Add(new()
            {
                Title = "Người dùng & Phân quyền", Icon = "shield-lock",
                Children = new()
                {
                    new() { Title = "Quản lý người dùng", Icon = "people-fill", Url = "/admin/users" },
                    new() { Title = "Nhóm quyền", Icon = "person-lock", Url = "/admin/permission-groups" },
                }
            });
        }

        // Membership Infrastructure (2026-09-29): Thành viên HTX — Owner (HTX quyết định kết nạp — SRS §3.1).
        // Issue #192 (2026-10-15): CHỈ hiển thị khi tenant thực sự là Hợp tác xã (Type=HTX).
        // DN/HKD Owner không được thấy menu này (menu phải khớp loại hình tenant).
        if (isOwner && isHtxTenant)
        {
            items.Add(new()
            {
                Title = "Thành viên HTX", Icon = "people",
                Children = new()
                {
                    new() { Title = "Hồ sơ xét duyệt", Icon = "inbox", Url = "/admin/membership" },
                    // Cấu hình HTX: bật HTX + cập nhật phiên bản Điều lệ (consent — SRS §14)
                    new() { Title = "Cấu hình HTX (Điều lệ)", Icon = "file-earmark-text", Url = "/admin/membership/htx-profile" },
                }
            });
        }

        // Notification Hub (2026-10-15): Thông báo — Owner + Kế toán trưởng + SystemAdmin (impersonate có tenant).
        if ((isOwner || isChiefAccountant || isSystemAdmin) && _tenantProvider.HasTenant)
        {
            items.Add(new() { Title = "Thông báo", Icon = "bell", Url = "/notifications" });
        }

        // Tài chính: Owner + Kế toán trưởng + SystemAdmin (user directive 2026-10-09 — thêm ChiefAccountant).
        if (isOwner || isSystemAdmin || isChiefAccountant)
        {
            items.Add(new()
            {
                Title = "Tài chính", Icon = "graph-up-arrow",
                Children = new()
                {
                    new() { Title = "Thông tin tài chính", Icon = "graph-up-arrow", Url = "/financial" },
                    new() { Title = "Hồ sơ doanh nghiệp", Icon = "building-fill-gear", Url = "/admin/business-profile" },
                    // Phí nền tảng P7: ví credit + nạp VietQR (tenant-facing, any role có tenant).
                    new() { Title = "Ví phí nền tảng", Icon = "wallet2", Url = "/wallet/phi-nen-tang" },
                }
            });
        }

        // Cấu hình & thiết lập (2026-10-19 — user directive #195): Owner + SystemAdmin.
        // Con "Cấu hình trạng thái đơn hàng" chỉ SystemAdmin (trang policy = SystemAdmin).
        if (isOwner || isSystemAdmin)
        {
            var configChildren = new List<NavigationItem>
            {
                new() { Title = "Cấu hình tính năng Shop", Icon = "toggles", Url = "/settings/shop-features" },
                // VS3 (venue-slots): registry bàn/phòng/ghế — admin CRUD /settings/slots.
                new() { Title = "Chỗ ngồi (bàn/phòng)", Icon = "grid-3x3", Url = "/settings/slots" },
                // Task AI-P10: tenant tự quản trợ lý AI (SRS P2) — flag-gated bên trong trang.
                new() { Title = "Trợ lý AI (Tenant AI)", Icon = "robot", Url = "/admin/tenant-ai" },
                // UNIVERSAL AI ASSISTANT W1: link/QR phân phối trợ lý ra kênh ngoài.
                new() { Title = "AI Link & QR", Icon = "qr-code", Url = "/settings/ai-assistant" },
                // A5: quản lý camera giữ xe (Owner — trang policy OwnerOnly).
                new() { Title = "Camera giữ xe", Icon = "camera-video", Url = "/parking/cameras" },
            };
            // F1 (QC 2026-12): Priority settings page tồn tại nhưng không có nav link —
            // owner phải gõ URL tay. Gate cùng Priority_Enabled như inbox.
            if (priorityOn)
            {
                configChildren.Add(new() { Title = "Priority VIP", Icon = "star", Url = "/settings/priority" });
            }
            // BCT Compliance G2: hồ sơ pháp lý TMĐT — chỉ Owner có tenant (SystemAdmin chưa impersonate không có tenant và không nằm trong AllowedRoles).
            if (isOwner && _tenantProvider.HasTenant)
            {
                configChildren.Add(new() { Title = "Hồ sơ TMĐT", Icon = "file-earmark-check", Url = "/settings/tmdt-profile" });
            }
            if (isSystemAdmin)
            {
                configChildren.Add(new() { Title = "Cấu hình trạng thái đơn hàng", Icon = "diagram-3", Url = "/admin/order-flow" });
                // task_i5_platform_ai_migration P3: Platform AI (concierge sàn) — pseudo-tenant PlatformTenant.
                configChildren.Add(new() { Title = "Trợ lý AI sàn (Platform AI)", Icon = "robot", Url = "/admin/platform-ai" });
                // VOICE SERVICE C3: kill-switch + open calling per tenant (SystemAdmin).
                configChildren.Add(new() { Title = "Gọi thoại (Voice)", Icon = "telephone", Url = "/admin/voice" });
                // Phí nền tảng P6: rate card management (SystemAdmin — trang policy = SystemAdmin).
                configChildren.Add(new() { Title = "Phí nền tảng — Rate Card", Icon = "speedometer2", Url = "/admin/metering/rate-cards" });
                configChildren.Add(new() { Title = "Phí nền tảng — Top-up", Icon = "qr-code-scan", Url = "/admin/metering/topups" });
                // Tra soát số liệu kế toán P4 (SRS v1.1 — G9 SystemAdmin).
                configChildren.Add(new() { Title = "Tra soát số liệu kế toán", Icon = "clipboard2-check", Url = "/admin/reconcile" });
                // Digital Twin portal (EOM-X5): nginx /twin/ static site — SystemAdmin only.
                configChildren.Add(new() { Title = "Operating Model (Digital Twin)", Icon = "diagram-2", Url = "/twin/" });
            }
            items.Add(new()
            {
                Title = "Cấu hình & thiết lập", Icon = "gear-fill",
                Children = configChildren
            });
        }

        // Hệ thống: SystemAdmin only
        if (isSystemAdmin)
        {
            items.Add(new()
            {
                Title = "Hệ thống", Icon = "server",
                Children = new()
                {
                    new() { Title = "Tenants", Icon = "building", Url = "/admin/tenants" },
                    // 2026-10-02 (Luồng 2 — user directive): quản lý thành viên HTX (SystemAdmin add tenant/nâng cấp CTV)
                    new() { Title = "Thành viên HTX", Icon = "people", Url = "/admin/membership/members" },
                    // CEE CE-1.1 (2026-12-20): sổ vốn góp + roster quản trị HTX (ghi hộ trong pilot).
                    new() { Title = "Sổ vốn góp HTX", Icon = "cash-stack", Url = "/admin/htx/capital" },
                    new() { Title = "Quản trị HTX", Icon = "diagram-3", Url = "/admin/htx/governance" },
                    new() { Title = "Nghị quyết phân phối HTX", Icon = "clipboard-check", Url = "/admin/htx/resolutions" },
                    new() { Title = "Phân loại giao dịch HTX", Icon = "tags", Url = "/admin/htx/classification" },
                    new() { Title = "Báo cáo Patronage HTX", Icon = "pie-chart", Url = "/admin/patronage" },
                    new() { Title = "Quỹ chung HTX", Icon = "safe", Url = "/admin/htx/fund" },
                    // CEE CE-3.1 (2026-12-08): sổ thu/chi + distribution runs (proposal, chưa chi)
                    new() { Title = "Phân phối HTX", Icon = "cash-coin", Url = "/admin/htx/distributions" },
                    new() { Title = "Kho văn bản mẫu", Icon = "file-earmark-richtext", Url = "/admin/documents" },
                    new() { Title = "Hàng đợi Claim", Icon = "shield-check", Url = "/admin/claims" },
                    new() { Title = "Kích hoạt Crawl", Icon = "download", Url = "/admin/crawl-trigger" },
                    new() { Title = "Tenant Registrations", Icon = "person-plus", Url = "/admin/tenant-registrations" },
                    new() { Title = "Partner Networks", Icon = "diagram-3", Url = "/admin/partner-networks" },
                    new() { Title = "ShopERP Instances", Icon = "hdd-network", Url = "/admin/shop-instances" },
                    // Edge-Cell S2-9 (2026-12-06): cell fleet registry — danh sách cell + toggle + health badge
                    new() { Title = "Edge Cells", Icon = "broadcast-pin", Url = "/admin/cells" },
                    new() { Title = "KhachLink Instances", Icon = "grid", Url = "/admin/khachlink-instances" },
                    // W2-5 (FR-V1): feature visibility matrix — instance navflags + tenant flagship toggles
                    new() { Title = "Feature Visibility", Icon = "eye", Url = "/admin/feature-visibility" },
                    new() { Title = "Tenant Domains", Icon = "globe", Url = "/admin/domains" },
                    new() { Title = "Người dùng", Icon = "people", Url = "/admin/users" },
                    new() { Title = "Nhóm quyền", Icon = "person-lock", Url = "/admin/permission-groups" },
                    new() { Title = "Nhật Ký Audit", Icon = "shield-check", Url = "/admin/audit-trail" },
                    new() { Title = "Background Services", Icon = "arrow-clockwise", Url = "/admin/background-services" },
                }
            });
        }

        // OCR Onboarding (2026-10-26 user directive): root-level item — sysadmin thao tác
        // chính trên mobile, cần truy cập TRỰC TIẾP page riêng (tách khỏi /admin/tenants).
        if (isSystemAdmin)
        {
            items.Add(new()
            {
                Title = "Onboarding OCR", Icon = "camera",
                Url = "/admin/onboarding-ocr"
            });
        }

        // CRM & Loyalty (Cross-tenant): SystemAdmin only
        if (isSystemAdmin)
        {
            items.Add(new()
            {
                Title = "CRM & Loyalty (Global)", Icon = "award",
                Children = new()
                {
                    new() { Title = "Cross-Tenant Overview", Icon = "globe", Url = "/admin/customers-global" },
                    new() { Title = "Khách hàng (CRM)", Icon = "people-fill", Url = "/admin/customers" },
                    new() { Title = "Chiến dịch khuyến mãi", Icon = "megaphone-fill", Url = "/admin/promo-campaigns" },
                    new() { Title = "Push Campaigns", Icon = "bell-fill", Url = "/admin/push-campaigns" },
                    new() { Title = "Khuyến mãi (Social)", Icon = "megaphone", Url = "/admin/campaigns" },
                    new() { Title = "Quản lý Nhiệm vụ", Icon = "trophy-fill", Url = "/admin/missions" },
                    new() { Title = "Đổi điểm (Catalog)", Icon = "gift", Url = "/admin/redemption-catalog" },
                    new() { Title = "Catalog Global", Icon = "globe2", Url = "/admin/global-redemption-catalog" },
                    new() { Title = "Lịch sử đổi điểm", Icon = "clock-history", Url = "/admin/redemption-history" },
                    new() { Title = "Loyalty Alliance Config", Icon = "award-fill", Url = "/admin/loyalty-config" },
                    new() { Title = "Đối soát điểm liên minh", Icon = "arrow-repeat", Url = "/admin/loyalty-reconcile" },
                    // ATRS-9 (Wave 3): dispute queue — RBAC enforce ở vanan-atrs (dispute.* grants)
                    new() { Title = "Khiếu nại khách hàng", Icon = "shield-exclamation", Url = "/admin/disputes" },
                    // ATRS-10 (Wave 5): recovery ops + dashboard — RBAC enforce ở vanan-atrs
                    new() { Title = "Bảng điều hành ATRS", Icon = "speedometer2", Url = "/admin/atrs" },
                    new() { Title = "Yêu cầu khôi phục", Icon = "arrow-counterclockwise", Url = "/admin/recovery" },
                    new() { Title = "Nhật ký bảo mật", Icon = "journal-check", Url = "/admin/atrs-audit" },
                    new() { Title = "Phân quyền ATRS", Icon = "person-lock", Url = "/admin/atrs-roles" },
                    new() { Title = "Chính sách bảo mật", Icon = "shield-lock", Url = "/admin/atrs-policy" },
                    new() { Title = "Thống kê điểm thưởng", Icon = "bar-chart-fill", Url = "/loyalty/dashboard" },
                }
            });
        }

        // Cộng tác viên: SystemAdmin only
        if (isSystemAdmin)
        {
            items.Add(new()
            {
                Title = "Cộng tác viên", Icon = "people-fill",
                Children = new()
                {
                    new() { Title = "Quản lý CTV", Icon = "people-fill", Url = "/admin/community/admin-panel" },
                    new() { Title = "Fraud Review", Icon = "shield-exclamation", Url = "/admin/community/fraud-flags" },
                    new() { Title = "Fraud Stats", Icon = "graph-up-arrow", Url = "/admin/community/fraud-stats" },
                    new() { Title = "Device Registrations", Icon = "phone-vibrate", Url = "/admin/device-registrations" },
                    new() { Title = "Cấu hình tính năng", Icon = "toggles", Url = "/settings/shop-features" },
                    new() { Title = "Xác minh SMS", Icon = "phone", Url = "/admin/collaborator-verification" },
                    new() { Title = "Quỹ Cộng Đồng", Icon = "piggy-bank", Url = "/admin/community-fund" },
                    new() { Title = "Lịch sử Settlement", Icon = "cash-coin", Url = "/admin/settlements" },
                    new() { Title = "Duyệt rút tiền", Icon = "bank", Url = "/admin/withdrawals" },
                    new() { Title = "Khấu trừ TNCN", Icon = "percent", Url = "/admin/tncn-withholding" },
                    new() { Title = "Nghĩa vụ chứng từ (A2)", Icon = "file-earmark-check", Url = "/admin/compliance/invoice-obligations" },
                }
            });
        }

        // Thương mại: SystemAdmin only
        if (isSystemAdmin)
        {
            items.Add(new()
            {
                Title = "Thương mại", Icon = "shop",
                Children = new()
                {
                    new() { Title = "Commerce Mode", Icon = "toggle2-on", Url = "/admin/commerce-mode" },
                    new() { Title = "Referral Configs", Icon = "diagram-3", Url = "/admin/product-referral-configs" },
                    new() { Title = "Giá Vốn SP", Icon = "tag", Url = "/admin/product-cost-prices" },
                    new() { Title = "VALCN v2.0 Features", Icon = "toggles", Url = "/admin/valcn-features" },
                    new() { Title = "Sản phẩm nổi bật", Icon = "star", Url = "/admin/featured-products" },
                    new() { Title = "Reseller Kế toán", Icon = "receipt", Url = "/admin/reseller-accounting-reconciliation" },
                }
            });
        }

        // Infrastructure: SystemAdmin only
        if (isSystemAdmin)
        {
            items.Add(new()
            {
                Title = "Infrastructure", Icon = "hdd-stack",
                Children = new()
                {
                    new() { Title = "Network Dashboard", Icon = "graph-up", Url = "/admin/network-dashboard" },
                    new() { Title = "Lưu trữ ảnh R2", Icon = "cloud-arrow-down", Url = "/admin/r2-storage" },
                    new() { Title = "Cài đặt OCR", Icon = "camera", Url = "/admin/ocr-settings" },
                    new() { Title = "Cấu hình KhachLink", Icon = "sliders2-vertical", Url = "/admin/khachlink-home-settings" },
                }
            });
        }

        // Hướng dẫn: SystemAdmin only
        if (isSystemAdmin)
        {
            items.Add(new()
            {
                Title = "Hướng dẫn", Icon = "book",
                Children = new()
                {
                    new() { Title = "KhachLink Multi-Profile", Icon = "grid", Url = "guides/KhachLink_Multi_Profile_Usage_Guide.html" },
                    new() { Title = "CRM & Loyalty", Icon = "award", Url = "guides/CRM_Loyalty_Guide.html" },
                    new() { Title = "VALCN v2.0 Platform", Icon = "toggles", Url = "guides/VALCN_V2_Platform_User_Guide.html" },
                    new() { Title = "Community Commerce", Icon = "people-fill", Url = "guides/community-commerce/README.html" },
                    // 2026-10-07: guides kế toán + đặt lịch hẹn (HTML trong wwwroot/guides — deploy qua CD)
                    new() { Title = "Hướng dẫn kế toán", Icon = "journal-text", Url = "guides/Accounting_Guide.html" },
                    new() { Title = "Hướng dẫn đặt lịch hẹn", Icon = "calendar2-check", Url = "guides/Booking_Guide.html" },
                }
            });
        }

        // Guard: Guard role only
        if (isGuard)
        {
            items.Add(new()
            {
                Title = "Guard", Icon = "shield-check",
                Children = new()
                {
                    new() { Title = "Quét QR Guard", Icon = "qr-code-scan", Url = "/guard/scan" },
                }
            });
        }

        // Member-as-User (2026-12-30): HtxMember CHỈ thấy "HTX của tôi" — ẩn toàn bộ
        // POS/kho/kế toán (các section trên đều gate theo Staff/StoreKeeper/Owner/SystemAdmin).
        if (isHtxMember)
        {
            items.Add(new() { Title = "HTX của tôi", Icon = "people-fill", Url = "/htx/me" });
        }

        // Logout: visible to all authenticated users
        items.Add(new() { Title = "Đăng xuất", Icon = "box-arrow-right", Url = "/Logout" });

        return items;
    }
}
