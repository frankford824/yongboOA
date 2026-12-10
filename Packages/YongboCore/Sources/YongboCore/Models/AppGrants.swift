import Foundation

/// 八个业务应用的授权码与等级。等级从低到高排列，`none` 表示不可进入。
public enum AppGrantCodes {
    public static let commerceOrders = "commerce_orders"
    public static let scmInventory = "scm_inventory"
    public static let designTasks = "design_tasks"
    public static let materialLibrary = "material_library"
    public static let customDelivery = "custom_delivery"
    public static let pieceworkSettlement = "piecework_settlement"
    public static let financeApproval = "finance_approval"
    public static let orgManagement = "org_management"

    public static let all: [String] = [
        commerceOrders,
        scmInventory,
        designTasks,
        materialLibrary,
        customDelivery,
        pieceworkSettlement,
        financeApproval,
        orgManagement
    ]

    public static func levels(for appCode: String) -> [String] {
        switch canonical(appCode) {
        case commerceOrders: [AppGrantLevels.none, AppGrantLevels.view]
        case scmInventory: [AppGrantLevels.none, AppGrantLevels.view, AppGrantLevels.manage]
        case designTasks: [AppGrantLevels.none, AppGrantLevels.requester, AppGrantLevels.designer, AppGrantLevels.manager]
        case materialLibrary: [AppGrantLevels.none, AppGrantLevels.view, AppGrantLevels.manage]
        case customDelivery: [AppGrantLevels.none, AppGrantLevels.submit, AppGrantLevels.manage]
        case pieceworkSettlement: [AppGrantLevels.none, AppGrantLevels.selfOnly, AppGrantLevels.settlement, AppGrantLevels.admin]
        case financeApproval: [AppGrantLevels.none, AppGrantLevels.submit, AppGrantLevels.approve]
        case orgManagement: [AppGrantLevels.none, AppGrantLevels.hr, AppGrantLevels.executive, AppGrantLevels.superAdmin]
        default: [AppGrantLevels.none]
        }
    }

    public static func isGranted(_ level: String?) -> Bool {
        guard let trimmed = level?.trimmingCharacters(in: .whitespacesAndNewlines), !trimmed.isEmpty else {
            return false
        }
        return trimmed.lowercased() != AppGrantLevels.none
    }

    public static func canonical(_ appCode: String?) -> String {
        guard let trimmed = appCode?.trimmingCharacters(in: .whitespacesAndNewlines), !trimmed.isEmpty else {
            return ""
        }
        if let match = all.first(where: { $0.caseInsensitiveCompare(trimmed) == .orderedSame }) {
            return match
        }
        return trimmed
    }
}

public enum AppGrantLevels {
    public static let none = "none"
    public static let view = "view"
    public static let manage = "manage"
    public static let requester = "requester"
    public static let designer = "designer"
    public static let manager = "manager"
    public static let submit = "submit"
    public static let selfOnly = "self"
    public static let settlement = "settlement"
    public static let admin = "admin"
    public static let approve = "approve"
    public static let hr = "hr"
    public static let executive = "executive"
    public static let superAdmin = "super"
}

/// 当前账号生效的应用等级与数据可见范围。
public struct AppGrantEvaluation: Equatable, Sendable {
    public let apps: [String: String]
    public let visibility: DataVisibilityDTO

    public init(apps: [String: String], visibility: DataVisibilityDTO) {
        self.apps = apps
        self.visibility = visibility
    }

    public func level(for appCode: String) -> String {
        let canonical = AppGrantCodes.canonical(appCode)
        return apps[canonical] ?? AppGrantLevels.none
    }

    public func isGranted(_ appCode: String) -> Bool {
        AppGrantCodes.isGranted(level(for: appCode))
    }

    public func hasAtLeast(_ appCode: String, minimumLevel: String) -> Bool {
        let order = AppGrantCodes.levels(for: appCode)
        let current = level(for: appCode)
        guard let curIdx = order.firstIndex(where: { $0.caseInsensitiveCompare(current) == .orderedSame }),
              let minIdx = order.firstIndex(where: { $0.caseInsensitiveCompare(minimumLevel) == .orderedSame }) else {
            return false
        }
        return curIdx >= minIdx
    }

