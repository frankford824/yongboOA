import Foundation

// MARK: - Envelopes

public struct ApiDataEnvelope<T: Decodable & Sendable>: Decodable, Sendable {
    public let data: T?

    public init(data: T?) {
        self.data = data
    }
}

public struct PaginationMetaDTO: Equatable, Sendable, Codable {
    public var page: Int
    public var pageSize: Int
    public var total: Int64

    enum CodingKeys: String, CodingKey {
        case page
        case pageSize = "page_size"
        case total
    }

    public init(page: Int = 1, pageSize: Int = 50, total: Int64 = 0) {
        self.page = page
        self.pageSize = pageSize
        self.total = total
    }
}

public struct ApiPagedEnvelope<T: Decodable & Sendable>: Decodable, Sendable {
    public let data: [T]
    public let pagination: PaginationMetaDTO?

    enum CodingKeys: String, CodingKey {
        case data
        case pagination
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.data = (try? c.decode([T].self, forKey: .data)) ?? []
        self.pagination = try? c.decode(PaginationMetaDTO.self, forKey: .pagination)
    }
}

public struct ApiCursorEnvelope<T: Decodable & Sendable>: Decodable, Sendable {
    public let data: [T]
    public let nextCursor: String?

    enum CodingKeys: String, CodingKey {
        case data
        case nextCursor = "next_cursor"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.data = (try? c.decode([T].self, forKey: .data)) ?? []
        self.nextCursor = try? c.decode(String.self, forKey: .nextCursor)
    }
}

// MARK: - Identity, Auth & App Grants

public struct FrontendAccessDTO: Equatable, Sendable, Codable {
    public var isSuperAdmin: Bool
    public var isDepartmentAdmin: Bool
    public var department: String?
    public var team: String?
    public var roles: [String]
    public var scopes: [String]
    public var menus: [String]
    public var pages: [String]
    public var actions: [String]
    public var modules: [String]

    enum CodingKeys: String, CodingKey {
        case isSuperAdmin = "is_super_admin"
        case isDepartmentAdmin = "is_department_admin"
        case department, team, roles, scopes, menus, pages, actions, modules
    }

    public init(
        isSuperAdmin: Bool = false,
        isDepartmentAdmin: Bool = false,
        department: String? = nil,
        team: String? = nil,
        roles: [String] = [],
        scopes: [String] = [],
        menus: [String] = [],
        pages: [String] = [],
        actions: [String] = [],
        modules: [String] = []
    ) {
        self.isSuperAdmin = isSuperAdmin
        self.isDepartmentAdmin = isDepartmentAdmin
        self.department = department
        self.team = team
        self.roles = roles
        self.scopes = scopes
        self.menus = menus
        self.pages = pages
        self.actions = actions
        self.modules = modules
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        isSuperAdmin = (try? c.decode(Bool.self, forKey: .isSuperAdmin)) ?? false
        isDepartmentAdmin = (try? c.decode(Bool.self, forKey: .isDepartmentAdmin)) ?? false
        department = try? c.decode(String.self, forKey: .department)
        team = try? c.decode(String.self, forKey: .team)
        roles = (try? c.decode([String].self, forKey: .roles)) ?? []
        scopes = (try? c.decode([String].self, forKey: .scopes)) ?? []
        menus = (try? c.decode([String].self, forKey: .menus)) ?? []
        pages = (try? c.decode([String].self, forKey: .pages)) ?? []
        actions = (try? c.decode([String].self, forKey: .actions)) ?? []
        modules = (try? c.decode([String].self, forKey: .modules)) ?? []
    }
}

public struct WorkflowUserDTO: Equatable, Sendable, Codable {
    public var mustChangePassword: Bool
    public var id: Int64
    public var username: String
    public var account: String?
    public var employeeNo: Int?
    public var displayName: String?
    public var name: String?
    public var realName: String?
    public var department: String?
    public var departmentId: Int64?
    public var team: String?
    public var teamId: Int64?
    public var mobile: String?
    public var email: String?
    public var avatarUrl: String?
    public var status: String?
    public var roles: [String]
    public var frontendAccess: FrontendAccessDTO?

