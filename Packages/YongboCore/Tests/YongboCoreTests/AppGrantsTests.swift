import Foundation
import Testing
@testable import YongboCore

@Suite("AppGrants 权限评估与目录回退")
struct AppGrantsTests {
    @Test("显式 granted_apps 整体覆盖旧版 super_admin 角色")
    func explicitGrantedAppsOverrideLegacySuperAdmin() {
        let actor = OaActorDTO(
            superAdmin: true,
            roles: ["super_admin"],
            grantedApps: [
                "design_tasks": "designer",
                "material_library": "VIEW"
            ],
            dataVisibility: DataVisibilityDTO(
                shopScopeMode: "none",
                canViewCost: false,
                settlementVisible: false,
                peopleScope: "self"
            )
        )

        let eval = AppGrantEvaluator.evaluate(actor: actor, access: FrontendAccessDTO(isSuperAdmin: true))

        #expect(eval.level(for: AppGrantCodes.designTasks) == AppGrantLevels.designer)
        #expect(eval.level(for: AppGrantCodes.materialLibrary) == AppGrantLevels.view)
        #expect(eval.level(for: AppGrantCodes.commerceOrders) == AppGrantLevels.none)
        #expect(eval.level(for: AppGrantCodes.orgManagement) == AppGrantLevels.none)
        #expect(eval.visibility.shopScopeMode == "none")
        #expect(eval.visibility.canViewCost == false)
        #expect(eval.visibility.settlementVisible == false)
        #expect(eval.visibility.peopleScope == "self")
        #expect(eval.canAccess(module: .tasks) == true)
        #expect(eval.canAccess(module: .assets) == true)
        #expect(eval.canAccess(module: .orders) == false)
        #expect(eval.canAccess(module: .people) == false)
    }

    @Test("空 granted_apps 时自动回退到旧版角色推导")
    func emptyGrantedAppsFallBackToLegacy() {
        let actor = OaActorDTO(superAdmin: true, grantedApps: [:])
        let eval = AppGrantEvaluator.evaluate(actor: actor)

        #expect(eval.level(for: AppGrantCodes.orgManagement) == AppGrantLevels.superAdmin)
        #expect(eval.level(for: AppGrantCodes.commerceOrders) == AppGrantLevels.view)
        #expect(eval.visibility.shopScopeMode == "all")
        #expect(eval.visibility.canViewCost == true)
        #expect(eval.visibility.peopleScope == "company")
    }

    @Test("六类岗位旧版角色推导与可见范围一致")
    func legacyRolePersonas() {
        let ops = AppGrantEvaluator.evaluate(actor: OaActorDTO(roles: ["operations"]))
        #expect(ops.level(for: AppGrantCodes.commerceOrders) == AppGrantLevels.view)
        #expect(ops.level(for: AppGrantCodes.designTasks) == AppGrantLevels.requester)
        #expect(ops.level(for: AppGrantCodes.financeApproval) == AppGrantLevels.submit)
        #expect(ops.visibility.shopScopeMode == "assigned")
        #expect(ops.visibility.canViewCost == true)

        let designer = AppGrantEvaluator.evaluate(actor: OaActorDTO(roles: ["designer"]))
        #expect(designer.level(for: AppGrantCodes.designTasks) == AppGrantLevels.designer)
        #expect(designer.level(for: AppGrantCodes.pieceworkSettlement) == AppGrantLevels.selfOnly)
        #expect(designer.visibility.shopScopeMode == "none")
        #expect(designer.visibility.canViewCost == false)

        let settlement = AppGrantEvaluator.evaluate(actor: OaActorDTO(roles: ["asset_settlement"]))
        #expect(settlement.level(for: AppGrantCodes.pieceworkSettlement) == AppGrantLevels.settlement)
        #expect(settlement.visibility.peopleScope == "department")
    }

    @Test("旧版 actions 提升财务与人事权限但不会升级为超管")
    func legacyActionsRaiseWithoutSuper() {
        let actor = OaActorDTO(
            roles: ["designer"],
            actions: ["finance.approve": true, "people.manage": true, "finance.submit": true]
        )
        let eval = AppGrantEvaluator.evaluate(actor: actor)

        #expect(eval.level(for: AppGrantCodes.financeApproval) == AppGrantLevels.approve)
        #expect(eval.level(for: AppGrantCodes.orgManagement) == AppGrantLevels.hr)
        #expect(eval.visibility.peopleScope == "department")
        #expect(eval.hasAtLeast(AppGrantCodes.orgManagement, minimumLevel: AppGrantLevels.superAdmin) == false)
    }

    @Test("内置目录默认包含 8 个应用与 6 类岗位预设")
    func defaultCatalogCompleteness() {
        let catalog = AppGrantsCatalogDefaults.buildDefault()
        #expect(catalog.apps.count == 8)
        #expect(catalog.presets.count == 6)
    }
}
