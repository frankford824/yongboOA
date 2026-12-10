# 永箔 OA 审批中心 — 后端按需增补需求文档（基于 2026 真实账本）

> **背景说明**：桌面客户端（永箔工作台）已完成飞书 / 企微风格「审批中心」重构，已全量兼容并直连现有 `/oa-api/finance/*` 接口（无需改造即可先跑通 6 大业务模板发布、发起申请、一二级科目联动、多行明细、常用收款账户、实时流程预览、审批流转与打款登记）。
>
> 为彻底解决 2026 年 1–10 月企微真实审批数据（2,078 条明细 / ¥2,749.12 万）暴露出的 **科目手工错配、单店利润难归集、财务月底手工做透视表、大额分级审批与流程协作** 问题，建议 OA 后端按以下优先级（P0 → P2）分阶段增补接口能力。

---

## P0（强烈建议优先做，直接解放财务与经营核算）

### 1. 审批科目字典唯一映射与明细行结构化入库

**痛点**：公司官方科目表共 **6 个一级科目 × 35 个二级科目**，但历史数据中出现 `仓储耗材` 被人工错归到 `采购成本` 39 次（¥13.44 万）、`样品运费` 错归到 `采购成本` 1 次。且一单跨多个一级科目共 32 单，必须挂在明细行级别。

#### 1.1 明细行 `items[]` 与单据头字段扩展（向后兼容）
- `POST /oa-api/finance/documents` 与 `/resubmit`：
  - `items[]` 每行除现有 `category` 外，新增并入库 **`l1_category`（string）** 与 **`l2_category`（string）**（客户端已开始双写，后端可直接接收）。
  - **服务端强校验**：根据 `l2_category` 查唯一映射表自动补全/强校验 `l1_category`，拒绝不匹配的组合或非法 `/` 脏数据。
  - `付款` 类单据（无 `items` 时）允许接收顶层 `l1_category` / `l2_category`（或从 `extra["一级科目"]/extra["二级科目"]` 同步索引列），确保所有单据 100% 可按一二级科目汇总。

#### 1.2 科目字典查询与维护接口
- `GET /oa-api/finance/categories`
  - 返回示例：
    ```json
    {
      "data": {
        "groups": [
          { "l1": "采购成本", "l2": ["产品采购", "辅材采购", "采购税点", "样品采购", "外加工采购", "代发采购", "采购运费", "采购差旅费"] },
          { "l1": "运营费用", "l2": ["运营支出", "店铺费用", "合规认证费"] },
          { "l1": "管理费用", "l2": ["快递费", "水电费", "办公费用", "职工培训费", "差旅费", "知识产权服务费", "维修费", "职工福利费", "通讯费", "业务招待费", "交通费", "物业费", "房租", "招聘费", "保险费"] },
          { "l1": "仓储费用", "l2": ["仓储耗材", "仓储费"] },
          { "l1": "职工薪酬", "l2": ["劳务报酬", "奖金", "津贴和补贴", "工资薪金"] },
          { "l1": "运费", "l2": ["外贸运费", "内贸运费", "样品运费"] }
        ]
      }
    }
    ```
- （可选）`PUT /oa-api/finance/categories`：仅限 `level == "publish"` 管理员在线增改科目，桌面端拉取后自动生效，无需发版。

---

### 2. 结构化经营维度（归属店铺 / 所属场地仓库）

**痛点**：2026 年运营补单、合规认证、推广充值涉及大量具体店铺（如大喜的日子、喜必顺、宁宸恒裕亚马逊英国站等），行政/仓储费用涉及具体仓库（云仓、开城路、泗县等），目前全部挤在事由纯文本中，无法回灌至经营看板与供应链单店利润表。

- 单据提交接口新增可选结构化字段：
  - `shop_id`（string?, 对应 `/oa-api/orders/shops` 的 61 家真实店铺 ID；跨店通用为 `null` 或 `"ALL"`）
  - `site_warehouse`（string?, 如 `"云仓"` / `"开城路仓库"` / `"泗县仓库"` / `"池州办公点"` / `"南京办公点"`）
- 列表查询 `GET /oa-api/finance/documents` 新增筛选参数：`l1_category`、`l2_category`、`shop_id`、`from`、`to`。

---

### 3. 财务科目汇总透视与一键导出 Excel（取代月底手工表）

**痛点**：目前财务需要从企微导出 3 张表再手工做 `汇总（按一级→二级透视）` 和 `明细` 两张 Sheet。

- `GET /oa-api/finance/reports/summary?from=2026-01-01&to=2026-10-31&state=paid,approved&shop_id=...`
  - 返回按 `l1_category -> l2_category` 聚合的金额（分）、单据数、明细行数、部门分布及店铺分布。
