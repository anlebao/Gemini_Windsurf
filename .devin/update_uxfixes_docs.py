# -*- coding: utf-8 -*-
"""Update project_state.md — 9 UX fixes wave (24c6d5ab)."""
import io, re, sys

PATH = r"C:\VibeCoding\Gemini_Windsurf\docs\AI\project_state.md"
src = io.open(PATH, encoding="utf-8").read()

entry = (
    "- \u2705 **KhachLink 9 UX Fixes** (`24c6d5ab`): ① MyStoresSection badge \u0111i\u1ec3m lu\u00f4n render "
    "(0 \u0111i\u1ec3m muted \u2014 h\u00e0ng \u0111\u1ec1u nhau) + hide sau logout qua `khachlink_logged_out` "
    "(set \u1edf Profile.Logout, clear \u1edf 4 token-write sites) \u00b7 \u2461 LoyaltyCard summary th\u1eadt "
    "(tier card + \u0111i\u1ec3m + progress) tr\u00ean history \u00b7 \u2462 Login: x\u00f3a divider \"ho\u1eb7c\" "
    "duplicate + \u1ea9n Facebook (handler gi\u1eef \u0111\u1ec3 re-enable) + passkey wording \"v\u00e2n tay, "
    "khu\u00f4n m\u1eb7t ho\u1eb7c m\u00e3 PIN\" (WebAuthn = platform authenticator) \u00b7 \u2463 IdentityUpgradeModal "
    "\u1ea9n Facebook \u00b7 \u2464 **hoptacxa stranded-cart fix**: `EffectiveShowCart = ShowCart || items>0` "
    "(icon/drawer hi\u1ec7n khi gi\u1ecf c\u00f3 h\u00e0ng d\u00f9 flag off) + `ProfileGuard.AlsoAllow` escape hatch "
    "\u2014 /cart v\u1eabn v\u00e0o \u0111\u01b0\u1ee3c khi gi\u1ecf non-empty (tr\u01b0\u1edbc b\u1ecb bounce v\u1ec1 \"/\") \u00b7 "
    "\u2465 Cart mobile actionbar label\u2192white-50 + price\u2192white tr\u00ean n\u1ec1n n\u00e2u \u00b7 "
    "\u2466 `vananCartPulse` rung+l\u00f3e kim m\u1ecdi l\u1ea7n add (wired layout OnCartChanged \u2014 cover Store "
    "page thi\u1ebfu fly-to-cart) \u00b7 E2E `ux-fixes-wave.spec.ts` (Gate 4) \u00b7 guard ALL PASSED\n"
)

# Insert into Section 3 right after the Profile UX Upgrade line (line starts with "- ✅ **Profile UX Upgrade**")
m = re.search(r"^- \u2705 \*\*Profile UX Upgrade\*\*.*$", src, flags=re.M)
assert m, "anchor not found"
insert_at = src.index("\n", m.end()) + 1
src = src[:insert_at] + entry + "\n" + src[insert_at:]

# Maintenance log line
src = re.sub(
    r"> \*\*Last Updated:\*\* .*$",
    "> **Last Updated:** 2026-11-28 \u00b7 **Branch:** `main` @ `24c6d5ab` \u2014 KhachLink 9 UX fixes (cart access, login cleanup, loyalty history, logout state)",
    src, count=1, flags=re.M)

io.open(PATH, "w", encoding="utf-8", newline="\n").write(src)
print("OK")
