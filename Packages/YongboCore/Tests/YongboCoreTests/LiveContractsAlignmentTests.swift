import Foundation
import Testing
@testable import YongboCore

@Suite("真实服务端契约对齐（Tasks / Finance / Recon / SCM / DataAlerts）")
struct LiveContractsAlignmentTests {
    private static func makeMockFacade(
        handler: @escaping @Sendable (URLRequest) async throws -> (Data, HTTPURLResponse)
    ) -> YongboAPIFacade {
        YongboAPIFacade(
            baseURL: "https://oa.yongbo.cloud",
            authMode: .unifiedOaCookie,
            executorFactory: { _, _, _ in
                struct InlineExec: HTTPExecutor {
                    let fn: @Sendable (URLRequest) async throws -> (Data, HTTPURLResponse)
                    func data(for request: URLRequest) async throws -> (Data, HTTPURLResponse) {
                        try await fn(request)
                    }
                }
                return InlineExec(fn: handler)
            }
        )
    }

    @Test("TaskClient 解析 /v1/tasks、resource-bundle 与 events 并正确映射中文状态")
    func testTaskClientAndMapper() async throws {
        let facade = Self.makeMockFacade { req in
            let path = req.url?.path ?? ""
            let body: String
            if path == "/v1/tasks" {
                #expect(req.url?.query?.contains("status=PendingAudit") == true)
                body = """
                {
                  "data": [
                    {
                      "id": 901,
                      "task_no": "DS-20261210-001",
                      "sku_code": "YB-GOLD-01",
                      "product_name_snapshot": "山野春季礼盒主视觉",
                      "owner_department": "视觉设计部",
                      "designer_name": "林禾",
                      "task_status": "PendingAudit",
                      "workflow_revision": 4,
                      "allowed_actions": ["approve", "return_to_design"],
                      "updated_at": "2026-12-10T10:30:00Z"
                    }
                  ],
                  "pagination": { "page": 1, "page_size": 30, "total": 1 }
                }
                """
            } else if path == "/v1/tasks/901/resource-bundle" {
                body = """
                {
                  "data": {
                    "task_id": 901,
                    "workflow_revision": 4,
                    "groups": [
                      {
                        "id": 12,
                        "task_id": 901,
                        "lock_version": 2,
                        "working_revision": {
                          "id": 55,
                          "group_id": 12,
                          "revision_no": 2,
                          "status": "submitted",
                          "source_file": {
                            "task_asset_id": 501,
                            "file_name": "主视觉-v2.psd",
                            "file_size": 24800000,
                            "availability": "ready",
                            "download_url": "/v1/task-assets/501/download"
                          },
                          "items": [
                            {
                              "id": 77,
                              "revision_id": 55,
                              "task_asset_id": 502,
                              "sort_order": 1,
                              "file": {
                                "task_asset_id": 502,
                                "file_name": "成品预览-v2.png",
                                "file_size": 4200000,
                                "availability": "ready",
                                "preview_url": "/v1/task-assets/502/preview"
                              }
                            }
                          ]
                        }
                      }
                    ]
                  }
                }
                """
            } else {
                body = """
                {
                  "data": [
                    {
                      "id": 1,
                      "task_id": 901,
                      "sequence": 1,
                      "event_type": "task.design.submitted",
                      "operator_name": "林禾",
                      "payload": { "comment": "已完成第二版精修" },
                      "created_at": "2026-12-10T10:25:00Z"
                    }
                  ]
                }
                """
            }
            let resp = HTTPURLResponse(
                url: req.url!,
                statusCode: 200,
                httpVersion: nil,
                headerFields: ["Content-Type": "application/json"]
            )!
            return (Data(body.utf8), resp)
        }

        let page = try await facade.tasks.listTasks(status: "PendingAudit")
        #expect(page.data.count == 1)
        let mapped = TaskMapper.mapTaskItem(page.data[0])
        #expect(mapped.id == "DS-20261210-001")
        #expect(mapped.backendId == 901)
        #expect(mapped.title == "山野春季礼盒主视觉")
        #expect(mapped.shop == "视觉设计部")
        #expect(mapped.assignee == "林禾")
        #expect(mapped.state == "待审核")
        #expect(mapped.workflowRevision == 4)

        let bundle = try await facade.tasks.getResourceBundle(taskId: 901)
        let files = TaskMapper.extractFiles(from: bundle)
        #expect(files.count == 2)
        #expect(files[0].roleLabel == "源文件")
        #expect(files[1].roleLabel == "成稿")
        #expect(files[1].isPreviewableImage == true)

        let events = try await facade.tasks.listTaskEvents(taskId: 901)
        let timeline = TaskMapper.mapEvents(events)
        #expect(timeline.count == 1)
        #expect(timeline[0].actionLabel == "提交了设计稿待审")
        #expect(timeline[0].summary == "已完成第二版精修")
    }