    /// 判断业务导航模块是否应对当前用户可见（对齐最新 6023fe7 四域 13 模块权限矩阵）。
    public func canAccess(module: OaModule) -> Bool {
        switch module {
        case .work, .im, .inbox:
            return true
        case .orders, .recon, .dash:
            return isGranted(AppGrantCodes.commerceOrders)
        case .goods:
            return isGranted(AppGrantCodes.scmInventory)
        case .tasks:
            return isGranted(AppGrantCodes.designTasks)
        case .assets:
            return isGranted(AppGrantCodes.materialLibrary)
        case .delivery:
            return isGranted(AppGrantCodes.customDelivery)
        case .settle:
            return isGranted(AppGrantCodes.pieceworkSettlement)
        case .approve:
            return isGranted(AppGrantCodes.financeApproval)
        case .people:
            return isGranted(AppGrantCodes.orgManagement)
        }
    }

    /// 是否应在侧边栏顶部渲染店铺范围选择器（无电商/供应链/组织店铺范围的账号不展示）。
    public var showShopScopeSelector: Bool {
        let mode = visibility.shopScopeMode.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if mode == "none" {
            return false
        }
        return isGranted(AppGrantCodes.commerceOrders)
            || isGranted(AppGrantCodes.scmInventory)
            || isGranted(AppGrantCodes.orgManagement)
    }

    public var canViewCostData: Bool {
        visibility.canViewCost
    }
}

/// 由会话身份计算生效授权：
/// - `actor.grantedApps` 非空时整体覆盖等级；
/// - 为空时按超级管理员、运营、设计师、交稿、仓储只读、结算以及旧版动作回推。
public enum AppGrantEvaluator {
    public static func evaluate(
        actor: OaActorDTO?,
        access: FrontendAccessDTO? = nil,
        bootstrap: AssetWorkbenchBootstrapDTO? = nil
    ) -> AppGrantEvaluation {
        let explicit = actor?.grantedApps
        let hasExplicit = (explicit?.isEmpty == false)
        let apps = hasExplicit ? fromExplicit(explicit!) : deriveApps(actor: actor, access: access, bootstrap: bootstrap)
        let visibility: DataVisibilityDTO = if let explicitVis = actor?.dataVisibility {
            normalizeVisibility(explicitVis)
        } else {
            deriveVisibility(actor: actor, access: access, bootstrap: bootstrap)
        }
        return AppGrantEvaluation(apps: apps, visibility: visibility)
    }

    private static func blankApps() -> [String: String] {
        var dict: [String: String] = [:]
        for code in AppGrantCodes.all {
            dict[code] = AppGrantLevels.none
        }
        return dict
    }

    private static func fromExplicit(_ granted: [String: String]) -> [String: String] {
        var apps = blankApps()
        for (rawKey, rawValue) in granted {
            let code = AppGrantCodes.canonical(rawKey)
            if code.isEmpty { continue }
            let normalized = rawValue.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
            apps[code] = normalized.isEmpty ? AppGrantLevels.none : normalized
        }
        return apps
    }

    private static func deriveApps(
        actor: OaActorDTO?,
        access: FrontendAccessDTO?,
        bootstrap: AssetWorkbenchBootstrapDTO?
    ) -> [String: String] {
        var apps = blankApps()
        for role in collectRoles(actor: actor, access: access, bootstrap: bootstrap) {
            applyRole(&apps, role: role)
        }

        if hasAction(actor: actor, access: access, bootstrap: bootstrap, key: "finance.approve")
            || hasAction(actor: actor, access: access, bootstrap: bootstrap, key: "finance.review") {
            raise(&apps, appCode: AppGrantCodes.financeApproval, level: AppGrantLevels.approve)
        } else if hasAction(actor: actor, access: access, bootstrap: bootstrap, key: "finance.submit")
            || hasAction(actor: actor, access: access, bootstrap: bootstrap, key: "finance.create") {
            raise(&apps, appCode: AppGrantCodes.financeApproval, level: AppGrantLevels.submit)
        }

        if hasAction(actor: actor, access: access, bootstrap: bootstrap, key: "people.manage") {
            raise(&apps, appCode: AppGrantCodes.orgManagement, level: AppGrantLevels.hr)
        }

        if hasCap(bootstrap: bootstrap, key: "client_materials.manage")
            || hasCap(bootstrap: bootstrap, key: "asset.publish") {
            raise(&apps, appCode: AppGrantCodes.materialLibrary, level: AppGrantLevels.manage)
        }

        return apps
    }

