import Foundation
import Testing
@testable import YongboCore

@Suite("计件分位算法、缺失档案诊断解析与 IM 本地缓存")
struct SettlementAndImTests {
    @Test("PieceworkGross 按分四舍五入相加与服务端口径一致")
    func pieceworkGrossRounding() {
        let gross = Decimal(string: "12.345")!
        let supplement = Decimal(string: "6.785")!
        // 12.35 + 6.79 = 19.14
        #expect(PieceworkMoneyMath.pieceworkGross(grossAmount: gross, supplementAmount: supplement) == Decimal(string: "19.14")!)

        let batch = SettlementBatchDTO(
            id: 1,
            batchNo: "SET-202612-01",
            period: "2026-12",
            state: "generated",
            payeeCount: 3,
            grossAmount: SafeDecimal(Decimal(string: "1000.005")!),
            supplementAmount: SafeDecimal(Decimal(string: "200.004")!),
            deductionAmount: SafeDecimal(Decimal(string: "50.00")!)
        )
        #expect(batch.pieceworkGross == Decimal(string: "1200.01")!)
        #expect(batch.netPayable == Decimal(string: "1150.01")!)
    }

    @Test("MissingProfileDiagnosticParser 解析 ApiErrorInfo.detailsJSON 缺失档案人员列表")
    func missingProfileDiagnostics() {
        let details = """
        {
          "missing_profiles": [
            {"user_id": 2001, "display_name": "周墨", "missing_fields": ["bank_account", "id_card"]},
            {"user_id": 2005, "display_name": "张研", "missing_fields": ["settlement_grade"], "reason": "尚未完成外包定级"}
          ]
        }
        """
        let info = ApiErrorInfo(
            statusCode: 422,
            code: "MISSING_SETTLEMENT_PROFILE",
            message: "部分人员缺少结算档案，无法确认批次。",
            traceId: "tr-settle-01",
            method: "POST",
            pathTemplate: "/v1/asset-workbench/settlement/batches/{id}/confirm",
            detailsJSON: details
        )
        let report = MissingProfileDiagnosticParser.parse(from: info)
        #expect(report != nil)
        #expect(report?.items.count == 2)
        #expect(report?.items[0].displayName == "周墨")
        #expect(report?.items[0].missingFields == ["收款账号", "身份证号"])
        #expect(report?.items[1].reason == "尚未完成外包定级")
    }

    @Test("ImLocalCache 本地落盘与全文搜索")
    func imLocalCacheRoundTripAndSearch() async {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("yongbo-im-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: dir) }

        let cache = ImLocalCache(rootDir: dir)
        let msgs = [
            ImMessageDTO(conversationId: "g-1", senderName: "林禾", isSelf: false, text: "山野旗舰店春季海报 v4 已提交"),
            ImMessageDTO(conversationId: "g-1", senderName: "沈青", isSelf: true, text: "收到，我马上预览检查出血线")
        ]
        await cache.saveMessages(msgs, for: "g-1")
        let loaded = await cache.loadMessages(for: "g-1")
        #expect(loaded.count == 2)

        let hits = await cache.searchMessages(keyword: "出血线")
        #expect(hits.count == 1)
        #expect(hits.first?.senderName == "沈青")
    }
}
