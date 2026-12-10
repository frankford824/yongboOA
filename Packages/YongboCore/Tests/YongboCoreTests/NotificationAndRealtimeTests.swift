import Foundation
import Testing
@testable import YongboCore

private actor StubRealtimeSocket: RealtimeSocket {
    private var messages: [String?]

    init(messages: [String?]) {
        self.messages = messages
    }

    func receiveText() async throws -> String? {
        if messages.isEmpty {
            return nil
        }
        return messages.removeFirst()
    }

    func close() async {}
}

private actor StubRealtimeConnector: RealtimeSocketConnector {
    private var attempts = 0
    private let firstBatch: [String?]

    init(firstBatch: [String?]) {
        self.firstBatch = firstBatch
    }

    func connect(request: URLRequest) async throws -> any RealtimeSocket {
        attempts += 1
        if attempts == 1 {
            return StubRealtimeSocket(messages: firstBatch)
        }
        throw URLError(.cannotConnectToHost)
    }
}

private struct MockNotificationExecutor: HTTPExecutor {
    let handler: @Sendable (URLRequest) throws -> (Int, Data)

    func data(for request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        let (status, payload) = try handler(request)
        let response = HTTPURLResponse(
            url: request.url!,
            statusCode: status,
            httpVersion: "HTTP/1.1",
            headerFields: ["Content-Type": "application/json; charset=utf-8"]
        )!
        return (payload, response)
    }
}

@Suite("通知映射、全局搜索、工作区持久化与 Realtime 降级")
struct NotificationAndRealtimeTests {
    @Test("13 模块目录与 4 域权限映射包含定制交稿台")
    func moduleCatalogAndDeliveryAccess() {
        #expect(OaModule.allCases.contains(.delivery))
        #expect(OaModuleCatalog.all.count == 13)
        #expect(OaModuleCatalog.appCode(for: .delivery) == AppGrantCodes.customDelivery)
        #expect(OaModuleCatalog.appCode(for: .assets) == AppGrantCodes.materialLibrary)

        let submitterActor = OaActorDTO(roles: ["asset_submitter"])
        let eval = AppGrantEvaluator.evaluate(actor: submitterActor)
        #expect(eval.canAccess(module: .delivery))
        #expect(eval.canAccess(module: .assets))
        #expect(eval.canAccess(module: .settle))
        #expect(!eval.canAccess(module: .orders))
        #expect(!eval.showShopScopeSelector)
    }

    @Test("三路通知 DTO 映射保持优先级、分类与单号提取一致")
    func notificationMappingAllSources() {
        let mainDTO = MainNotificationDTO(
            id: 11,
            notificationType: "task_rejected",
            payload: [
                "task_id": .int(88),
                "task_no": .string("RW-1203-0071"),
                "message": .string("出血线不足请调整")
            ],
            isRead: false,
            createdAt: "2026-12-10T09:10:00Z"
        )
        let mainItem = NotificationMapper.mapMain(mainDTO)
        #expect(mainItem.priority == .urgent)
        #expect(mainItem.targetModule == .tasks)
        #expect(mainItem.referenceCode == "RW-1203-0071")
        #expect(mainItem.category == "任务协作")
        #expect(InboxFilter.urgentHigh.matches(mainItem))
        #expect(InboxFilter.tasks.matches(mainItem))

        let financeDTO = OaFinanceActivityItemDTO(
            id: 22,
            notificationType: "finance_todo",
            unread: true,
            payload: OaFinanceActivityPayloadDTO(documentId: "F-1203-018", state: "待审批", title: "差旅报销", kind: "reimburse"),
            createdAt: "2026-12-10T08:00:00Z"
        )
        let finItem = NotificationMapper.mapFinance(financeDTO)
        #expect(finItem.priority == .high)
        #expect(finItem.targetModule == .approve)
        #expect(finItem.referenceCode == "F-1203-018")
        #expect(InboxFilter.approve.matches(finItem))

        let wbDTO = WorkbenchNotificationDTO(
            id: 33,
            notificationType: "settlement_batch_generated",
            payload: ["batch_no": .string("SET-202612-01"), "message": .string("批次已生成")],
            isRead: false,
            createdAt: "2026-12-09T12:00:00Z"
        )
        let wbItem = NotificationMapper.mapWorkbench(wbDTO)
        #expect(wbItem.priority == .high)
        #expect(wbItem.targetModule == .settle)
        #expect(wbItem.category == "计件结算")
        #expect(InboxFilter.asset.matches(wbItem))
    }

