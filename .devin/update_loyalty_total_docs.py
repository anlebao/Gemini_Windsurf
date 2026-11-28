# -*- coding: utf-8 -*-
"""Update project_state.md — loyalty cross-tenant total fix (90e5e6b7)."""
import io, re

PATH = r"C:\VibeCoding\Gemini_Windsurf\docs\AI\project_state.md"
src = io.open(PATH, encoding="utf-8").read()

entry = (
    "- \u2705 **Loyalty Cross-Tenant Total fix** (`90e5e6b7`): user report /my-loyalty hi\u1ec7n 10 \u0111i\u1ec3m "
    "trong khi l\u1ecbch s\u1eed 31 (+10 V\u1ea1n An Cafe, +21 An T\u00e2m) + thi\u1ebfu t\u00ean kh\u00e1ch \u2014 root cause "
    "`/api/loyalty/my` + `/api/customers/me` per-tenant (token resolve 1 customer record). "
    "`MyStoresResult {stores, customerName, totalPointBalance}` (FullName non-empty \u0111\u1ea7u ti\u00ean theo deviceId "
    "+ \u03a3 \u0111i\u1ec3m m\u1ecdi tenant) \u00b7 response additive \u00b7 `MyStoresHttpService` full result + cache 30s "
    "(hero + section + loyalty card d\u00f9ng chung 1 fetch) \u00b7 LoyaltyCard: t\u00ean + T\u1ed5ng \u0111i\u1ec3m + "
    "breakdown per-store \u2192 /store/{slug} \u00b7 Profile hero: total + \"t\u1ea5t c\u1eea c\u1eeda h\u00e0ng\" hint + "
    "name fallback \u00b7 MyStoresServiceTests **14/14** (+2) \u00b7 guard ALL PASSED\n"
)

m = re.search(r"^- \u2705 \*\*KhachLink 9 UX Fixes\*\*.*$", src, flags=re.M)
assert m, "anchor not found"
insert_at = src.index("\n", m.end()) + 1
src = src[:insert_at] + entry + "\n" + src[insert_at:]

src = re.sub(
    r"> \*\*Last Updated:\*\* .*$",
    "> **Last Updated:** 2026-11-29 \u00b7 **Branch:** `main` @ `90e5e6b7` \u2014 Loyalty cross-tenant total + customer name",
    src, count=1, flags=re.M)

io.open(PATH, "w", encoding="utf-8", newline="\n").write(src)
print("OK")
