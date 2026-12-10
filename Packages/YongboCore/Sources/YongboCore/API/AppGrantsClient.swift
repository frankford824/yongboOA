import Foundation

/// 应用授权目录、人员授权读写与预设套用客户端（兼容精简/完整目录结构与本地回退目录）。
public struct AppGrantsClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    public func getCatalog() async -> AppCatalogDTO {
        let fallback = AppGrantsCatalogDefaults.buildDefault()
        do {
            let rawData = try await transport.sendRawJSON(
                method: "GET",
                pathAndQuery: "/oa-api/apps/catalog",
                pathTemplate: "/oa-api/apps/catalog"
            )
            guard let root = try JSONSerialization.jsonObject(with: rawData) as? [String: Any],
                  let dataObj = root["data"] as? [String: Any] else {
                return fallback
            }

            let defaultByCode = Dictionary(
                uniqueKeysWithValues: fallback.apps.map { ($0.appCode.lowercased(), $0) }
            )

            var apps: [AppCatalogItemDTO] = []
            if let appsArr = dataObj["apps"] as? [[String: Any]] {
                for item in appsArr {
                    let rawCode = (item["app_code"] as? String) ?? (item["code"] as? String)
                    guard let code = rawCode?.trimmingCharacters(in: .whitespacesAndNewlines), !code.isEmpty else { continue }
                    let def = defaultByCode[code.lowercased()]

                    let name: String = {
                        if let defName = def?.name { return defName }
                        if let n = item["name"] as? String, !n.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { return n }
                        return code
                    }()
                    let group = (item["group"] as? String).flatMap { $0.isEmpty ? nil : $0 } ?? def?.group ?? ""
                    let desc = (item["description"] as? String).flatMap { $0.isEmpty ? nil : $0 } ?? def?.description ?? ""

                    var levels: [AppLevelOptionDTO] = []
                    if let rawLevels = item["levels"] as? [Any] {
                        for lv in rawLevels {
                            if let val = lv as? String {
                                let defLv = def?.levels.first { $0.value.caseInsensitiveCompare(val) == .orderedSame }
                                levels.append(defLv ?? AppLevelOptionDTO(value: val, label: val))
                            } else if let lvObj = lv as? [String: Any] {
                                let val = lvObj["value"] as? String ?? ""
                                let lbl = lvObj["label"] as? String ?? val
                                let ld = lvObj["description"] as? String ?? ""
                                levels.append(AppLevelOptionDTO(value: val, label: lbl, description: ld))
                            }
                        }
                    }
                    if levels.isEmpty, let def { levels = def.levels }

                    apps.append(AppCatalogItemDTO(
                        appCode: code,
                        name: name,
                        group: group,
                        description: desc,
                        levels: levels
                    ))
                }
            }

            var presets: [AppGrantPresetDTO] = []
            if let presetsObj = dataObj["presets"],
               JSONSerialization.isValidJSONObject(presetsObj),
               let presetsData = try? JSONSerialization.data(withJSONObject: presetsObj),
               let decoded = try? YongboJSON.decoder.decode([AppGrantPresetDTO].self, from: presetsData) {
                presets = decoded
            }

            return AppCatalogDTO(
                apps: apps.isEmpty ? fallback.apps : apps,
                presets: presets.isEmpty ? fallback.presets : presets
            )
        } catch {
            return fallback
        }
    }

    public func getUserGrants(userId: Int64) async throws -> UserAppGrantsDTO? {
        do {
            let resp: ApiDataEnvelope<UserAppGrantsDTO> = try await transport.sendJSON(
                method: "GET",
                pathAndQuery: "/oa-api/people/\(userId)/app-grants",
                pathTemplate: "/oa-api/people/{userId}/app-grants"
            )
            return resp.data
        } catch let err as YongboAPIError where err.isNotFound {
            return nil
        }
    }

    public func saveUserGrants(userId: Int64, request: SaveUserAppGrantsRequestDTO) async throws -> UserAppGrantsDTO? {
        let resp: ApiDataEnvelope<UserAppGrantsDTO> = try await transport.sendJSON(
            method: "PUT",
            pathAndQuery: "/oa-api/people/\(userId)/app-grants",
            pathTemplate: "/oa-api/people/{userId}/app-grants",
            body: request
        )
        return resp.data
    }

    public func applyPreset(userId: Int64, presetCode: String, reason: String? = nil) async throws -> UserAppGrantsDTO? {
        let trimmed = presetCode.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else {
            throw YongboAPIError(info: ApiErrorInfo(
                statusCode: 400,
                code: "INVALID_PRESET",
                message: "请指定授权预设。",
                traceId: "",
                method: "POST",
                pathTemplate: "/oa-api/people/{userId}/app-grants/apply-preset"
            ))
        }

        struct ApplyPresetBody: Encodable, Sendable {
            let preset_code: String
            let reason: String?
        }

        let resp: ApiDataEnvelope<UserAppGrantsDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/oa-api/people/\(userId)/app-grants/apply-preset",
            pathTemplate: "/oa-api/people/{userId}/app-grants/apply-preset",
            body: ApplyPresetBody(preset_code: trimmed, reason: reason)
        )
        return resp.data
    }
}

