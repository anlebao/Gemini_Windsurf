# 万安合作社体系角色使用指南（按使用者分类）

> **版本:** 2026-12
> **适用:** 万安合作社生态体系（HTX Federation）— KhachLink PWA、ShopERP、合作社门户
> **成员类型对照（系统内 `MembershipType`）:** `OfficialMember`（正式成员）、`LinkedCapitalMember`（关联出资成员）、`LinkedNonCapitalMember`（关联非出资成员）

本指南按 6 类使用者分区编写。每类角色给出：定位 → 使用入口 → 常用流程 → 页面索引 → 权限边界。

---

## 目录

1. [顾客（Khách hàng）](#1-顾客)
2. [销售员 / 配送员（关联非出资成员）](#2-销售员--配送员)
3. [正式成员（Thành viên chính thức）](#3-正式成员)
4. [CEO / 社主任（Chủ nhiệm HTX）](#4-ceo--社主任)
5. [牵头骨干（Hạt nhân kiến tạo）](#5-牵头骨干)
6. [系统管理员（SystemAdmin）](#6-系统管理员)

---

## 1. 顾客

### 1.1 角色定位

普通消费者，通过 **KhachLink PWA**（手机/浏览器）在合作社成员店铺购物、积分、查单。无需注册也可浏览下单；注册/登录后可积分、用钱包、查订单历史。

### 1.2 使用入口

| 入口 | 地址 | 用途 |
|---|---|---|
| 合作社门户 | `hoptacxa.timlathay.com` | 找合作社 → 找成员店铺 → 进店 |
| 店铺店面 | `app2.khachvip.online` 或店铺自有域名 | 下单、付款、积分 |
| KhachLink PWA | 手机浏览器/App | 全部顾客功能 |

### 1.3 常用流程

**购物流程（店面下单）:**
1. 进店铺店面 → 浏览商品 → 加购 → 结算
2. 支付方式：VietQR 扫码转账 / Tingee 支付链接（店铺已开通时）
3. 下单后 `/order-tracking/{orderId}` 看状态（制作中/配送中/完成）
4. 积会员店积分 `/my-loyalty`；联盟钱包余额 `/alliance-wallet`

**外卖/配送查看:** 订单页 → 配送单页 `/community/delivery-tracking/{orderId}` 看实时位置。

**加入合作社（顾客→成员）:**
`/membership/register/{htxTenantId}` 填申请表 → 等社主任审批 → 批准后成为正式成员或关联成员。

### 1.4 页面索引

| 页面 | 路径 |
|---|---|
| 我的订单 | `/my-orders` |
| 订单跟踪 | `/order-tracking/{OrderId}` |
| 我的积分 | `/my-loyalty` |
| 联盟钱包 | `/alliance-wallet` |
| 通知 | `/notifications` |
| 附近商品/订单 | `/community/nearby-products`, `/community/nearby-orders` |

### 1.5 权限边界

只能看自己名下订单/钱包/积分；不能进后台管理页（ShopERP）。

---

## 2. 销售员 / 配送员

### 2.1 角色定位

合作社**关联成员**（`LinkedNonCapitalMember` 关联非出资，或 `LinkedCapitalMember` 关联出资），在 KhachLink 上出摊卖货、接单配送、引荐会员，赚佣金入社区钱包。非出资成员不用缴社费，也可升级为出资成员。

### 2.2 使用入口

KhachLink PWA → 社区模块（`/community/...`）。先经 `/membership/register` 注册为关联成员（或经协作者招募渠道）。

### 2.3 常用流程

**销售员（出摊卖货）:**
1. `/community/salesman-store` 开小摊页面 → 生成摊位二维码 `/community/salesman-qr` → 打印给顾客扫码下单
2. `/community/sales-dashboard` 看今日销售/佣金
3. `/community/wallet` 佣金钱包 → 提现或抵用

**配送员（跑腿接单）:**
1. `/community/nearby-orders` 看附近待配送单 → 接单 → `/community/active-deliveries` 我的配送列表
2. 配送中自动上报位置（`DeliveryTracking`）→ 送达后上传交付凭证
3. 佣金入 `/community/wallet`

### 2.4 页面索引

| 页面 | 路径 |
|---|---|
| 我的小摊 | `/community/salesman-store` |
| 摊位二维码 | `/community/salesman-qr` |
| 销售看板 | `/community/sales-dashboard` |
| 附近订单 | `/community/nearby-orders` |
| 我的配送 | `/community/active-deliveries` |
| 配送跟踪 | `/community/delivery-tracking/{OrderId}` |
| 附近商品 | `/community/nearby-products` |
| 社区钱包 | `/community/wallet` |

### 2.5 权限边界

只能动自己小摊/配送单/钱包；不能审成员、不能看社内账目、不能进 ShopERP。

---

## 3. 正式成员

### 3.1 角色定位

合作社**正式成员**（`OfficialMember`），有出资、享有法定成员权（表决、分红、查账）。状态机：`Active`→`Suspended`/`Resigned`/`Terminated`，申请状态 `Draft→Submitted→NeedInfo→Approved/Rejected`（由社主任决定，平台不自定）。

### 3.2 使用入口

KhachLink PWA → 成员专区；ShopERP 仅限有兼职（店面经营）的成员。

### 3.3 常用流程

**入社:** `/membership/register/{htxTenantId}` 填申请 → 传证件 → 等审批 → 批准后按章程缴出资（CapitalFeeStatus）→ `Active`。

**查成员权益:**
`/coop/statement` — 成员权益页，查出资本金、应收/实收分配、社内交易记录。

**联盟钱包:** `/alliance-wallet` — 分红/返利入钱包，可查流水。

**成员店铺（如自营店）:** 若有成员店面，进 ShopERP 用店面功能（接单 `/orders`、POS `/pos`、厨房屏 `/kitchen`、报表）。

### 3.4 页面索引

| 页面 | 路径 |
|---|---|
| 成员权益 | `/coop/statement` |
| 联盟钱包 | `/alliance-wallet` |
| 入社申请 | `/membership/register/{HtxTenantId}` |
| 我的订单 | `/my-orders` |

### 3.5 权限边界

成员可查自己账目/权益；不能审批他人入社、不能看全社治理与基金账目（那是社主任/牵头骨干职责）。

---

## 4. CEO / 社主任

### 4.1 角色定位

合作社法定代表人/主要负责人，ShopERP 的 HTX 管理后台全权使用者：审入社、管治理（任期/职务）、管分类账目、出分配决议、公示文件、管社区基金与协作者。

### 4.2 使用入口

ShopERP → 左侧菜单 **Hợp tác xã（合作社）** 与 **Admin** 区。

### 4.3 常用流程

**审入社申请:**
`/admin/membership` 申请列表 → 看申请详情（MembershipApplication）→ 批准/驳回/要补充（`NeedInfo`）→ 批准后 `/admin/membership/members` 成员台账自动更新。

**治理:**
- `/admin/membership/htx-profile` 社档案
- `/admin/htx/governance` 任期与职务（CoopGovernanceTerm/Position）——换届、任命
- `/admin/htx/resolutions` 决议（DistributionResolution）——分配方案公示
- `/admin/htx/documents` 社内文件

**经济账:**
- `/admin/htx/capital` 资本金台账（CoopCapitalEntry）
- `/admin/htx/classification` 业务分类（TransactionClassification）
- `/admin/htx/distributions` 分配执行（CoopDistributionRun）
- `/admin/htx/fund` 共同基金（HtxCommonFund）
- `/admin/patronage` 惠顾返利

**社区与协作者:**
- `/admin/community-fund` 社区基金
- `/admin/collaborator-verification` 协作者审核
- `/admin/community/admin-panel`、`/admin/community/fraud-flags`、`/admin/community/fraud-stats` 社区管理与防作弊
- `/community/owner-panel` 店主面板

**店面功能开关:** `/settings/shop-features`（含支付通报 TTS 等开关）。

### 4.4 页面索引（HTX 管理）

| 功能 | 路径 |
|---|---|
| 入社申请 | `/admin/membership` |
| 成员台账 | `/admin/membership/members` |
| 社档案 | `/admin/membership/htx-profile` |
| 治理 | `/admin/htx/governance` |
| 决议 | `/admin/htx/resolutions` |
| 文件 | `/admin/htx/documents` |
| 资本金 | `/admin/htx/capital` |
| 业务分类 | `/admin/htx/classification` |
| 分配 | `/admin/htx/distributions` |
| 共同基金 | `/admin/htx/fund` |
| 惠顾返利 | `/admin/patronage` |
| 社区基金 | `/admin/community-fund` |
| 协作者审核 | `/admin/collaborator-verification` |

### 4.5 权限边界

HTX 管理权限限于本社；平台级功能（租户开通、域名、网关支付配置、边缘单元）归 SystemAdmin。

---

## 5. 牵头骨干

### 5.1 角色定位

合作社体系**发起与协作者体系搭建者**——把松散的销售员/配送员/小摊主组织成协作网络：审协作者资格、管社区基金支出、牵头社区模块（慈善餐、团购、集市）、维护边缘单元接入。

### 5.2 使用入口

ShopERP（有店面兼职时）+ KhachLink 社区端。管理动作主要走 ShopERP Admin 区与 `/community/` 面板。

### 5.3 常用流程

**协作者审核:** `/admin/collaborator-verification` — 看协作者资质、Verification 记录，放行/驳回。

**社区基金:** `/admin/community-fund` — 基金收支台账（CommunityFundSpendRecord），合规支出（慈善、救助、激励）。

**社区管理:** `/admin/community/admin-panel` 总面板 + `/admin/community/fraud-flags`/`fraud-stats` 防作弊查看；`/community/owner-panel` 店主侧。

**社区模块运营（门户 4 卡）:** 慈善餐（Cơm từ thiện）/ 协作者（Cộng tác viên）/ 团购（Mua chung）/ 集市（Sàn việc）——牵头组织、名额门槛（CommunityEligibilityThresholds）、招商归因（AppInstallAttribution）。

### 5.4 页面索引

| 功能 | 路径 |
|---|---|
| 协作者审核 | `/admin/collaborator-verification` |
| 社区基金 | `/admin/community-fund` |
| 社区总面板 | `/admin/community/admin-panel` |
| 防作弊 | `/admin/community/fraud-flags`, `/admin/community/fraud-stats` |
| 店主面板 | `/community/owner-panel` |
| 社内消息 | `/community/messages` |

### 5.5 权限边界

牵头骨干管“社区”与“协作者体系”；法定社务（入社审批、分配决议、章程文件）归社主任。

---

## 6. 系统管理员

### 6.1 角色定位

平台级运维：租户/店面开通、域名与实例、功能开关、网关支付配置、边缘单元设备、运行监控。跨租户全权。

### 6.2 使用入口

ShopERP Admin 区（SystemAdmin 账号登录）。

### 6.3 常用流程

**租户开店（完整链路）:**
1. `/admin/tenants` 建租户 → 2. `/admin/shoperp-instances` 挂 ShopERP VPS 实例 → 3. `/admin/khachlink-instances` 建店面 → 4. `/admin/domains` 挂域名（子域名或自有）→ 5. 验证店面可访问

**功能开关:** `/admin/valcn-features` — 平台费率/积分预算/退款反转等 VALCN v2 特性；`/admin/background-services` 后台任务开关。

**网关支付配置:** `/admin/commerce-mode` → Payment Gateway 卡 — 给租户录 merchantId/shopId/VA（详见 `Payment_Order_Tenant_Guide.md`）。

**边缘单元:** `/admin/cells` — Edge Cell 设备审批/下发配置包（WireGuard 组网、NATS leaf 接入），设备首次上报指纹 → 批准 → 下发 bundle。

**监控:** `/admin/network-dashboard` 跨租户经营看板；`/admin/background-services` 任务队列与日志。

### 6.4 页面索引

| 功能 | 路径 |
|---|---|
| 租户 | `/admin/tenants` |
| ShopERP 实例 | `/admin/shoperp-instances` |
| 店面实例 | `/admin/khachlink-instances` |
| 域名 | `/admin/domains` |
| 特性开关 | `/admin/valcn-features` |
| 后台任务 | `/admin/background-services` |
| 网络看板 | `/admin/network-dashboard` |
| 支付配置 | `/admin/commerce-mode` |
| 边缘单元 | `/admin/cells` |

### 6.5 权限边界

只动平台层配置与设备；不代社主任做社内审批（入社、决议），不替顾客下单。

---

## 附录 A — 角色 × 系统入口矩阵

| 角色 | 门户 | KhachLink | ShopERP | 后台 Admin |
|---|---|---|---|---|
| 顾客 | ✓（逛店） | ✓（下单/积分/钱包） | — | — |
| 销售员/配送员 | — | ✓（小摊/配送/钱包） | — | — |
| 正式成员 | — | ✓（权益/钱包） | ✓（若自营店面） | — |
| CEO/社主任 | — | — | ✓ | ✓（HTX 管理） |
| 牵头骨干 | ✓（社区模块） | ✓ | ✓（若兼职） | ✓（社区/协作者） |
| SystemAdmin | — | — | — | ✓（全平台） |

## 附录 B — 成员类型与申请状态

| `MembershipType` | 含义 | 出资 |
|---|---|---|
| `OfficialMember` | 正式成员 | 是 |
| `LinkedCapitalMember` | 关联出资成员 | 是 |
| `LinkedNonCapitalMember` | 关联非出资成员（销售员/配送员典型） | 否 |

申请状态机：`Draft → Submitted → NeedInfo ⇄ Submitted → Approved / Rejected`；成员状态：`Active → Suspended / Resigned / Terminated`（记录不物理删除）。
