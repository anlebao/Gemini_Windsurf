using Xunit;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace VanAn.Architecture.Tests;

/// <summary>
/// Anti-Duplication tests — block NEW standalone search/match implementations.
///
/// WHY: Public surface search MUST go through ITenantSearchService
/// (2_Gateway/Services/TenantSearchService.cs) or /api/tenants/search —
/// governance "Public Search (anti-drift, W3-2d)". Duplicated matchers
/// have already happened; this test fails on any NEW one.
///
/// Whitelist = existing legitimate classes (different domains or the
/// single-source itself). Adding a new legit search implementation →
/// add it to the whitelist WITH justification in the test comment.
/// </summary>
public class AntiDuplicationTests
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

    // Files legitimately allowed to declare search/matcher classes.
    // Relative to repo root, forward slashes.
    private static readonly string[] WhitelistedFiles =
    {
        "2_Gateway/Services/TenantSearchService.cs",          // single source — ITenantSearchService
        "2_Gateway/Services/FeaturedProductSearchService.cs", // featured catalog search (different domain)
        "3_CoreHub/Infrastructure/SemanticSearch/SemanticSearchService.cs", // embedding/semantic (different domain)
        "3_CoreHub/Infrastructure/SemanticSearch/ISemanticSearchService.cs", // its interface
        "5_WebApps/ShopERP/Services/CustomerPreferenceService.cs", // PreferenceHintMatcher — item↔preference match, not text search
    };

    // Declaring a NEW class named *Matcher / *SearchService / *SearchProvider /
    // Fuzzy* / DidYouMean* / Levenshtein* outside the whitelist = drift signal.
    private static readonly Regex SuspiciousClass = new(
        @"\b(class|interface|record)\s+\w*(Matcher|SearchService|SearchProvider|Fuzzy\w*|DidYouMean\w*|Levenshtein\w*)\b",
        RegexOptions.Compiled);

    private static readonly string[] ScanRoots =
    {
        "1_Shared", "2_Gateway", "3_CoreHub", "4_VanAnPlatform",
        "5_WebApps", "8_Metering", "VanAn.Accounting", "UI.Platform",
    };

    [Fact(DisplayName = "DUP-1: No new standalone search/matcher classes outside ITenantSearchService")]
    public void No_New_Standalone_Search_Implementations()
    {
        var repoRoot = GetRepoRoot();
        var violations = new List<string>();

        foreach (var scanRoot in ScanRoots)
        {
            var rootPath = Path.Combine(repoRoot, scanRoot);
            if (!Directory.Exists(rootPath)) continue;

            foreach (var file in Directory.EnumerateFiles(rootPath, "*.cs", SearchOption.AllDirectories)
                         .Concat(Directory.EnumerateFiles(rootPath, "*.razor", SearchOption.AllDirectories)))
            {
                var normalized = file.Substring(repoRoot.Length + 1).Replace('\\', '/');
                if (normalized.Contains("/obj/") || normalized.Contains("/bin/")) continue;
                if (WhitelistedFiles.Contains(normalized)) continue;

                var content = File.ReadAllText(file);
                var match = SuspiciousClass.Match(content);
                if (match.Success)
                    violations.Add($"{normalized}: declares '{match.Groups[0].Value.Trim()}'");
            }
        }

        Assert.True(violations.Count == 0,
            "Anti-duplication violation: new search/matcher implementation found outside " +
            "ITenantSearchService (/api/tenants/search). Route through the single source, " +
            "or extend the whitelist in AntiDuplicationTests with justification " +
            "(governance rule 'Public Search anti-drift').\n" + string.Join("\n", violations));
    }
}