/// 旧版服务未提供 `/oa-api/apps/catalog` 时使用的内置目录，等级与六类岗位预设与 `AppGrantEvaluator` 完全一致。
public enum AppGrantsCatalogDefaults {
    public static func buildDefault() -> AppCatalogDTO {
        AppCatalogDTO(
            apps: [
                app(AppGrantCodes.commerceOrders, "订单与履约", "电商与供应链", "查看订单、履约进度，以及店铺对账与经营看板。"),
                app(AppGrantCodes.scmInventory, "供应链与库存", "电商与供应链", "查看或管理库存、采购与供应链全景。"),
                app(AppGrantCodes.designTasks, "设计任务", "商品视觉与素材", "发起设计需求、执行设计或管理设计任务。"),
                app(AppGrantCodes.materialLibrary, "成品素材库", "商品视觉与素材", "查看或管理已归档的成品素材。"),
                app(AppGrantCodes.customDelivery, "定制交稿台", "定制交付与计件", "提交定制交稿，或管理交稿目录。"),
                app(AppGrantCodes.pieceworkSettlement, "计件与结算", "定制交付与计件", "查看本人计件，或办理、管理结算。"),
                app(AppGrantCodes.financeApproval, "财务审批", "中台与管理", "提交费用单据，或审批财务申请。"),
                app(AppGrantCodes.orgManagement, "组织与人员", "中台与管理", "办理人事，或管理组织与应用授权。")
            ],
            presets: [
                preset("super_admin", "超级管理员", "可进入全部业务，并管理组织与授权。"),
                preset("operations", "运营", "查看订单、库存与素材，可提设计需求和费用。"),
                preset("designer", "设计师", "执行设计任务，查看素材，并看到本人计件。"),
                preset("asset_submitter", "交稿人员", "提交定制交稿，查看素材，并看到本人计件。"),
                preset("warehouse_asset_reader", "仓储只读", "查看库存与成品素材，不能改数。"),
                preset("asset_settlement", "结算专员", "办理计件结算，并查看相关素材。")
            ]
        )
    }

    private static func app(_ code: String, _ name: String, _ group: String, _ description: String) -> AppCatalogItemDTO {
        AppCatalogItemDTO(
            appCode: code,
            name: name,
            group: group,
            description: description,
            levels: AppGrantCodes.levels(for: code).map { value in
                AppLevelOptionDTO(
                    value: value,
                    label: levelLabel(appCode: code, level: value),
                    description: levelDescription(appCode: code, level: value)
                )
            }
        )
    }

    private static func preset(_ code: String, _ name: String, _ description: String) -> AppGrantPresetDTO {
        let eval = AppGrantEvaluator.evaluate(actor: OaActorDTO(roles: [code]))
        return AppGrantPresetDTO(
            code: code,
            name: name,
            description: description,
            apps: eval.apps,
            dataVisibility: eval.visibility
        )
    }

    public static func levelLabel(appCode: String, level: String) -> String {
        switch level {
        case AppGrantLevels.none: "不可用"
        case AppGrantLevels.view: "查看"
        case AppGrantLevels.manage: "管理"
        case AppGrantLevels.requester: "提需求"
        case AppGrantLevels.designer: "设计执行"
        case AppGrantLevels.manager: "设计管理"
        case AppGrantLevels.submit: appCode == AppGrantCodes.financeApproval ? "提交" : "提交交稿"
        case AppGrantLevels.selfOnly: "仅本人"
        case AppGrantLevels.settlement: "办理结算"
        case AppGrantLevels.admin: "结算管理"
        case AppGrantLevels.approve: "审批"
        case AppGrantLevels.hr: "人事"
        case AppGrantLevels.executive: "高管"
        case AppGrantLevels.superAdmin: "超级管理"
        default: level
        }
    }

    public static func levelDescription(appCode: String, level: String) -> String {
        if level == AppGrantLevels.none { return "不能进入该应用。" }
        switch (appCode, level) {
        case (AppGrantCodes.commerceOrders, AppGrantLevels.view): return "可查看订单、对账与经营看板。"
        case (AppGrantCodes.scmInventory, AppGrantLevels.view): return "可查看库存与供应链。"
        case (AppGrantCodes.scmInventory, AppGrantLevels.manage): return "可管理库存、采购与供应链。"
        case (AppGrantCodes.designTasks, AppGrantLevels.requester): return "可发起设计需求。"
        case (AppGrantCodes.designTasks, AppGrantLevels.designer): return "可领取并完成设计任务。"
        case (AppGrantCodes.designTasks, AppGrantLevels.manager): return "可分派并管理设计任务。"
        case (AppGrantCodes.materialLibrary, AppGrantLevels.view): return "可查看成品素材。"
        case (AppGrantCodes.materialLibrary, AppGrantLevels.manage): return "可管理成品素材。"
        case (AppGrantCodes.customDelivery, AppGrantLevels.submit): return "可提交定制交稿。"
        case (AppGrantCodes.customDelivery, AppGrantLevels.manage): return "可管理交稿目录与交稿。"
        case (AppGrantCodes.pieceworkSettlement, AppGrantLevels.selfOnly): return "只能查看本人计件。"
        case (AppGrantCodes.pieceworkSettlement, AppGrantLevels.settlement): return "可办理计件结算。"
        case (AppGrantCodes.pieceworkSettlement, AppGrantLevels.admin): return "可管理结算规则与结果。"
        case (AppGrantCodes.financeApproval, AppGrantLevels.submit): return "可提交财务申请。"
        case (AppGrantCodes.financeApproval, AppGrantLevels.approve): return "可审批财务申请。"
        case (AppGrantCodes.orgManagement, AppGrantLevels.hr): return "可办理组织与人员事务。"
        case (AppGrantCodes.orgManagement, AppGrantLevels.executive): return "可查看公司范围的组织信息。"
        case (AppGrantCodes.orgManagement, AppGrantLevels.superAdmin): return "可管理组织，并分配应用授权。"
        default: return ""
        }
    }
}