    @Test("FinanceClient 使用 queue/page/size 参数、正确解码真实单据字段并以 decision/current/version 提交审批")
    func testFinanceClientRealContract() async throws {
        let facade = Self.makeMockFacade { req in
            let path = req.url?.path ?? ""
            if req.httpMethod == "GET", path == "/oa-api/finance/documents" {
                let q = req.url?.query ?? ""
                #expect(q.contains("queue=todo"))
                #expect(q.contains("page=1"))
                #expect(q.contains("size=40"))
                let body = """
                {
                  "data": {
                    "items": [
                      {
                        "id": "FIN-202612-0088",
                        "template": { "id": "tpl-1", "name": "采购付款", "type": "付款", "version": 2 },
                        "applicant_name": "林禾",
                        "department_name": "设计部",
                        "team_name": "设计一组",
                        "reason": "12月特种纸打样采购",
                        "channel": "bank",
                        "state": "pending",
                        "current": 1,
                        "version": 3,
                        "amount_cents": 0,
                        "requested_cents": "276000",
                        "submitted_at": "2026-12-10T09:15:00Z",
                        "holder": "杭州永昌纸业有限公司",
                        "account": "33001616727053011223",
                        "bank": "中国建设银行杭州西湖支行",
                        "l1_category": "供应链成本",
                        "l2_category": "物料采购"
                      }
                    ],
                    "total": 1,
                    "page": 1,
                    "size": 40
                  }
                }
                """
                let resp = HTTPURLResponse(url: req.url!, statusCode: 200, httpVersion: nil, headerFields: ["Content-Type": "application/json"])!
                return (Data(body.utf8), resp)
            } else {
                let rawBody = String(data: req.httpBody ?? Data(), encoding: .utf8) ?? ""
                #expect(rawBody.contains("\"decision\":\"approve\""))
                #expect(rawBody.contains("\"current\":1"))
                #expect(rawBody.contains("\"version\":3"))
                let body = """
                { "data": { "id": "FIN-202612-0088", "state": "approved", "current": 2, "version": 4, "amount_cents": 276000 } }
                """
                let resp = HTTPURLResponse(url: req.url!, statusCode: 200, httpVersion: nil, headerFields: ["Content-Type": "application/json"])!
                return (Data(body.utf8), resp)
            }
        }

        let page = try await facade.finance.listDocuments(queue: "todo", page: 1, size: 40)
        #expect(page.items.count == 1)
        let doc = page.items[0]
        #expect(doc.displayTitle == "12月特种纸打样采购")
        #expect(doc.effectiveAmountCents == 276000)
        #expect(doc.displayState == "待审批")
        #expect(doc.payeeName == "杭州永昌纸业有限公司")
        #expect(doc.bankName == "中国建设银行杭州西湖支行")
        #expect(doc.categoryName == "供应链成本 · 物料采购")

        let updated = try await facade.finance.decideDocument(id: doc.id, decision: "approve", comment: "同意", current: doc.current, version: doc.version)
        #expect(updated?.displayState == "待付款")
    }

