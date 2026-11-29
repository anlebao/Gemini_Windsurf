// I3 Concierge + Handoff Bridge — production RV sweep (api2.khachvip.online)
// Checks:
//   1. GET /api/public/concierge/widget-config → 200 + aiEnabled
//   2. POST /api/public/concierge/chat → answer + degraded flag + stores[] shape
//   3. GET .../concierge/sessions/{sid}/messages → the just-persisted turn
//   4. concierge-public rate-limit — burst past 20/min → 429 (partition: device-id)
//   5. HANDOFF: POST /api/realtime/conversations/messages w/ AiSessionId=<concierge sid>
//      → creates Shop conversation (device-id identity) → staff sees
//      hasAiContext + aiSessionRef on shop/conversations
//   6. GET .../shop/conversations/{id}/ai-context (staff) → mapped AI messages
//   7. ai-context ownership: another tenant's conv → 404 (needs STAFF_JWT2 optional — skip if absent)
// Usage: node concierge-handoff-i3-rv.mjs
//   env: GATEWAY=https://api2.khachvip.online STAFF_JWT=<owner jwt for shop-tenant subject>

const GW = process.env.GATEWAY ?? "https://api2.khachvip.online";
const STAFF_JWT = process.env.STAFF_JWT ?? "";
const SHOP_SUBJECT = process.env.SHOP_SUBJECT ?? ""; // tenantId of a real shop to hand off to

let pass = 0, fail = 0;
const ok = (name, cond, extra = "") => {
  if (cond) { pass++; console.log(`  PASS  ${name}`); }
  else { fail++; console.log(`  FAIL  ${name} ${extra}`); }
};

async function http(method, url, { headers = {}, body } = {}) {
  const res = await fetch(url, {
    method,
    headers: { "Content-Type": "application/json", ...headers },
    body: body ? JSON.stringify(body) : undefined,
  });
  let json = null;
  try { json = await res.json(); } catch { /* non-json */ }
  return { status: res.status, json };
}

const devId = crypto.randomUUID();
const devHeaders = { "X-Customer-Device-Id": devId };
const sessionId = crypto.randomUUID().replaceAll("-", "");

console.log("== I3 RV sweep ==", GW);

// ── 1. widget-config ─────────────────────────────────────────────────────
console.log("\n[1] concierge widget-config");
{
  const r = await http("GET", `${GW}/api/public/concierge/widget-config`);
  ok("widget-config 200", r.status === 200, `status=${r.status}`);
  ok("aiEnabled flag present", typeof (r.json?.aiEnabled) === "boolean",
    `body=${JSON.stringify(r.json)}`);
}

// ── 2. concierge chat roundtrip ──────────────────────────────────────────
console.log("\n[2] concierge chat roundtrip (degrade-tolerant)");
let storeCount = 0;
{
  const r = await http("POST", `${GW}/api/public/concierge/chat`, {
    headers: devHeaders,
    body: { sessionId, messageId: crypto.randomUUID(), text: "tìm giúp mình quán ăn ngon gần đây", channel: "khachlink_home" },
  });
  ok("chat 200", r.status === 200, `status=${r.status} body=${JSON.stringify(r.json)?.slice(0, 200)}`);
  ok("answer non-empty", typeof r.json?.answer === "string" && r.json.answer.length > 0);
  ok("degraded flag boolean", typeof r.json?.degraded === "boolean");
  ok("stores array present", Array.isArray(r.json?.stores));
  storeCount = r.json?.stores?.length ?? 0;
  if (storeCount > 0) {
    const s = r.json.stores[0];
    ok("store card shape (tenantId+name)", !!s.tenantId && typeof s.name === "string",
      `first=${JSON.stringify(s)?.slice(0, 160)}`);
  } else {
    console.log("  ! no stores returned (acceptable when catalog empty on query)");
  }
}

// ── 3. session resume ────────────────────────────────────────────────────
console.log("\n[3] concierge session resume");
{
  const r = await http("GET", `${GW}/api/public/concierge/sessions/${sessionId}/messages`, { headers: devHeaders });
  ok("sessions 200", r.status === 200, `status=${r.status}`);
  const msgs = r.json?.messages ?? [];
  ok("2+ messages persisted (user+assistant)", msgs.length >= 2, `messages=${msgs.length}`);
}

