import Foundation

public struct DemoWorkspaceSnapshot: Sendable {
    public let shops: [OaShopRecord]
    public let tasks: [DesignTask]
    public let bills: [ApprovalBill]
    public let alerts: [OaDataAlertRecord]
    public let notifications: [NotificationItem]

    public init(
        shops: [OaShopRecord],
        tasks: [DesignTask],
        bills: [ApprovalBill],
        alerts: [OaDataAlertRecord],
        notifications: [NotificationItem]
    ) {
        self.shops = shops
        self.tasks = tasks
        self.bills = bills
        self.alerts = alerts
        self.notifications = notifications
    }
}

/// 与 Windows 端对齐的离线演示数据种子（包含 6 类岗位预设会话，便于无网状态下验证权限裁剪与四域工作台）。
public enum DemoDataSeeder {
    public static func makeDemoSession(presetCode: String = "executive") -> SessionBootstrapSnapshot {
        let catalog = AppGrantsCatalogDefaults.buildDefault()
        let preset = catalog.presets.first { $0.code.caseInsensitiveCompare(presetCode) == .orderedSame }
            ?? catalog.presets.first!

        let displayName = switch preset.code {
        case "operations": "陈安（演示·运营）"
        case "designer": "林禾（演示·设计师）"
        case "custom_delivery": "周墨（演示·外包交稿）"
        case "warehouse": "赵明（演示·仓储）"
        case "settlement_hr": "周宁（演示·人事财务）"
        default: "沈青（演示·管理层）"
        }

        let user = WorkflowUserDTO(
            id: 1001,
            username: "demo_\(preset.code)",
            displayName: displayName,
            department: preset.name,
            roles: [preset.code],
            frontendAccess: FrontendAccessDTO(
                isSuperAdmin: preset.code == "executive",
                department: preset.name,
                roles: [preset.code]
            )
        )

        let actor = OaActorDTO(
            id: 1001,
            name: displayName,
            department: preset.name,
            superAdmin: preset.code == "executive",
            roles: [preset.code],
            grantedApps: preset.apps,
            dataVisibility: preset.dataVisibility
        )

        return SessionBootstrapSnapshot(user: user, oaActor: actor)
    }