    @Test("ReconAggregator 按精确 line_id 汇总并反查店铺名；SCM 与 DataAlerts 正确解码真实字段")
    func testReconScmAndAlertsRealContract() throws {
        let ledgerJSON = """
        [
          { "shop_id": 101, "period": "2026-12", "state": "open", "line_id": "g_revenue", "name": "营业收入", "value": "120000.50" },
          { "shop_id": 101, "period": "2026-12", "state": "open", "line_id": "g_fulfillment", "name": "履约费用", "value": "-8000" },
          { "shop_id": 101, "period": "2026-12", "state": "open", "line_id": "g_promotion", "name": "推广费用", "value": "-12000" },
          { "shop_id": 101, "period": "2026-12", "state": "open", "line_id": "g_goods", "name": "商品成本", "value": "-52000" },
          { "shop_id": 101, "period": "2026-12", "state": "open", "line_id": "net_profit", "name": "净利润", "value": "48000.50" }
        ]
        """
        let ledgerRows = try JSONDecoder().decode([OaOrderLedgerRowDTO].self, from: Data(ledgerJSON.utf8))
        let shops = ["101": OaShopRecord(shopId: "101", shopName: "山野旗舰店", platform: "天猫")]
        let aggregated = ReconAggregator.buildShopLedger(rows: ledgerRows, shopLookup: shops)
        #expect(aggregated.count == 1)
        #expect(aggregated[0].shopName == "山野旗舰店")
        #expect(aggregated[0].platform == "天猫")
        #expect(aggregated[0].primaryAmount == Decimal(string: "120000.50"))
        #expect(aggregated[0].fulfillmentAndPromo == Decimal(-20000))
        #expect(aggregated[0].goodsCost == Decimal(-52000))
        #expect(aggregated[0].netProfit == Decimal(string: "48000.50"))

        let scmJSON = """
        {
          "action_tag": "URGENT_REORDER",
          "sku_id": "SKU-9988",
          "sku_name": "300g 艺术棉纸",
          "vc_name": "纸张耗材",
          "effective_supplier_name": "永昌纸业",
          "domestic_net_qty": 45,
          "open_po_qty": 200,
          "real_total_qty_7d": 70,
          "real_turnover_days_7d": 4.5,
          "last_purchase_price": "18.50"
        }
        """
        let sku = try JSONDecoder().decode(ScmSku360RowDTO.self, from: Data(scmJSON.utf8))
        #expect(sku.sku == "SKU-9988")
        #expect(sku.name == "300g 艺术棉纸")
        #expect(sku.availableQty == 45)
        #expect(sku.onOrderQty == 200)
        #expect(sku.actionTagLabel == "紧急补货")
        #expect(sku.unitCost.value == Decimal(string: "18.50"))

        let alertsJSON = """
        {
          "data": {
            "items": [
              {
                "kind": "scm_daily_brief",
                "severity": "warn",
                "details": {
                  "top_transfers": [1, 2],
                  "top_bottlenecks": [1],
                  "top_stockouts": [1, 2, 3]
                }
              }
            ]
          }
        }
        """
        let alerts = DashboardClient.parseDataAlerts(Data(alertsJSON.utf8))
        #expect(alerts.count == 1)
        #expect(alerts[0].title == "供应链 360° 每日简报")
        #expect(alerts[0].detail.contains("可优先调拨 2 款"))
        #expect(alerts[0].detail.contains("紧急缺货 3 款"))
    }

