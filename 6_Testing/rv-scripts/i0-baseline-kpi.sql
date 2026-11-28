-- I0 KPI BASELINE — Gateway PG (VanAnCoreHub) — chạy TRƯỚC khi so delta sau I1/I2
-- 3 KPI đo được bằng SQL thuần (i0_kpi_mapping.md §baseline):
--   A) Human Connection Rate  — % conv có ≥1 message từ participant role Shop/Shipper
--   B) Repeat Interaction Rate — % non-shop senders có ≥2 convs / ≥2 active days (30d)
--   C) Median First Response Time — tin khác-sender đầu − tin đầu (per conversation)
\set ON_ERROR_STOP off

\echo '=== 0. Headline stats ==='
SELECT c."SubjectType",
       COUNT(*) AS conversations,
       COUNT(*) FILTER (WHERE c."CreatedAt" > now() - interval '30 days') AS convs_30d
FROM "Conversations" c GROUP BY c."SubjectType" ORDER BY conversations DESC;

SELECT COUNT(*) AS messages_total,
       COUNT(*) FILTER (WHERE m."SentAt" > now() - interval '30 days') AS messages_30d,
       COUNT(DISTINCT m."SenderId") AS distinct_senders_ever
FROM "Messages" m;

SELECT COUNT(*) FILTER (WHERE p."IsActive") AS active_participants,
       p."RoleCode"
FROM "ConversationParticipants" p GROUP BY p."RoleCode";

\echo '=== A. Human Connection Rate ==='
\echo '--- A1. all-time, per subject ---'
SELECT c."SubjectType",
       COUNT(*) AS convs,
       COUNT(*) FILTER (WHERE t.has_reply) AS convs_with_counterpart_reply,
       ROUND(100.0 * COUNT(*) FILTER (WHERE t.has_reply) / NULLIF(COUNT(*),0), 1) AS connection_pct
FROM "Conversations" c
JOIN LATERAL (
  SELECT EXISTS (
    SELECT 1 FROM "Messages" m
    JOIN "ConversationParticipants" p
      ON p."ConversationId" = m."ConversationId"
     AND p."ParticipantId" = m."SenderId"
    WHERE m."ConversationId" = c."Id"
      AND p."RoleCode" IN ('Shop','Shipper')
  ) AS has_reply
) t ON true
GROUP BY c."SubjectType" ORDER BY convs DESC;

\echo '--- A2. last 30 days ---'
SELECT COUNT(*) AS convs_30d,
       COUNT(*) FILTER (WHERE t.has_reply) AS replied_30d,
       ROUND(100.0 * COUNT(*) FILTER (WHERE t.has_reply) / NULLIF(COUNT(*),0), 1) AS connection_pct_30d
FROM "Conversations" c
JOIN LATERAL (
  SELECT EXISTS (
    SELECT 1 FROM "Messages" m
    JOIN "ConversationParticipants" p
      ON p."ConversationId" = m."ConversationId"
     AND p."ParticipantId" = m."SenderId"
    WHERE m."ConversationId" = c."Id"
      AND p."RoleCode" IN ('Shop','Shipper')
  ) AS has_reply
) t ON true
WHERE c."CreatedAt" > now() - interval '30 days';

\echo '=== B. Repeat Interaction Rate (30d, non-Shop senders) ==='
WITH non_shop_senders AS (
  SELECT DISTINCT m."SenderId" AS id
  FROM "Messages" m
  WHERE m."SentAt" > now() - interval '30 days'
    AND NOT EXISTS (
      SELECT 1 FROM "ConversationParticipants" p
      WHERE p."ConversationId" = m."ConversationId"
        AND p."ParticipantId" = m."SenderId"
        AND p."RoleCode" = 'Shop')
),
activity AS (
  SELECT m."SenderId",
         COUNT(DISTINCT m."ConversationId") AS convs,
         COUNT(DISTINCT m."SentAt"::date)  AS active_days
  FROM "Messages" m
  JOIN non_shop_senders s ON s.id = m."SenderId"
  WHERE m."SentAt" > now() - interval '30 days'
  GROUP BY m."SenderId"
)
SELECT COUNT(*) AS customer_senders_30d,
       COUNT(*) FILTER (WHERE convs >= 2)      AS multi_conversation,
       COUNT(*) FILTER (WHERE active_days >= 2) AS multi_day,
       ROUND(100.0 * COUNT(*) FILTER (WHERE convs >= 2)      / NULLIF(COUNT(*),0), 1) AS repeat_convs_pct,
       ROUND(100.0 * COUNT(*) FILTER (WHERE active_days >= 2) / NULLIF(COUNT(*),0), 1) AS repeat_days_pct