    enum CodingKeys: String, CodingKey {
        case mustChangePassword = "must_change_password"
        case id, username, account
        case employeeNo = "employee_no"
        case displayName = "display_name"
        case name
        case realName = "real_name"
        case department
        case departmentId = "department_id"
        case team
        case teamId = "team_id"
        case mobile, email
        case avatarUrl = "avatar_url"
        case status, roles
        case frontendAccess = "frontend_access"
    }

    public var effectiveName: String {
        for candidate in [displayName, realName, name] {
            if let s = candidate?.trimmingCharacters(in: .whitespacesAndNewlines), !s.isEmpty {
                return s
            }
        }
        return username
    }

    public init(
        mustChangePassword: Bool = false,
        id: Int64 = 0,
        username: String = "",
        account: String? = nil,
        employeeNo: Int? = nil,
        displayName: String? = nil,
        name: String? = nil,
        realName: String? = nil,
        department: String? = nil,
        departmentId: Int64? = nil,
        team: String? = nil,
        teamId: Int64? = nil,
        mobile: String? = nil,
        email: String? = nil,
        avatarUrl: String? = nil,
        status: String? = nil,
        roles: [String] = [],
        frontendAccess: FrontendAccessDTO? = nil
    ) {
        self.mustChangePassword = mustChangePassword
        self.id = id
        self.username = username
        self.account = account
        self.employeeNo = employeeNo
        self.displayName = displayName
        self.name = name
        self.realName = realName
        self.department = department
        self.departmentId = departmentId
        self.team = team
        self.teamId = teamId
        self.mobile = mobile
        self.email = email
        self.avatarUrl = avatarUrl
        self.status = status
        self.roles = roles
        self.frontendAccess = frontendAccess
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        mustChangePassword = (try? c.decode(Bool.self, forKey: .mustChangePassword)) ?? false
        id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        username = (try? c.decode(String.self, forKey: .username)) ?? ""
        account = try? c.decode(String.self, forKey: .account)
        employeeNo = try? c.decode(Int.self, forKey: .employeeNo)
        displayName = try? c.decode(String.self, forKey: .displayName)
        name = try? c.decode(String.self, forKey: .name)
        realName = try? c.decode(String.self, forKey: .realName)
        department = try? c.decode(String.self, forKey: .department)
        departmentId = try? c.decode(Int64.self, forKey: .departmentId)
        team = try? c.decode(String.self, forKey: .team)
        teamId = try? c.decode(Int64.self, forKey: .teamId)
        mobile = try? c.decode(String.self, forKey: .mobile)
        email = try? c.decode(String.self, forKey: .email)
        avatarUrl = try? c.decode(String.self, forKey: .avatarUrl)
        status = try? c.decode(String.self, forKey: .status)
        roles = (try? c.decode([String].self, forKey: .roles)) ?? []
        frontendAccess = try? c.decode(FrontendAccessDTO.self, forKey: .frontendAccess)
    }
}

public struct AuthSessionDTO: Equatable, Sendable, Codable {
    public var sessionId: String?
    public var token: String?
    public var tokenType: String?
    public var expiresAt: Date?

    enum CodingKeys: String, CodingKey {
        case sessionId = "session_id"
        case token
        case tokenType = "token_type"
        case expiresAt = "expires_at"
    }

    public init(sessionId: String? = nil, token: String? = nil, tokenType: String? = nil, expiresAt: Date? = nil) {
        self.sessionId = sessionId
        self.token = token
        self.tokenType = tokenType
        self.expiresAt = expiresAt
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        if let s = try? c.decode(String.self, forKey: .sessionId) {
            sessionId = s
        } else if let n = try? c.decode(Int64.self, forKey: .sessionId) {
            sessionId = String(n)
        } else {
            sessionId = nil
        }
        token = try? c.decode(String.self, forKey: .token)
        tokenType = try? c.decode(String.self, forKey: .tokenType)
        if let rawDate = try? c.decode(String.self, forKey: .expiresAt) {
            expiresAt = ApiValueHelpers.parseNaiveUtcOrOffset(rawDate)
        } else {
            expiresAt = try? c.decode(Date.self, forKey: .expiresAt)
        }
    }
}