- `GET /oa-api/finance/reports/export?from=...&to=...&format=xlsx`
  - 直接生成包含两个 Sheet 的标准财务 Excel：
    - Sheet 1 `汇总`：按「一级科目 → 二级科目」透视合计金额与占比；
    - Sheet 2 `明细`：审批编号、提交时间、申请人、部门、模板名、事由、金额（元）、金额大写、一级科目、二级科目、归属店铺、收款户名、审批状态、实付日期、银行流水号。

---

### 4. 以订单为核心的审批关联与防重复报销闭环（补单 / 代发 / 售后退赔）

**痛点**：补单/刷单报销、代发采购、售后赔付等支出强依赖具体线上订单号，但以往只写在纯文本事由里，审批人难以核验订单真伪与实付金额，且存在同一订单重复报销风险，费用也无法回灌到单笔订单净利润。

#### 4.1 模板级关联策略
- `finance_templates` 新增列 `order_link_mode VARCHAR(16) NOT NULL DEFAULT 'none'`（枚举：`none` 不开启 / `optional` 可选关联 / `required` 必须关联）。
- 桌面端已支持在「模板配置 → 基础设置」配置该项，并同步写入 `order_link_mode` 与向后兼容字段。

#### 4.2 单据-订单关联表
```sql
CREATE TABLE finance_document_orders (
    id                 BIGSERIAL PRIMARY KEY,
    document_id        VARCHAR(64) NOT NULL REFERENCES finance_documents(id) ON DELETE CASCADE,
    online_order_no    VARCHAR(64) NOT NULL,
    order_id           VARCHAR(64),
    shop_id            VARCHAR(64),
    platform           VARCHAR(32),
    link_purpose       VARCHAR(32) DEFAULT 'general', -- brush_principal | brush_commission | dropship | aftersale | general
    order_amount_cents BIGINT,
    linked_amount_cents BIGINT,
    is_brush           BOOLEAN DEFAULT FALSE,
    created_at         TIMESTAMPTZ NOT NULL DEFAULT NOW()
);
CREATE INDEX idx_fdo_order_no ON finance_document_orders (online_order_no);
CREATE INDEX idx_fdo_doc_id   ON finance_document_orders (document_id);
```

#### 4.3 批量无日期范围查单 + 防重查接口
- `POST /oa-api/orders/lookup-batch`
  - 请求：`{ "online_order_nos": ["261208-123456789012345", "114-3941689-8772232"] }`（单次最多 50 条）
  - 响应：每条返回 `{ online_order_no, matched, order_id, shop_id, shop_name, platform, order_time, status, is_brush, payable_amount, collected_amount, already_linked_documents: [{ document_id, state, amount_cents, creator_name, created_at }] }`。
  - **优势**：无需传 `from`/`to` 日期范围即可毫秒级查全量订单，并直接告知该订单是否已被有效单据关联过。

#### 4.4 提交校验与单笔订单净利闭环
- `POST /oa-api/finance/documents` & `/resubmit`：接收顶层 `linked_orders[]` 数组入库 `finance_document_orders`（桌面端已开始透传该字段）。
- 当模板 `order_link_mode = 'required'` 且 `linked_orders` 为空时返回 `400`。
- 若同一 `online_order_no` 已被其他非 `rejected`/`voided` 单据关联，在单据详情及审批列表中标记风险提示（或按配置阻断）。
- 单据进入 `approved` / `paid` 后，订单台账 `/oa-api/orders/ledger` 可汇总该订单名下的补单、代发、赔付支出，核算真实单笔净利。

---

## P1（提升审批流转与录单效率）

### 5. 多档金额条件路由 + 流程协作动作
- **多档金额路由（`amount_rules`）**：确保 `PUT /oa-api/finance/templates/{id}` 与 `POST /oa-api/finance/documents/preview-route` 完整支持多段金额阶梯（例如：`≤2,000` 仅主管批；`2,000~20,000` 主管 → 财务复核；`>20,000` 主管 → 财务 → 总经办），并支持按 `department_id` 或下拉字段值做分支路由。
- **转交 / 加签 / 催办**：
  - `POST /oa-api/finance/documents/{id}/transfer` `{ "version": 1, "to_user_id": 12, "reason": "休假转交" }`
  - `POST /oa-api/finance/documents/{id}/add-approver` `{ "version": 1, "position": "before"|"after", "user_ids": [18], "reason": "需法务确认合同" }`
  - `POST /oa-api/finance/documents/{id}/urge`（向当前 `pending_approver_ids` 推送企业消息 IM 提醒，防刷限频如每单每 2 小时 1 次）
- **队列角标统计**：`GET /oa-api/finance/documents/counts` 返回 `{ todo, mine, done, cc, pay, all }`，桌面端顶部 Tab 实时显示红色待办角标。