    private static func applyRole(_ apps: inout [String: String], role: String) {
        switch role {
        case "super_admin", "superadmin":
            raise(&apps, appCode: AppGrantCodes.commerceOrders, level: AppGrantLevels.view)
            raise(&apps, appCode: AppGrantCodes.scmInventory, level: AppGrantLevels.manage)
            raise(&apps, appCode: AppGrantCodes.designTasks, level: AppGrantLevels.manager)
            raise(&apps, appCode: AppGrantCodes.materialLibrary, level: AppGrantLevels.manage)
            raise(&apps, appCode: AppGrantCodes.customDelivery, level: AppGrantLevels.manage)
            raise(&apps, appCode: AppGrantCodes.pieceworkSettlement, level: AppGrantLevels.admin)
            raise(&apps, appCode: AppGrantCodes.financeApproval, level: AppGrantLevels.approve)
            raise(&apps, appCode: AppGrantCodes.orgManagement, level: AppGrantLevels.superAdmin)
        case "operations", "operator", "ops":
            raise(&apps, appCode: AppGrantCodes.commerceOrders, level: AppGrantLevels.view)
            raise(&apps, appCode: AppGrantCodes.scmInventory, level: AppGrantLevels.view)
            raise(&apps, appCode: AppGrantCodes.designTasks, level: AppGrantLevels.requester)
            raise(&apps, appCode: AppGrantCodes.materialLibrary, level: AppGrantLevels.view)
            raise(&apps, appCode: AppGrantCodes.financeApproval, level: AppGrantLevels.submit)
        case "designer", "design":
            raise(&apps, appCode: AppGrantCodes.designTasks, level: AppGrantLevels.designer)
            raise(&apps, appCode: AppGrantCodes.materialLibrary, level: AppGrantLevels.view)
            raise(&apps, appCode: AppGrantCodes.pieceworkSettlement, level: AppGrantLevels.selfOnly)
        case "asset_submitter":
            raise(&apps, appCode: AppGrantCodes.materialLibrary, level: AppGrantLevels.view)
            raise(&apps, appCode: AppGrantCodes.customDelivery, level: AppGrantLevels.submit)
            raise(&apps, appCode: AppGrantCodes.pieceworkSettlement, level: AppGrantLevels.selfOnly)
        case "warehouse_asset_reader", "warehouse":
            raise(&apps, appCode: AppGrantCodes.scmInventory, level: AppGrantLevels.view)
            raise(&apps, appCode: AppGrantCodes.materialLibrary, level: AppGrantLevels.view)
        case "asset_settlement":
            raise(&apps, appCode: AppGrantCodes.materialLibrary, level: AppGrantLevels.view)
            raise(&apps, appCode: AppGrantCodes.pieceworkSettlement, level: AppGrantLevels.settlement)
        case "asset_manager":
            raise(&apps, appCode: AppGrantCodes.materialLibrary, level: AppGrantLevels.manage)
            raise(&apps, appCode: AppGrantCodes.customDelivery, level: AppGrantLevels.manage)
        case "asset_template_admin":
            raise(&apps, appCode: AppGrantCodes.pieceworkSettlement, level: AppGrantLevels.settlement)
        case "purchase":
            raise(&apps, appCode: AppGrantCodes.scmInventory, level: AppGrantLevels.manage)
        case "finance":
            raise(&apps, appCode: AppGrantCodes.financeApproval, level: AppGrantLevels.approve)
        case "hr", "hr_admin":
            raise(&apps, appCode: AppGrantCodes.orgManagement, level: AppGrantLevels.hr)
            if role == "hr_admin" {
                raise(&apps, appCode: AppGrantCodes.pieceworkSettlement, level: AppGrantLevels.settlement)
            }
        case "executive":
            raise(&apps, appCode: AppGrantCodes.orgManagement, level: AppGrantLevels.executive)
            raise(&apps, appCode: AppGrantCodes.commerceOrders, level: AppGrantLevels.view)
        default:
            break
        }
    }