    public static func createSnapshot(now: Date = Date()) -> DemoWorkspaceSnapshot {
        let cal = Calendar.current
        let fiveMinAgo = now.addingTimeInterval(-300)
        let fortyMinAgo = now.addingTimeInterval(-2400)
        let yesterday = cal.date(byAdding: .day, value: -1, to: now) ?? now.addingTimeInterval(-86400)
        let threeDaysAgo = cal.date(byAdding: .day, value: -3, to: now) ?? now.addingTimeInterval(-259200)
        let lastMonth = cal.date(byAdding: .day, value: -35, to: now) ?? now.addingTimeInterval(-3024000)

        let shops: [OaShopRecord] = [
            OaShopRecord(shopId: "S-101", shopName: "山野旗舰店", platform: "天猫"),
            OaShopRecord(shopId: "S-102", shopName: "花间设计店", platform: "淘宝"),
            OaShopRecord(shopId: "S-103", shopName: "漫游工作室", platform: "小红书")
        ]

        let tasks: [DesignTask] = [
            DesignTask(backendId: 101, id: "RW-1203-0068", title: "山野集市 · 春季主视觉", shop: "山野旗舰店", assignee: "林禾", state: "待审核", dueLabel: "今天 14:30", version: 4, specIndex: 1),
            DesignTask(backendId: 102, id: "RW-1203-0069", title: "花间来信 · 婚礼迎宾牌", shop: "花间设计店", assignee: "沈青", state: "设计中", dueLabel: "今天 15:00", version: 3, specIndex: 0),
            DesignTask(backendId: 103, id: "RW-1203-0071", title: "海岸假日 · 橱窗海报", shop: "山野旗舰店", assignee: "林禾", state: "已退回", dueLabel: "明天", version: 2, specIndex: 0),
            DesignTask(backendId: 104, id: "RW-1203-0075", title: "周末去野 · 露营指引牌", shop: "漫游工作室", assignee: "陈安", state: "待审核", dueLabel: "明天", version: 3, specIndex: 1)
        ]

        let bills: [ApprovalBill] = [
            ApprovalBill(id: "F-1203-018", title: "客户打样差旅", applicant: "陈安", amount: "486.00", amountCents: 48600, state: "待审批", note: "现场核对山野集市春季主视觉特种纸样"),
            ApprovalBill(id: "F-1202-012", title: "十二月纸材采购", applicant: "林禾", amount: "2,760.00", amountCents: 276000, state: "待审批", note: "300g 艺术棉纸与哑膜打样备料"),
            ApprovalBill(id: "F-1201-006", title: "样品快递", applicant: "沈青", amount: "96.00", amountCents: 9600, state: "已付款", note: "寄往花间设计店门头样稿")
        ]

        let alerts: [OaDataAlertRecord] = [
            OaDataAlertRecord(id: "a1", title: "山野旗舰店 3 个 SKU 成本缺失", detail: "对账毛利覆盖率 88.4%，建议前往店铺对账补录参考成本。", severity: "warning", targetModule: .recon),
            OaDataAlertRecord(id: "a2", title: "300g 艺术棉纸安全库存不足", detail: "当前可用库存 42 张，低于安全阈值 100 张。", severity: "critical", targetModule: .goods),
            OaDataAlertRecord(id: "a3", title: "12 月第 1 期计件批次待复核", detail: "含 14 位设计师与 3 条自助补录待确认。", severity: "info", targetModule: .settle)
        ]

        let notifications: [NotificationItem] = NotificationHelper.sort([
            NotificationItem(
                id: "demo-1",
                backendId: 1,
                sourceKind: "main",
                notificationType: "task_rejected",
                priority: .urgent,
                category: "任务协作",
                referenceCode: "RW-1203-0071",
                title: "橱窗海报被退回，需调整安全区",
                subtitle: "RW-1203-0071 · 海岸假日 · v2 · 图1",
                detailSummary: "沈青退回了《海岸假日 · 橱窗海报》v2：图1 海岸线色阶偏暗，门头灯箱打光后会发灰，请提亮 10% 并收紧出血安全区至 12mm。",
                state: "未读",
                createdAt: fiveMinAgo,
                targetModule: .tasks,
                targetTaskIndex: 2,
                isRead: false
            ),
            NotificationItem(
                id: "demo-2",
                backendId: 2,
                sourceKind: "finance",
                notificationType: "finance_todo",
                priority: .high,
                category: "财务审批",
                referenceCode: "F-1203-018",
                title: "差旅报销单待您审批",
                subtitle: "F-1203-018 · 陈安 · ¥486.00",
                detailSummary: "陈安提交了《客户打样差旅》报销申请，金额 ¥486.00，用于现场核对山野集市春季主视觉特种纸样。",
                state: "待审批",
                createdAt: fortyMinAgo,
                targetModule: .approve,
                targetTaskIndex: 0,
                isRead: false
            ),
            NotificationItem(
                id: "demo-3",
                backendId: 3,
                sourceKind: "workbench",
                notificationType: "settlement_batch_generated",
                priority: .high,
                category: "计件结算",
                referenceCode: "SET-202612-01",
                title: "12 月第 1 期计件结算批次已生成",
                subtitle: "SET-202612-01 · 共 14 人 · 含 3 条补录",
                detailSummary: "计件批次 SET-202612-01 已完成汇总计算，包含 14 名设计师与外包成员，请核对补录附件后确认发放。",
                state: "未读",
                createdAt: yesterday,
                targetModule: .settle,
                targetTaskIndex: 0,
                isRead: false
            ),
            NotificationItem(
                id: "demo-4",
                backendId: 4,
                sourceKind: "main",
                notificationType: "oa_contract_expiring",
                priority: .urgent,
                category: "人事提醒",
                referenceCode: "EMP-0068",
                title: "员工劳动合同即将到期",
                subtitle: "EMP-0068 · 林禾 · 剩余 21 天",
                detailSummary: "设计一组林禾的劳动合同将于 21 天后到期，请前往组织与人员模块发起续签流程。",
                state: "已读",
                createdAt: threeDaysAgo,
                targetModule: .people,
                targetTaskIndex: 0,
                isRead: true
            ),
            NotificationItem(
                id: "demo-5",
                backendId: 5,
                sourceKind: "workbench",
                notificationType: "asset_uploaded",
                priority: .normal,
                category: "定制交稿",
                referenceCode: "DLV-1128-09",
                title: "定制交稿文件已完成归档",
                subtitle: "DLV-1128-09 · 花间设计店 · 12 个文件",
                detailSummary: "花间设计店 11 月婚礼迎宾牌定制稿件已通过质检并归档至成品素材库。",
                state: "已读",
                createdAt: lastMonth,
                targetModule: .delivery,
                targetTaskIndex: 0,
                isRead: true
            )
        ], mode: .time)

        return DemoWorkspaceSnapshot(
            shops: shops,
            tasks: tasks,
            bills: bills,
            alerts: alerts,
            notifications: notifications
        )
    }
}