FROM activity;

\echo '=== C. First Response Time (per conversation: first other-sender msg − first msg) ==='
WITH first_msg AS (
  SELECT "ConversationId",
         MIN("SentAt") AS t0,
         (array_agg("SenderId" ORDER BY "SentAt"))[1] AS first_sender
  FROM "Messages" GROUP BY "ConversationId"
),
first_reply AS (
  SELECT m."ConversationId", MIN(m."SentAt") AS t1
  FROM "Messages" m
  JOIN first_msg f ON f."ConversationId" = m."ConversationId"
  WHERE m."SenderId" <> f.first_sender AND m."SentAt" >= f.t0
  GROUP BY m."ConversationId"
)
SELECT COUNT(*) AS convs_with_reply,
       ROUND(percentile_cont(0.5) WITHIN GROUP (ORDER BY EXTRACT(EPOCH FROM (r.t1 - f.t0)))::numeric / 60.0, 1) AS median_min,
       ROUND(percentile_cont(0.9) WITHIN GROUP (ORDER BY EXTRACT(EPOCH FROM (r.t1 - f.t0)))::numeric / 60.0, 1) AS p90_min,
       ROUND(AVG(EXTRACT(EPOCH FROM (r.t1 - f.t0)))::numeric / 60.0, 1) AS mean_min
FROM first_reply r JOIN first_msg f ON f."ConversationId" = r."ConversationId";

\echo '--- C2. per subject ---'
WITH first_msg AS (
  SELECT "ConversationId",
         MIN("SentAt") AS t0,
         (array_agg("SenderId" ORDER BY "SentAt"))[1] AS first_sender
  FROM "Messages" GROUP BY "ConversationId"
),
first_reply AS (
  SELECT m."ConversationId", MIN(m."SentAt") AS t1
  FROM "Messages" m
  JOIN first_msg f ON f."ConversationId" = m."ConversationId"
  WHERE m."SenderId" <> f.first_sender AND m."SentAt" >= f.t0
  GROUP BY m."ConversationId"
)
SELECT c."SubjectType",
       COUNT(*) AS convs_with_reply,
       ROUND(percentile_cont(0.5) WITHIN GROUP (ORDER BY EXTRACT(EPOCH FROM (r.t1 - f.t0)))::numeric / 60.0, 1) AS median_min
FROM first_reply r
JOIN first_msg f ON f."ConversationId" = r."ConversationId"
JOIN "Conversations" c ON c."Id" = r."ConversationId"
GROUP BY c."SubjectType" ORDER BY convs_with_reply DESC;

\echo '=== D. Meaningful Interactions (2-chieu) — convs co tin >= 2 senders ==='
WITH per_conv AS (
  SELECT m."ConversationId",
         COUNT(DISTINCT m."SenderId") AS senders,
         COUNT(*) AS msgs
  FROM "Messages" m GROUP BY m."ConversationId"
)
SELECT COUNT(*) AS convs_total,
       COUNT(*) FILTER (WHERE senders >= 2) AS two_way_convs,
       ROUND(100.0 * COUNT(*) FILTER (WHERE senders >= 2) / NULLIF(COUNT(*),0), 1) AS two_way_pct,
       ROUND(AVG(msgs)::numeric, 1) AS avg_msgs_per_conv
FROM per_conv;