public struct AuthResultDTO: Equatable, Sendable, Codable {
    public var user: WorkflowUserDTO?
    public var session: AuthSessionDTO?

    public init(user: WorkflowUserDTO? = nil, session: AuthSessionDTO? = nil) {
        self.user = user
        self.session = session
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        user = try? c.decode(WorkflowUserDTO.self, forKey: .user)
        session = try? c.decode(AuthSessionDTO.self, forKey: .session)
    }
}

public struct DataVisibilityDTO: Equatable, Sendable, Codable {
    public var shopScopeMode: String
    public var canViewCost: Bool
    public var settlementVisible: Bool
    public var peopleScope: String

    enum CodingKeys: String, CodingKey {
        case shopScopeMode = "shop_scope_mode"
        case canViewCost = "can_view_cost"
        case settlementVisible = "settlement_visible"
        case peopleScope = "people_scope"
    }

    public init(
        shopScopeMode: String = "assigned",
        canViewCost: Bool = false,
        settlementVisible: Bool = true,
        peopleScope: String = "self"
    ) {
        self.shopScopeMode = shopScopeMode
        self.canViewCost = canViewCost
        self.settlementVisible = settlementVisible
        self.peopleScope = peopleScope
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        shopScopeMode = (try? c.decode(String.self, forKey: .shopScopeMode)) ?? "assigned"
        canViewCost = (try? c.decode(Bool.self, forKey: .canViewCost)) ?? false
        settlementVisible = (try? c.decode(Bool.self, forKey: .settlementVisible)) ?? true
        peopleScope = (try? c.decode(String.self, forKey: .peopleScope)) ?? "self"
    }
}

public struct OaActorDTO: Equatable, Sendable, Codable {
    public var id: Int64
    public var departmentId: Int64
    public var teamId: Int64
    public var name: String
    public var department: String
    public var team: String
    public var employeeNo: Int?
    public var activated: Bool
    public var superAdmin: Bool
    public var roles: [String]
    public var actions: [String: Bool]
    public var peopleDepartments: [Int64]
    public var peopleTeams: [Int64]
    public var grantedApps: [String: String]?
    public var dataVisibility: DataVisibilityDTO?

    enum CodingKeys: String, CodingKey {
        case id
        case departmentId = "department_id"
        case teamId = "team_id"
        case name, department, team
        case employeeNo = "employee_no"
        case activated
        case superAdmin = "super_admin"
        case roles, actions
        case peopleDepartments = "people_departments"
        case peopleTeams = "people_teams"
        case grantedApps = "granted_apps"
        case dataVisibility = "data_visibility"
    }

    public func hasAction(_ actionKey: String) -> Bool {
        superAdmin || (actions[actionKey] == true)
    }

    public init(
        id: Int64 = 0,
        departmentId: Int64 = 0,
        teamId: Int64 = 0,
        name: String = "",
        department: String = "",
        team: String = "",
        employeeNo: Int? = nil,
        activated: Bool = false,
        superAdmin: Bool = false,
        roles: [String] = [],
        actions: [String: Bool] = [:],
        peopleDepartments: [Int64] = [],
        peopleTeams: [Int64] = [],
        grantedApps: [String: String]? = nil,
        dataVisibility: DataVisibilityDTO? = nil
    ) {
        self.id = id
        self.departmentId = departmentId
        self.teamId = teamId
        self.name = name
        self.department = department
        self.team = team
        self.employeeNo = employeeNo
        self.activated = activated
        self.superAdmin = superAdmin
        self.roles = roles
        self.actions = actions
        self.peopleDepartments = peopleDepartments
        self.peopleTeams = peopleTeams
        self.grantedApps = grantedApps
        self.dataVisibility = dataVisibility
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        departmentId = (try? c.decode(Int64.self, forKey: .departmentId)) ?? 0
        teamId = (try? c.decode(Int64.self, forKey: .teamId)) ?? 0
        name = (try? c.decode(String.self, forKey: .name)) ?? ""
        department = (try? c.decode(String.self, forKey: .department)) ?? ""
        team = (try? c.decode(String.self, forKey: .team)) ?? ""
        employeeNo = try? c.decode(Int.self, forKey: .employeeNo)
        activated = (try? c.decode(Bool.self, forKey: .activated)) ?? false
        superAdmin = (try? c.decode(Bool.self, forKey: .superAdmin)) ?? false
        roles = (try? c.decode([String].self, forKey: .roles)) ?? []
        actions = (try? c.decode([String: Bool].self, forKey: .actions)) ?? [:]
        peopleDepartments = (try? c.decode([Int64].self, forKey: .peopleDepartments)) ?? []
        peopleTeams = (try? c.decode([Int64].self, forKey: .peopleTeams)) ?? []
        grantedApps = try? c.decode([String: String].self, forKey: .grantedApps)
        dataVisibility = try? c.decode(DataVisibilityDTO.self, forKey: .dataVisibility)
    }
}