    @Test("AssetWorkbench / Settlement / IM / Onboarding 真实端点与字段对齐")
    func testAssetsSettlementImOnboardingContracts() async throws {
        let facade = Self.makeMockFacade { req in
            let path = req.url?.path ?? ""
            let body: String
            switch path {
            case "/v1/asset-workbench/drive/directories":
                body = """
                { "data": [{ "directory_id": 10, "name": "定制一区", "prefix": "/dir10", "file_count": 12 }] }
                """
            case "/v1/asset-workbench/drive/files":
                body = """
                { "data": [{ "id": 701, "upload_directory_id": 10, "upload_directory_name": "定制一区", "original_filename": "海报-v2.psd", "file_size": 10240, "owner_name": "林禾", "difficulty_class": "高难", "operation_source": "client_upload", "created_at": "2026-12-10T10:00:00Z" }] }
                """
            case "/v1/asset-workbench/settlement/batches":
                body = """
                { "data": [{ "id": 88, "batch_no": "SET-202612-01", "business_month": "2026-12", "status": "generated", "item_count": 18, "gross_amount": "1200.50", "supplement_amount": "100.25", "deduction_amount": "20.00", "net_amount": "1280.75" }] }
                """
            case "/v1/im/conversations":
                body = """
                { "data": [{ "id": 301, "kind": "group", "name": "设计协同群", "first_seq": 1, "last_seq": 15, "read_seq": 12, "pinned": true }] }
                """
            case "/oa-api/onboarding/cases":
                body = """
                { "data": { "items": [{ "id": "case-1", "case_no": "OB-001", "candidate_name": "许知微", "department_name": "视觉设计部", "job_title": "设计师", "planned_join_date": "2026-12-15", "status": "pending_approval" }] } }
                """
            default:
                body = "{ \"data\": {} }"
            }
            let resp = HTTPURLResponse(url: req.url!, statusCode: 200, httpVersion: nil, headerFields: ["Content-Type": "application/json"])!
            return (Data(body.utf8), resp)
        }

        let dirs = try await facade.tasksAndAssets.listDriveDirectories()
        #expect(dirs.count == 1 && dirs[0].name == "定制一区" && dirs[0].itemCount == 12)

        let files = try await facade.tasksAndAssets.listDriveItems(dirIds: [10])
        #expect(files.count == 1 && files[0].fileName == "海报-v2.psd" && files[0].uploaderName == "林禾")

        let batches = try await facade.settlement.listBatches()
        #expect(batches.count == 1 && batches[0].period == "2026-12" && batches[0].pieceworkGross == Decimal(string: "1300.75"))

        let convs = try await facade.im.listConversations()
        #expect(convs.count == 1 && convs[0].backendId == 301 && convs[0].unreadCount == 3 && convs[0].isGroup == true)

        let cases = try await facade.people.listOnboardingApplications()
        #expect(cases.count == 1 && cases[0].candidateName == "许知微" && cases[0].state == "审批中")
    }