// ── 4. concierge-public rate-limit (read-only endpoint, own partition) ────
// concierge-public = 20 req/min per identity (tighter than realtime-public — every
// chat call may cost an LLM call, T-I7). Note: earlier checks consumed ~3 permits.
console.log("\n[4] concierge-public rate-limit — burst 40 widget-config same device-id");
{
  let first429 = -1;
  for (let i = 1; i <= 40; i++) {
    const r = await http("GET", `${GW}/api/public/concierge/widget-config`, { headers: devHeaders });
    if (r.status === 429 && first429 < 0) first429 = i;
    else if (r.status !== 200 && r.status !== 429) { console.log(`  ! unexpected ${r.status} at req ${i}`); break; }
  }
  ok("burst reaches 429", first429 > 0, `first429=${first429}`);
  ok("~20 permits before 429 (incl. prior calls)", first429 >= 14 && first429 <= 22, `first429=${first429}`);
  const other = await http("GET", `${GW}/api/public/concierge/widget-config`,
    { headers: { "X-Customer-Device-Id": crypto.randomUUID() } });
  ok("identity partition — other device unaffected", other.status === 200, `status=${other.status}`);
}

// ── 5+6. handoff + staff ai-context (needs STAFF_JWT + SHOP_SUBJECT) ──────
console.log("\n[5] handoff bridge — send msg with AiSessionId → shop conv ExternalRef");
if (!STAFF_JWT || !SHOP_SUBJECT) {
  console.log("  SKIP — set STAFF_JWT + SHOP_SUBJECT (shop tenantId) to run handoff checks");
} else {
  const send = await http("POST", `${GW}/api/realtime/conversations/messages`, {
    headers: devHeaders,
    body: {
      subjectType: "Shop", subjectId: SHOP_SUBJECT,
      content: "chào shop, mình vừa chat với trợ lý AI",
      aiSessionId: sessionId,
    },
  });
  ok("handoff send 200", send.status === 200, `status=${send.status} ${JSON.stringify(send.json)?.slice(0, 160)}`);
  const convId = send.json?.conversationId;

  if (convId) {
    const inbox = await http("GET", `${GW}/api/realtime/shop/conversations`,
      { headers: { Authorization: `Bearer ${STAFF_JWT}` } });
    const conv = (inbox.json?.conversations ?? []).find(c => c.conversationId === convId);
    ok("staff inbox lists conv w/ hasAiContext", conv?.hasAiContext === true,
      `conv=${JSON.stringify(conv)?.slice(0, 200)}`);
    ok("aiSessionRef = ai-session:{sid}", conv?.aiSessionRef === `ai-session:${sessionId}`,
      `ref=${conv?.aiSessionRef}`);

    console.log("\n[6] staff ai-context — mapped concierge session view");
    const ctx = await http("GET", `${GW}/api/realtime/shop/conversations/${convId}/ai-context`,
      { headers: { Authorization: `Bearer ${STAFF_JWT}` } });
    ok("ai-context 200", ctx.status === 200, `status=${ctx.status} ${JSON.stringify(ctx.json)?.slice(0, 200)}`);
    const msgs = ctx.json?.messages ?? [];
    ok("AI session messages mapped (role/text/sentAt)", msgs.length >= 2 && !!msgs[0].role && !!msgs[0].text,
      `messages=${msgs.length}`);
    ok("internal fields stripped (no confidence/intent)",
      !JSON.stringify(ctx.json).includes("confidence") && !JSON.stringify(ctx.json).includes("intent"));

    // ownership: a staff JWT for ANOTHER tenant would 404 — not available in RV; the unit test covers it.
    const randomConv = await http("GET", `${GW}/api/realtime/shop/conversations/${crypto.randomUUID()}/ai-context`,
      { headers: { Authorization: `Bearer ${STAFF_JWT}` } });
    ok("unknown conv → 404", randomConv.status === 404, `status=${randomConv.status}`);
  }
}

console.log(`\n== RESULT: ${pass} pass / ${fail} fail ==`);
process.exit(fail === 0 ? 0 : 1);