public struct AppLevelOptionDTO: Equatable, Identifiable, Sendable, Codable {
    public var value: String
    public var label: String
    public var description: String
    public var id: String { value }

    public init(value: String, label: String, description: String = "") {
        self.value = value
        self.label = label
        self.description = description
    }
}

public struct AppCatalogItemDTO: Equatable, Identifiable, Sendable, Codable {
    public var appCode: String
    public var name: String
    public var group: String
    public var description: String
    public var levels: [AppLevelOptionDTO]
    public var id: String { appCode }

    enum CodingKeys: String, CodingKey {
        case appCode = "app_code"
        case name, group, description, levels
    }

    public init(appCode: String, name: String, group: String, description: String, levels: [AppLevelOptionDTO]) {
        self.appCode = appCode
        self.name = name
        self.group = group
        self.description = description
        self.levels = levels
    }
}

public struct AppGrantPresetDTO: Equatable, Identifiable, Sendable, Codable {
    public var code: String
    public var name: String
    public var description: String
    public var apps: [String: String]
    public var dataVisibility: DataVisibilityDTO
    public var id: String { code }

    enum CodingKeys: String, CodingKey {
        case code, name, description, apps
        case dataVisibility = "data_visibility"
    }

    public init(code: String, name: String, description: String, apps: [String: String], dataVisibility: DataVisibilityDTO) {
        self.code = code
        self.name = name
        self.description = description
        self.apps = apps
        self.dataVisibility = dataVisibility
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        code = (try? c.decode(String.self, forKey: .code)) ?? ""
        name = (try? c.decode(String.self, forKey: .name)) ?? ""
        description = (try? c.decode(String.self, forKey: .description)) ?? ""
        apps = (try? c.decode([String: String].self, forKey: .apps)) ?? [:]
        dataVisibility = (try? c.decode(DataVisibilityDTO.self, forKey: .dataVisibility)) ?? DataVisibilityDTO()
    }
}

public struct AppCatalogDTO: Equatable, Sendable, Codable {
    public var apps: [AppCatalogItemDTO]
    public var presets: [AppGrantPresetDTO]

    public init(apps: [AppCatalogItemDTO] = [], presets: [AppGrantPresetDTO] = []) {
        self.apps = apps
        self.presets = presets
    }
}

public struct UserAppGrantsDTO: Equatable, Sendable, Codable {
    public var userId: Int64
    public var source: String
    public var apps: [String: String]
    public var dataVisibility: DataVisibilityDTO
    public var updatedAt: String?

    enum CodingKeys: String, CodingKey {
        case userId = "user_id"
        case source, apps
        case dataVisibility = "data_visibility"
        case updatedAt = "updated_at"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        userId = (try? c.decode(Int64.self, forKey: .userId)) ?? 0
        source = (try? c.decode(String.self, forKey: .source)) ?? ""
        apps = (try? c.decode([String: String].self, forKey: .apps)) ?? [:]
        dataVisibility = (try? c.decode(DataVisibilityDTO.self, forKey: .dataVisibility)) ?? DataVisibilityDTO()
        updatedAt = try? c.decode(String.self, forKey: .updatedAt)
    }
}

