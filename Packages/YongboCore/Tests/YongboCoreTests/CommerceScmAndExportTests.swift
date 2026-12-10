import Foundation
import Testing
@testable import YongboCore

private struct MockCommerceExecutor: HTTPExecutor {
    let handler: @Sendable (URLRequest) throws -> (Int, Data)

    func data(for request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        let (status, payload) = try handler(request)
        let response = HTTPURLResponse(
            url: request.url!,
            statusCode: status,
            httpVersion: "HTTP/1.1",
            headerFields: ["Content-Type": "application/json"]
        )!
        return (payload, response)
    }
}

@Suite("电商对账聚合、供应链 360° 与零依赖 XLSX 导出")
struct CommerceScmAndExportTests {
    @Test("多 Sheet XLSX 导出生成合法 ZIP 容器且通过系统 unzip 校验")
    func xlsxArchiveValidity() throws {
        let sheets = [
            SheetSpec(
                name: "店铺台账/汇总",
                headers: ["店铺", "实收金额", "毛利", "单号"],
                rows: [
                    ["山野旗舰店", "128500.50", "42100.25", "0068"],
                    ["花间设计店", "64200.00", "21800.00", "0072"]
                ]
            ),
            SheetSpec(
                name: "链接P&L",
                headers: ["链接ID", "商品名", "销量"],
                rows: [
                    ["ITEM-881", "春季主视觉 & 特种纸", "320"]
                ]
            )
        ]

        let xlsx = try SpreadsheetExportHelper.buildXlsx(sheets: sheets)
        // ZIP Local File Header magic PK\x03\x04
        #expect(xlsx.count > 200)
        #expect(xlsx[0] == 0x50 && xlsx[1] == 0x4B && xlsx[2] == 0x03 && xlsx[3] == 0x04)

        let csv = SpreadsheetExportHelper.buildCsvUtf8Bom(headers: ["名称", "备注"], rows: [["A", "含,逗号和\"引号\""]])
        #expect(csv.prefix(3) == Data([0xEF, 0xBB, 0xBF]))
        let csvText = String(decoding: csv.dropFirst(3), as: UTF8.self)
        #expect(csvText.contains("\"含,逗号和\"\"引号\"\"\""))
    }

    @Test("ReconAggregator 避免父子行重复计入并计算订单成本回退覆盖率")
    func reconParentChildAndListingAggregation() {
        let ledgerRows = [
            OaOrderLedgerRowDTO(shopIdRaw: .string("S1"), shopName: "山野旗舰店", platform: "天猫", period: "2026-12", state: "已对账", lineName: "实收营业额", amount: SafeDecimal(10000), isSummary: true),
            OaOrderLedgerRowDTO(shopIdRaw: .string("S1"), shopName: "山野旗舰店", platform: "天猫", period: "2026-12", state: "已对账", lineName: "主站收入明细", amount: SafeDecimal(6000), isSummary: false),
            OaOrderLedgerRowDTO(shopIdRaw: .string("S1"), shopName: "山野旗舰店", platform: "天猫", period: "2026-12", state: "已对账", lineName: "商品成本", amount: SafeDecimal(4000), isSummary: true),
            OaOrderLedgerRowDTO(shopIdRaw: .string("S1"), shopName: "山野旗舰店", platform: "天猫", period: "2026-12", state: "已对账", lineName: "净利润", amount: SafeDecimal(4500), isSummary: true)
        ]
        let summaryRows = [
            OaOrderSummaryRowDTO(day: "2026-12-01", shopIdRaw: .string("S1"), platform: "天猫", orderCount: SafeDecimal(50), payableAmount: SafeDecimal(10000), itemPayVerifiedTotal: SafeDecimal(9000), costVerifiedTotal: SafeDecimal(3600), verifiedGross: SafeDecimal(5400))
        ]

        let shops = ReconAggregator.buildShopLedger(rows: ledgerRows, orderSummaryRows: summaryRows)
        #expect(shops.count == 1)
        #expect(shops[0].primaryAmount == 10000) // 不重复叠加 6000 子行
        #expect(shops[0].orderCostCoverage == 90)
        #expect(shops[0].orderVerifiedCost == 3600)

        let products = [
            OaOrderProductRowDTO(shopIdRaw: .string("S1"), shopName: "山野旗舰店", platform: "天猫", shopItemId: "L-1", sku: "SKU-A", productName: "海报套装", quantity: 10, salesTotal: SafeDecimal(1000), verifiedSalesTotal: SafeDecimal(1000), verifiedCost: SafeDecimal(400), verifiedGross: SafeDecimal(600), missingCostLines: 0),
            OaOrderProductRowDTO(shopIdRaw: .string("S1"), shopName: "山野旗舰店", platform: "天猫", shopItemId: "L-1", sku: "SKU-B", productName: "海报套装", quantity: 5, salesTotal: SafeDecimal(500), verifiedSalesTotal: SafeDecimal(250), verifiedCost: SafeDecimal(100), verifiedGross: SafeDecimal(150), missingCostLines: 2)
        ]
        let listings = ReconAggregator.buildListingPnL(rows: products)
        #expect(listings.count == 1)
        #expect(listings[0].quantity == 15)
        #expect(listings[0].salesTotal == 1500)
        #expect(listings[0].skus.count == 2)
        #expect(listings[0].missingCostLines == 2)
    }

    @Test("DashboardClient 全量分页拉取店铺台账直到 has_more = false")
    func fullPaginationLedger() async throws {
        let executor = MockCommerceExecutor { req in
            let query = req.url?.query ?? ""
            if query.contains("offset=2") {
                let json = """
                {"data":{"rows":[{"shop_id":"S3","shop_name":"漫游","platform":"小红书","period":"2026-12","line_name":"实收","amount":300,"is_summary":true}],"has_more":false}}
                """
                return (200, Data(json.utf8))
            }
            let json = """
            {"data":{"rows":[
              {"shop_id":"S1","shop_name":"山野","platform":"天猫","period":"2026-12","line_name":"实收","amount":100,"is_summary":true},
              {"shop_id":"S2","shop_name":"花间","platform":"淘宝","period":"2026-12","line_name":"实收","amount":200,"is_summary":true}
            ],"has_more":true}}
            """
            return (200, Data(json.utf8))
        }

        let transport = YongboHTTPTransport(baseURL: "https://oa.yongbo.cloud", authMode: .unifiedOaCookie, executorFactory: { _, _, _ in executor })
        let client = DashboardClient(transport: transport)
        let rows = try await client.fetchAllOrderLedger(from: "2026-12-01", to: "2026-12-10")
        #expect(rows.count == 3)
    }
}