    private static func deriveVisibility(
        actor: OaActorDTO?,
        access: FrontendAccessDTO?,
        bootstrap: AssetWorkbenchBootstrapDTO?
    ) -> DataVisibilityDTO {
        var shop = 0
        var people = 0
        var cost = false
        for role in collectRoles(actor: actor, access: access, bootstrap: bootstrap) {
            switch role {
            case "super_admin", "superadmin", "executive":
                shop = max(shop, 2)
                people = max(people, 2)
                cost = true
            case "operations", "operator", "ops":
                shop = max(shop, 1)
                cost = true
            case "warehouse_asset_reader", "warehouse":
                shop = max(shop, 1)
            case "asset_settlement", "hr", "hr_admin":
                people = max(people, 1)
            default:
                break
            }
        }

        if access?.isDepartmentAdmin == true
            || hasAction(actor: actor, access: access, bootstrap: bootstrap, key: "people.manage") {
            people = max(people, 1)
        }

        let settlementVisible = bootstrap?.profile?.settlementVisible ?? true
        let shopMode = switch shop {
        case 2: "all"
        case 1: "assigned"
        default: "none"
        }
        let peopleScope = switch people {
        case 2: "company"
        case 1: "department"
        default: "self"
        }
        return DataVisibilityDTO(
            shopScopeMode: shopMode,
            canViewCost: cost,
            settlementVisible: settlementVisible,
            peopleScope: peopleScope
        )
    }

    private static func normalizeVisibility(_ source: DataVisibilityDTO) -> DataVisibilityDTO {
        var shop = source.shopScopeMode.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if shop != "none" && shop != "assigned" && shop != "all" {
            shop = "assigned"
        }
        var people = source.peopleScope.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if people != "self" && people != "department" && people != "company" {
            people = "self"
        }
        return DataVisibilityDTO(
            shopScopeMode: shop,
            canViewCost: source.canViewCost,
            settlementVisible: source.settlementVisible,
            peopleScope: people
        )
    }

    private static func collectRoles(
        actor: OaActorDTO?,
        access: FrontendAccessDTO?,
        bootstrap: AssetWorkbenchBootstrapDTO?
    ) -> Set<String> {
        var roles = Set<String>()
        func addMany(_ values: [String]?) {
            guard let values else { return }
            for value in values {
                let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
                if !trimmed.isEmpty { roles.insert(trimmed) }
            }
        }
        addMany(actor?.roles)
        addMany(access?.roles)
        addMany(bootstrap?.access?.assetRoles)
        if actor?.superAdmin == true || access?.isSuperAdmin == true {
            roles.insert("super_admin")
        }
        if bootstrap?.isAdmin == true || bootstrap?.access?.isAdminShell == true {
            roles.insert("asset_manager")
        }
        return roles
    }

    private static func hasAction(
        actor: OaActorDTO?,
        access: FrontendAccessDTO?,
        bootstrap: AssetWorkbenchBootstrapDTO?,
        key: String
    ) -> Bool {
        if let actions = actor?.actions {
            for (k, allowed) in actions where allowed && k.caseInsensitiveCompare(key) == .orderedSame {
                return true
            }
        }
        if let accessActions = access?.actions,
           accessActions.contains(where: { $0.caseInsensitiveCompare(key) == .orderedSame }) {
            return true
        }
        return hasCap(bootstrap: bootstrap, key: key)
    }

    private static func hasCap(bootstrap: AssetWorkbenchBootstrapDTO?, key: String) -> Bool {
        if let caps = bootstrap?.capabilities,
           caps.contains(where: { $0.caseInsensitiveCompare(key) == .orderedSame }) {
            return true
        }
        if let nested = bootstrap?.access?.capabilities,
           nested.contains(where: { $0.caseInsensitiveCompare(key) == .orderedSame }) {
            return true
        }
        return false
    }

    private static func raise(_ apps: inout [String: String], appCode: String, level: String) {
        let current = apps[appCode] ?? AppGrantLevels.none
        apps[appCode] = maxLevel(appCode: appCode, left: current, right: level)
    }

    private static func maxLevel(appCode: String, left: String, right: String) -> String {
        let order = AppGrantCodes.levels(for: appCode)
        let leftRank = rank(order: order, level: left)
        let rightRank = rank(order: order, level: right)
        return leftRank >= rightRank
            ? canonicalLevel(order: order, level: left)
            : canonicalLevel(order: order, level: right)
    }

    private static func rank(order: [String], level: String) -> Int {
        order.firstIndex(where: { $0.caseInsensitiveCompare(level) == .orderedSame }) ?? 0
    }

    private static func canonicalLevel(order: [String], level: String) -> String {
        if let match = order.first(where: { $0.caseInsensitiveCompare(level) == .orderedSame }) {
            return match
        }
        let trimmed = level.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        return trimmed.isEmpty ? AppGrantLevels.none : trimmed
    }
}