public struct SaveUserAppGrantsRequestDTO: Equatable, Sendable, Codable {
    public var apps: [String: String]
    public var dataVisibility: DataVisibilityDTO
    public var reason: String?

    enum CodingKeys: String, CodingKey {
        case apps
        case dataVisibility = "data_visibility"
        case reason
    }

    public init(apps: [String: String], dataVisibility: DataVisibilityDTO, reason: String? = nil) {
        self.apps = apps
        self.dataVisibility = dataVisibility
        self.reason = reason
    }
}

// MARK: - Asset Workbench Entry / Bootstrap / Profile

public struct AssetWorkbenchAccessDTO: Equatable, Sendable, Codable {
    public var membershipStatus: String?
    public var isEnabled: Bool
    public var isAdminShell: Bool
    public var assetRoles: [String]
    public var roleLabels: [String]
    public var capabilities: [String]
    public var deniedReason: String?

    enum CodingKeys: String, CodingKey {
        case membershipStatus = "membership_status"
        case isEnabled = "is_enabled"
        case isAdminShell = "is_admin_shell"
        case assetRoles = "asset_roles"
        case roleLabels = "role_labels"
        case capabilities
        case deniedReason = "denied_reason"
    }

    public init(
        membershipStatus: String? = nil,
        isEnabled: Bool = false,
        isAdminShell: Bool = false,
        assetRoles: [String] = [],
        roleLabels: [String] = [],
        capabilities: [String] = [],
        deniedReason: String? = nil
    ) {
        self.membershipStatus = membershipStatus
        self.isEnabled = isEnabled
        self.isAdminShell = isAdminShell
        self.assetRoles = assetRoles
        self.roleLabels = roleLabels
        self.capabilities = capabilities
        self.deniedReason = deniedReason
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        membershipStatus = try? c.decode(String.self, forKey: .membershipStatus)
        isEnabled = (try? c.decode(Bool.self, forKey: .isEnabled)) ?? false
        isAdminShell = (try? c.decode(Bool.self, forKey: .isAdminShell)) ?? false
        assetRoles = (try? c.decode([String].self, forKey: .assetRoles)) ?? []
        roleLabels = (try? c.decode([String].self, forKey: .roleLabels)) ?? []
        capabilities = (try? c.decode([String].self, forKey: .capabilities)) ?? []
        deniedReason = try? c.decode(String.self, forKey: .deniedReason)
    }
}

public struct AssetWorkbenchProfileDTO: Equatable, Sendable, Codable {
    public var id: Int64
    public var userId: Int64
    public var personnelNo: String?
    public var workerType: String
    public var jobGrade: String
    public var realName: String
    public var phone: String?
    public var province: String?
    public var city: String?
    public var idCard: String?
    public var gender: String?
    public var alipayAccount: String?
    public var onboardedAt: String?
    public var gradeHidden: Bool
    public var settlementVisible: Bool?
    public var status: String
    public var piiCompleted: Bool
    public var accessDisabled: Bool

    enum CodingKeys: String, CodingKey {
        case id
        case userId = "user_id"
        case personnelNo = "personnel_no"
        case workerType = "worker_type"
        case jobGrade = "job_grade"
        case realName = "real_name"
        case phone, province, city
        case idCard = "id_card"
        case gender
        case alipayAccount = "alipay_account"
        case onboardedAt = "onboarded_at"
        case gradeHidden = "grade_hidden"
        case settlementVisible = "settlement_visible"
        case status
        case piiCompleted = "pii_completed"
        case accessDisabled = "access_disabled"
    }

