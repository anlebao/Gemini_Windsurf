using Xunit;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace VanAn.Architecture.Tests;

/// <summary>
/// PR6 plan risk mitigation (audit gap M8): priority mechanism toggle resolution phải đi
/// qua IPriorityMechanismGate DUY NHẤT — cấm đọc trực tiếp SystemSetting keys
/// "Priority:Global:{Mechanism}:Enabled" hoặc tenant toggle columns
/// "Priority_{Mechanism}_Enabled" trong priority flow code (controllers/services/jobs).
///
/// Drift risk: dev mới thêm mechanism check bằng cách query SystemSetting trực tiếp →
/// cache TTL + 2-level AND semantics bị bypass → kill-switch không còn đáng tin.
///
/// Whitelist:
/// - PriorityMechanismGate.cs / IPriorityMechanismGate.cs — chính gate
/// - PriorityMechanismsAdminController + admin services — write/audit surface SystemAdmin
/// - ShopFeatureSettingsEntity/Service — định nghĩa + mapping tenant columns
/// - Migrations + ModelSnapshot — generated
/// - Test projects — không scan
/// </summary>
public class PriorityMechanismGateEnforcementTests
{
    private static string GetRepoRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null && !(Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git"))))
            dir = dir.Parent;
        if (dir == null)
            throw new DirectoryNotFoundException("Could not find repository root");
        return dir.FullName;
    }

    private static readonly string[] ScanRoots =
    {
        "1_Shared", "2_Gateway", "3_CoreHub", "5_WebApps",
    };

    // Files được phép động tới raw toggle storage. Relative repo root, forward slashes.
    private static readonly string[] WhitelistedFiles =
    {
        "3_CoreHub/Services/Priority/PriorityMechanismGate.cs",       // the gate itself
        "3_CoreHub/Services/Priority/IPriorityMechanismGate.cs",      // key constants doc
        "3_CoreHub/Infrastructure/Entities/ShopFeatureSettingsEntity.cs", // column definitions
        "3_CoreHub/Services/ShopFeatureSettingsService.cs",           // tenant settings mapping
        "1_Shared/Services/IShopFeatureSettingsService.cs",           // DTO property definitions
    };

    // Admin surfaces được phép ghi global keys (write path + audit) — nhưng KHÔNG được
    // đọc để quyết định mechanism active trong flow. Scan riêng ở test 2.
    private static readonly string[] AdminWriteFiles =
    {
        "2_Gateway/Controllers/PriorityMechanismsAdminController.cs",
    };

    private static readonly Regex GlobalKeyRead = new(
        @"Priority:Global:\w*:Enabled|""Priority:Global:""",
        RegexOptions.Compiled);

    private static readonly Regex TenantColumnRead = new(
        @"Priority_(CheckinBooking|CheckinNfc|CheckinGeofencePrompt|CheckinStaffInitiated|StaffAssistedOnboarding)_Enabled",
        RegexOptions.Compiled);

    private static IEnumerable<string> EnumerateSourceFiles(string repoRoot)
    {
        foreach (var root in ScanRoots)
        {
            var full = Path.Combine(repoRoot, root);
            if (!Directory.Exists(full)) continue;
            foreach (var file in Directory.EnumerateFiles(full, "*.cs", SearchOption.AllDirectories)
                         .Concat(Directory.EnumerateFiles(full, "*.razor", SearchOption.AllDirectories)))
            {
                var rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
                // Generated/excluded paths
                if (rel.Contains("/Migrations/") || rel.Contains("/obj/") || rel.Contains("/bin/")
                    || rel.EndsWith("ModelSnapshot.cs")) continue;
                yield return rel;
            }
        }
    }

    [Fact(DisplayName = "GATE-1: global toggle keys chỉ đọc/ghi trong gate + admin surface")]
    public void Global_Toggle_Keys_Confined_To_Gate_And_Admin()
    {
        var repoRoot = GetRepoRoot();
        var violations = new List<string>();

        foreach (var rel in EnumerateSourceFiles(repoRoot))
        {
            if (WhitelistedFiles.Contains(rel) || AdminWriteFiles.Contains(rel)) continue;
            var content = File.ReadAllText(Path.Combine(repoRoot, rel));
            if (GlobalKeyRead.IsMatch(content))
                violations.Add(rel);
        }

        Assert.True(violations.Count == 0,
            "priority flow code phải đi qua IPriorityMechanismGate — không đọc trực tiếp SystemSetting global keys. Vi phạm: "
            + string.Join(", ", violations));
    }

    [Fact(DisplayName = "GATE-2: tenant mechanism columns chỉ đọc trong gate + settings service")]
    public void Tenant_Toggle_Columns_Confined_To_Gate_And_Settings()
    {
        var repoRoot = GetRepoRoot();
        var violations = new List<string>();

        foreach (var rel in EnumerateSourceFiles(repoRoot))
        {
            if (WhitelistedFiles.Contains(rel)) continue;
            var content = File.ReadAllText(Path.Combine(repoRoot, rel));
            // Cho phép admin UI đọc DTO fields để render — chỉ cấm logic .Where()/quyết định flow.
            // Heuristic: file razor settings admin được phép hiển thị; cs files ngoài whitelist = vi phạm.
            if (!TenantColumnRead.IsMatch(content)) continue;
            if (rel.EndsWith(".razor") && rel.Contains("Settings")) continue; // render surface
            violations.Add(rel);
        }

        Assert.True(violations.Count == 0,
            "tenant mechanism toggles chỉ resolve qua IPriorityMechanismGate. Vi phạm: "
            + string.Join(", ", violations));
    }

    [Fact(DisplayName = "GATE-3: mechanism checks trong priority flow dùng gate interface")]
    public void Priority_Flow_References_Gate_Interface()
    {
        // Positive control: các consumer chính phải inject IPriorityMechanismGate
        // (không phải re-implement). Verify ít nhất các file core reference interface.
        var repoRoot = GetRepoRoot();
        var gateConsumers = new[]
        {
            "2_Gateway/Controllers/PriorityCheckInController.cs",
            "3_CoreHub/Services/Priority/PrioritySubscriptionService.cs",
        };

        foreach (var rel in gateConsumers)
        {
            var path = Path.Combine(repoRoot, rel);
            if (!File.Exists(path)) continue; // file có thể đổi tên — không hard fail
            var content = File.ReadAllText(path);
            Assert.True(content.Contains("PriorityMechanism"),
                $"{rel} phải reference mechanism gate (positive control)");
        }
    }
}