    @Test("P0 回归测试：verified_gross=null 口径、people/roster、SCM 标签与仓名、通知映射、结算条数与纳秒时间")
    func testP0AuditRegressionContracts() async throws {
        // 1. verified_gross: null 不得被当成缺失而回退成 revenue - 0 虚增毛利
        let summaryJSON = """
        [
          { "day": "2026-12-10", "shop_id": 101, "payable_amount": "1000.00", "cost_verified_total": "0.00", "verified_gross": null },
          { "day": "2026-12-10", "shop_id": 102, "payable_amount": "500.00", "cost_verified_total": "200.00", "verified_gross": "300.00" }
        ]
        """
        let summaryRows = try JSONDecoder().decode([OaOrderSummaryRowDTO].self, from: Data(summaryJSON.utf8))
        #expect(summaryRows[0].hasVerifiedGross == true)
        #expect(summaryRows[0].effectiveGross == Decimal(0))
        #expect(summaryRows[1].effectiveGross == Decimal(300))

        // 2. SCM 真实标签映射（REORDER_SOON / PACKAGING_MATERIAL）
        let reorderJSON = """
        { "action_tag": "REORDER_SOON", "sku_id": "SKU-1", "sku_name": "常规款" }
        """
        let packJSON = """
        { "action_tag": "PACKAGING_MATERIAL", "sku_id": "SKU-2", "sku_name": "牛皮纸箱" }
        """
        let reorderRow = try JSONDecoder().decode(ScmSku360RowDTO.self, from: Data(reorderJSON.utf8))
        let packRow = try JSONDecoder().decode(ScmSku360RowDTO.self, from: Data(packJSON.utf8))
        #expect(reorderRow.actionTagLabel == "即将断货")
        #expect(reorderRow.actionTagToneKey == "gold")
        #expect(packRow.actionTagLabel == "包材耗材")
        #expect(packRow.actionTagToneKey == "neutral")

        // 3. 结算批次 item_count 不得污染 payeeCount
        let batchJSON = """
        { "id": 1, "batch_no": "SET-01", "business_month": "2026-12", "status": "generated", "item_count": 19063, "gross_amount": "1000" }
        """
        let batch = try JSONDecoder().decode(SettlementBatchDTO.self, from: Data(batchJSON.utf8))
        #expect(batch.payeeCount == 0)
        #expect(batch.itemCount == 19063)
        #expect(batch.countDisplayLabel.contains("计件条数"))

        // 4. 通知中心 asset_workbench_submission_created 中文标题与摘要
        let wbEventJSON = """
        {
          "id": 99,
          "notification_type": "asset_workbench_submission_created",
          "created_at": "2026-12-10T08:00:00Z",
          "payload": {
            "owner_name": "林禾",
            "submission_no": "SUB-202612-09",
            "directory_name": "定制一区",
            "file_count": 4
          }
        }
        """
        let wbEvent = try JSONDecoder().decode(WorkbenchNotificationDTO.self, from: Data(wbEventJSON.utf8))
        let mappedNotice = NotificationMapper.mapWorkbench(wbEvent)
        #expect(mappedNotice.title == "提交了定制交稿")
        #expect(mappedNotice.subtitle.contains("林禾"))
        #expect(mappedNotice.subtitle.contains("SUB-202612-09"))
        #expect(mappedNotice.subtitle.contains("共 4 项"))

        // 5. 9 位纳秒 ISO 时间格式化
        let parsedNano = TaskMapper.parseDate("2026-12-08T10:21:41.144319532Z")
        #expect(parsedNano != nil)
        let formattedNano = TaskMapper.formatLocalDateTime("2026-12-08T10:21:41.144319532Z")
        #expect(!formattedNano.contains("T"))
        #expect(!formattedNano.contains("Z"))

        // 6. PeopleClient.listPeople 走 /oa-api/people/roster 且 page_size 不超过 50 + ScmClient.getSkuInspectorDetails 读 wms_co_name
        let facade = Self.makeMockFacade { req in
            let path = req.url?.path ?? ""
            let body: String
            if path == "/oa-api/people/roster" {
                #expect(req.url?.query?.contains("page_size=50") == true)
                body = """
                { "data": { "items": [{ "id": 7, "username": "linhe", "name": "林禾", "department": "设计部" }], "total": 1 } }
                """
            } else if path == "/oa-api/scm/warehouses" {
                body = """
                { "data": { "rows": [{ "sku_id": "-CJB-98%-", "wms_co_name": "义乌总仓", "order_able": 120, "order_lock": 8 }] } }
                """
            } else {
                body = "{ \"data\": { \"rows\": [] } }"
            }
            let resp = HTTPURLResponse(url: req.url!, statusCode: 200, httpVersion: nil, headerFields: ["Content-Type": "application/json"])!
            return (Data(body.utf8), resp)
        }

        let people = try await facade.people.listAllPeople()
        #expect(people.count == 1 && people[0].displayName == "林禾")

        let detail = await facade.scm.getSkuInspectorDetails(sku: "-CJB-98%-")
        #expect(detail.warehouses.count == 1 && detail.warehouses[0].primary == "义乌总仓" && detail.warehouses[0].metricLeft.contains("120"))
    }
}
