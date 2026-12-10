import Foundation
import Testing
@testable import YongboCore

@Suite("审批智能文本解析与财务人事 DTO")
struct FinanceAndPeopleTests {
    @Test("ApprovalTextParser 提取金额、收款户名、银行账号、开户行与事由")
    func approvalTextParsing() {
        let sample = """
        事由：山野旗舰店春季打样纸材采购
        收款人：杭州永昌纸业有限公司
        开户行：招商银行杭州西湖支行
        账号：6225880112345678
        合计金额：¥2,760.50
        """
        let parsed = ApprovalTextParser.parse(sample)
        #expect(parsed.amountYuan == Decimal(string: "2760.50"))
        #expect(parsed.payeeName == "杭州永昌纸业有限公司")
        #expect(parsed.payeeAccount == "6225880112345678")
        #expect(parsed.bankName == "招商银行杭州西湖支行")
        #expect(parsed.suggestedTitle == "山野旗舰店春季打样纸材采购")
    }
}