---

## P2（通用非财务行政审批扩展）

### 5. 模板类型扩展与单据评论区
- 模板 `type` 除 `报销`、`付款` 外，支持 `general`（如请假、采购立项、合同用印、资产领用、人员异动）：允许 `amount_cents = 0`、收款账户非必填、通过后直接终态 `completed`（无需走财务打款队列）。
- 模板支持软停用归档 `POST /oa-api/finance/templates/{id}/archive` 与草稿删除 `DELETE /oa-api/finance/templates/{id}`。
- 单据评论区 `GET/POST /oa-api/finance/documents/{id}/comments`（支持 `@提及` 与补充附件，审批人沟通无需反复退回重提）。

---

## v1.2 后续后端增强清单（✅ 已全部上线验收）

> 说明：以下能力均已在 `https://oa.yongbo.cloud` 实测验收通过并全量对接桌面端：
> - P0 核心接口：`GET /oa-api/finance/categories`、`GET /oa-api/finance/documents/counts`、`POST /oa-api/orders/lookup-batch`、`GET /oa-api/finance/reports/summary`、`GET /oa-api/finance/reports/export?format=xlsx`
> - v1.2 增强闭环：模板默认分类持久化（支持只填二级反推一级、草稿发布生效、旧单重提沿用原版本）、审批/实付整单分类改判与幂等轨迹记录、全局超管（`admin`，ID 1）直通汇总与导出、标准汇总字段（`total_amount_cents` / `paid_amount_cents` / `pending_amount_cents` / `document_count` / `by_category[]`）。

### 增强 1：模板默认费用分类持久化（业务模板 → 财务分类绑定）
- **表结构**：`finance_templates` 新增两列：
  - `default_l1_category VARCHAR(64)`
  - `default_l2_category VARCHAR(64)`
- **接口**：
  - `PUT /oa-api/finance/templates/{id}`：接收并保存 `default_l1_category`、`default_l2_category`（建议服务端按 `default_l2_category` 反推校验 `default_l1_category`）。
  - `GET /oa-api/finance/templates`：在每条模板对象中返回 `default_l1_category`、`default_l2_category`。
- **价值**：管理员配好模板默认分类后，普通员工提交该模板即可自动归类，无需背诵财务科目表。

### 增强 2：审批与登记实付阶段支持改判/细化费用分类
- **接口**：
  - `POST /oa-api/finance/documents/{id}/decision`（当 `decision == "approve"` 时）：支持接收可选字段 `l1_category`、`l2_category`。
  - `POST /oa-api/finance/documents/{id}/payment`（登记实付时）：支持接收可选字段 `l1_category`、`l2_category`。
- **处理逻辑**：
  - 若请求携带非空 `l2_category`（且通过科目字典校验），覆盖更新单据的正式 `l1_category` / `l2_category`（同时可按需同步单行明细分类），并在单据 `history` 操作轨迹中记录分类变更（例如「费用分类由 采购成本/产品采购 调整为 仓储费用/仓储耗材」）。
  - 费用汇总 `/oa-api/finance/reports/summary` 与导出 `/oa-api/finance/reports/export` 始终按单据最新核定后的 `l1_category / l2_category` 归集统计。

### 增强 3：超级管理员 / `admin` 账号默认放行费用报表权限
- **现状问题**：当前 `admin`（如 `id=227`）在 `finance_grants` 中 `level = "publish"`，但 `report` 默认为 `false`，导致管理员登录点击「费用汇总」直接收到 HTTP `403`，体验割裂。
- **建议改动**：
  - 在 `/oa-api/finance/reports/summary` 与 `/oa-api/finance/reports/export` 的权限拦截器中，对系统超级管理员（`role == "admin"` / `is_super_admin`）默认放行；或在初始化管理员账号时默认置 `report = true`。
  - （注：付款登记权限 `pay` 仍保持显式勾选授权，以符合财务出纳不相容岗位分离要求。）

### 增强 4：费用汇总接口返回字段对齐规范
- 建议 `GET /oa-api/finance/reports/summary?from=YYYY-MM-DD&to=YYYY-MM-DD` 稳定返回以下顶层字段（金额单位统一为分 `int64`）：
  ```json
  {
    "data": {
      "total_amount_cents": 274912000,
      "paid_amount_cents": 250000000,
      "pending_amount_cents": 24912000,
      "document_count": 318,
      "by_category": [
        {
          "l1_category": "仓储费用",
          "l2_category": "仓储耗材",
          "count": 39,
          "amount_cents": 13440000
        }
      ]
    }
  }
  ```
- 若按状态筛选（如仅汇总 `approved,paid`），建议默认统计已通过及已付款单据，避免把已拒绝/已作废/已撤回单据计入费用总额。