    public init(
        id: Int64 = 0,
        userId: Int64 = 0,
        personnelNo: String? = nil,
        workerType: String = "",
        jobGrade: String = "",
        realName: String = "",
        settlementVisible: Bool? = nil,
        status: String = "",
        gradeHidden: Bool = false,
        piiCompleted: Bool = false,
        accessDisabled: Bool = false
    ) {
        self.id = id
        self.userId = userId
        self.personnelNo = personnelNo
        self.workerType = workerType
        self.jobGrade = jobGrade
        self.realName = realName
        self.settlementVisible = settlementVisible
        self.status = status
        self.gradeHidden = gradeHidden
        self.piiCompleted = piiCompleted
        self.accessDisabled = accessDisabled
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        userId = (try? c.decode(Int64.self, forKey: .userId)) ?? 0
        personnelNo = try? c.decode(String.self, forKey: .personnelNo)
        workerType = (try? c.decode(String.self, forKey: .workerType)) ?? ""
        jobGrade = (try? c.decode(String.self, forKey: .jobGrade)) ?? ""
        realName = (try? c.decode(String.self, forKey: .realName)) ?? ""
        phone = try? c.decode(String.self, forKey: .phone)
        province = try? c.decode(String.self, forKey: .province)
        city = try? c.decode(String.self, forKey: .city)
        idCard = try? c.decode(String.self, forKey: .idCard)
        gender = try? c.decode(String.self, forKey: .gender)
        alipayAccount = try? c.decode(String.self, forKey: .alipayAccount)
        onboardedAt = try? c.decode(String.self, forKey: .onboardedAt)
        gradeHidden = (try? c.decode(Bool.self, forKey: .gradeHidden)) ?? false
        settlementVisible = try? c.decode(Bool.self, forKey: .settlementVisible)
        status = (try? c.decode(String.self, forKey: .status)) ?? ""
        piiCompleted = (try? c.decode(Bool.self, forKey: .piiCompleted)) ?? false
        accessDisabled = (try? c.decode(Bool.self, forKey: .accessDisabled)) ?? false
    }
}

public struct AssetWorkbenchEntryDTO: Equatable, Sendable, Codable {
    public var state: String
    public var message: String?
    public var access: AssetWorkbenchAccessDTO?

    enum CodingKeys: String, CodingKey {
        case state, message, access
    }

    public init(state: String = "", message: String? = nil, access: AssetWorkbenchAccessDTO? = nil) {
        self.state = state
        self.message = message
        self.access = access
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        state = (try? c.decode(String.self, forKey: .state)) ?? ""
        message = try? c.decode(String.self, forKey: .message)
        access = try? c.decode(AssetWorkbenchAccessDTO.self, forKey: .access)
    }
}

public struct AssetWorkbenchBootstrapDTO: Equatable, Sendable, Codable {
    public var app: String?
    public var version: String?
    public var timezone: String?
    public var isAdmin: Bool
    public var roleLabels: [String]
    public var capabilities: [String]
    public var access: AssetWorkbenchAccessDTO?
    public var profile: AssetWorkbenchProfileDTO?

    enum CodingKeys: String, CodingKey {
        case app, version, timezone
        case isAdmin = "is_admin"
        case roleLabels = "role_labels"
        case capabilities, access, profile
    }

    public init(
        app: String? = nil,
        version: String? = nil,
        timezone: String? = nil,
        isAdmin: Bool = false,
        roleLabels: [String] = [],
        capabilities: [String] = [],
        access: AssetWorkbenchAccessDTO? = nil,
        profile: AssetWorkbenchProfileDTO? = nil
    ) {
        self.app = app
        self.version = version
        self.timezone = timezone
        self.isAdmin = isAdmin
        self.roleLabels = roleLabels
        self.capabilities = capabilities
        self.access = access
        self.profile = profile
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        app = try? c.decode(String.self, forKey: .app)
        version = try? c.decode(String.self, forKey: .version)
        timezone = try? c.decode(String.self, forKey: .timezone)
        isAdmin = (try? c.decode(Bool.self, forKey: .isAdmin)) ?? false
        roleLabels = (try? c.decode([String].self, forKey: .roleLabels)) ?? []
        capabilities = (try? c.decode([String].self, forKey: .capabilities)) ?? []
        access = try? c.decode(AssetWorkbenchAccessDTO.self, forKey: .access)
        profile = try? c.decode(AssetWorkbenchProfileDTO.self, forKey: .profile)
    }
}