    @Test("NotificationAndSearchClient 正确解析通知、全局搜索与店铺目录")
    func clientRequestsAndDecoding() async throws {
        let executor = MockNotificationExecutor { req in
            let path = req.url?.path ?? ""
            if path == "/v1/search" {
                let json = """
                {
                  "query": "山野",
                  "results": {
                    "tasks": [{"id": 10, "task_no": "RW-001", "title": "山野主图", "task_status": "in_progress"}],
                    "assets": [{"asset_id": 20, "file_name": "山野.psd", "source_type": "delivery", "task_no": "RW-001"}]
                  }
                }
                """
                return (200, Data(json.utf8))
            }
            if path == "/oa-api/orders/shops" {
                let json = """
                {
                  "data": {
                    "rows": [
                      {"shop_id": 101, "shop_name": "山野旗舰店", "platform": "天猫"},
                      {"shop_id": "S-102", "shop_name": "花间设计店", "platform": "淘宝"}
                    ]
                  }
                }
                """
                return (200, Data(json.utf8))
            }
            return (200, Data(#"{"data":[]}"#.utf8))
        }

        let transport = YongboHTTPTransport(
            baseURL: "https://oa.yongbo.cloud",
            authMode: .unifiedOaCookie,
            executorFactory: { _, _, _ in executor }
        )
        let client = NotificationAndSearchClient(transport: transport)

        let search = try await client.globalSearch(query: "山野")
        #expect(search.results?.tasks.count == 1)
        #expect(search.results?.assets.first?.fileName == "山野.psd")

        let shops = try await client.listShops()
        #expect(shops.count == 2)
        #expect(shops[0].shopId == "101")
        #expect(shops[1].shopId == "S-102")
    }

    @Test("RealtimeClient 接收事件帧并在断线后触发降级轮询")
    func realtimeEventAndFallbackPoll() async {
        let transport = YongboHTTPTransport(baseURL: "https://oa.yongbo.cloud", authMode: .unifiedOaCookie)
        await transport.markOaSessionEstablished(true)

        let connector = StubRealtimeConnector(firstBatch: [
            #"{"type":"notification_arrived","payload":{"id":99}}"#,
            nil
        ])
        let realtime = RealtimeClient(transport: transport, connector: connector, fallbackIntervalSeconds: 0.06)
        let stream = await realtime.signals()

        await realtime.start()

        var sawConnected = false
        var sawEventType: String?
        var sawFallback = false

        for await signal in stream {
            switch signal {
            case .connectionStateChanged(true):
                sawConnected = true
            case .event(let frame):
                sawEventType = frame.type
            case .fallbackPollDue:
                sawFallback = true
            case .connectionStateChanged(false):
                break
            }
            if sawConnected && sawEventType != nil && sawFallback {
                break
            }
        }

        await realtime.stop()
        #expect(sawConnected)
        #expect(sawEventType == "notification_arrived")
        #expect(sawFallback)
    }

    @Test("WorkspacePersistence 原子落盘与重载保持一致")
    func workspacePersistenceRoundTrip() {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("yongbo-ws-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: dir) }
        let file = dir.appendingPathComponent("workspace.json")

        let original = PersistedWorkspaceState(
            tabs: [WorkspaceTab(key: "work", module: .work), WorkspaceTab(key: "inbox", module: .inbox)],
            activeTabKey: "inbox",
            selectedShopId: "S-101",
            inboxSortMode: .priority,
            inboxFilter: .urgentHigh
        )
        WorkspacePersistence.save(original, to: file)
        let loaded = WorkspacePersistence.load(from: file)
        #expect(loaded == original)
    }
}
