import Foundation

// MARK: - Design Task & Resource Bundle DTOs (V8 Contract aligned with origin/windows @ 6023fe7)

public struct TaskOperationalOverviewDTO: Equatable, Sendable, Codable {
    public var totalCount: Int
    public var pendingAssignCount: Int
    public var inProgressCount: Int
    public var pendingAuditCount: Int
    public var returnedCount: Int
    public var completedCount: Int

    enum CodingKeys: String, CodingKey {
        case totalCount = "total_count"
        case pendingAssignCount = "pending_assign_count"
        case inProgressCount = "in_progress_count"
        case pendingAuditCount = "pending_audit_count"
        case returnedCount = "returned_count"
        case completedCount = "completed_count"
    }

    public init(
        totalCount: Int = 0,
        pendingAssignCount: Int = 0,
        inProgressCount: Int = 0,
        pendingAuditCount: Int = 0,
        returnedCount: Int = 0,
        completedCount: Int = 0
    ) {
        self.totalCount = totalCount
        self.pendingAssignCount = pendingAssignCount
        self.inProgressCount = inProgressCount
        self.pendingAuditCount = pendingAuditCount
        self.returnedCount = returnedCount
        self.completedCount = completedCount
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        totalCount = (try? c.decode(Int.self, forKey: .totalCount)) ?? 0
        pendingAssignCount = (try? c.decode(Int.self, forKey: .pendingAssignCount)) ?? 0
        inProgressCount = (try? c.decode(Int.self, forKey: .inProgressCount)) ?? 0
        pendingAuditCount = (try? c.decode(Int.self, forKey: .pendingAuditCount)) ?? 0
        returnedCount = (try? c.decode(Int.self, forKey: .returnedCount)) ?? 0
        completedCount = (try? c.decode(Int.self, forKey: .completedCount)) ?? 0
    }
}

public struct TaskListItemDTO: Identifiable, Equatable, Sendable, Codable {
    public var id: Int64
    public var taskNo: String
    public var skuCode: String?
    public var primarySkuCode: String?
    public var productNameSnapshot: String?
    public var taskType: String
    public var sourceMode: String?
    public var ownerDepartment: String?
    public var ownerOrgTeam: String?
    public var priority: String?
    public var creatorName: String?
    public var designerName: String?
    public var currentHandlerName: String?
    public var taskStatus: String
    public var workflowRevision: Int64
    public var allowedActions: [String]?
    public var createdAt: String?
    public var updatedAt: String?
    public var deadlineAt: String?
    public var dueAt: String?
    public var businessLane: String?
    public var batchItemCount: Int

    enum CodingKeys: String, CodingKey {
        case id, priority
        case taskNo = "task_no"
        case skuCode = "sku_code"
        case primarySkuCode = "primary_sku_code"
        case productNameSnapshot = "product_name_snapshot"
        case taskType = "task_type"
        case sourceMode = "source_mode"
        case ownerDepartment = "owner_department"
        case ownerOrgTeam = "owner_org_team"
        case creatorName = "creator_name"
        case designerName = "designer_name"
        case currentHandlerName = "current_handler_name"
        case taskStatus = "task_status"
        case workflowRevision = "workflow_revision"
        case allowedActions = "allowed_actions"
        case createdAt = "created_at"
        case updatedAt = "updated_at"
        case deadlineAt = "deadline_at"
        case dueAt = "due_at"
        case businessLane = "business_lane"
        case batchItemCount = "batch_item_count"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        taskNo = (try? c.decode(String.self, forKey: .taskNo)) ?? ""
        skuCode = try? c.decode(String.self, forKey: .skuCode)
        primarySkuCode = try? c.decode(String.self, forKey: .primarySkuCode)
        productNameSnapshot = try? c.decode(String.self, forKey: .productNameSnapshot)
        taskType = (try? c.decode(String.self, forKey: .taskType)) ?? ""
        sourceMode = try? c.decode(String.self, forKey: .sourceMode)
        ownerDepartment = try? c.decode(String.self, forKey: .ownerDepartment)
        ownerOrgTeam = try? c.decode(String.self, forKey: .ownerOrgTeam)
        priority = try? c.decode(String.self, forKey: .priority)
        creatorName = try? c.decode(String.self, forKey: .creatorName)
        designerName = try? c.decode(String.self, forKey: .designerName)
        currentHandlerName = try? c.decode(String.self, forKey: .currentHandlerName)
        taskStatus = (try? c.decode(String.self, forKey: .taskStatus)) ?? ""
        workflowRevision = (try? c.decode(Int64.self, forKey: .workflowRevision)) ?? 0
        allowedActions = try? c.decode([String].self, forKey: .allowedActions)
        createdAt = try? c.decode(String.self, forKey: .createdAt)
        updatedAt = try? c.decode(String.self, forKey: .updatedAt)
        deadlineAt = try? c.decode(String.self, forKey: .deadlineAt)
        dueAt = try? c.decode(String.self, forKey: .dueAt)
        businessLane = try? c.decode(String.self, forKey: .businessLane)
        batchItemCount = (try? c.decode(Int.self, forKey: .batchItemCount)) ?? 0
    }
}

public struct TaskDetailDTO: Equatable, Sendable, Codable {
    public var id: Int64
    public var taskId: Int64
    public var demandText: String?
    public var designRequirement: String?
    public var changeRequest: String?
    public var remark: String?
    public var note: String?
    public var categoryName: String?
    public var specText: String?
    public var sizeText: String?
    public var material: String?
    public var craftText: String?
    public var width: SafeDecimal?
    public var height: SafeDecimal?
    public var area: SafeDecimal?
    public var costPrice: SafeDecimal?
    public var estimatedCost: SafeDecimal?
    public var filingStatus: String?

    enum CodingKeys: String, CodingKey {
        case id, remark, note, material, width, height, area
        case taskId = "task_id"
        case demandText = "demand_text"
        case designRequirement = "design_requirement"
        case changeRequest = "change_request"
        case categoryName = "category_name"
        case specText = "spec_text"
        case sizeText = "size_text"
        case craftText = "craft_text"
        case costPrice = "cost_price"
        case estimatedCost = "estimated_cost"
        case filingStatus = "filing_status"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        taskId = (try? c.decode(Int64.self, forKey: .taskId)) ?? 0
        demandText = try? c.decode(String.self, forKey: .demandText)
        designRequirement = try? c.decode(String.self, forKey: .designRequirement)
        changeRequest = try? c.decode(String.self, forKey: .changeRequest)
        remark = try? c.decode(String.self, forKey: .remark)
        note = try? c.decode(String.self, forKey: .note)
        categoryName = try? c.decode(String.self, forKey: .categoryName)
        specText = try? c.decode(String.self, forKey: .specText)
        sizeText = try? c.decode(String.self, forKey: .sizeText)
        material = try? c.decode(String.self, forKey: .material)
        craftText = try? c.decode(String.self, forKey: .craftText)
        width = try? c.decode(SafeDecimal.self, forKey: .width)
        height = try? c.decode(SafeDecimal.self, forKey: .height)
        area = try? c.decode(SafeDecimal.self, forKey: .area)
        costPrice = try? c.decode(SafeDecimal.self, forKey: .costPrice)
        estimatedCost = try? c.decode(SafeDecimal.self, forKey: .estimatedCost)
        filingStatus = try? c.decode(String.self, forKey: .filingStatus)
    }
}

public struct TaskAggregateDetailDTO: Equatable, Sendable, Codable {
    public var task: TaskListItemDTO?
    public var taskDetail: TaskDetailDTO?
    public var designSubStatus: String?
    public var creatorName: String?
    public var designerName: String?
    public var currentHandlerName: String?

    enum CodingKeys: String, CodingKey {
        case task
        case taskDetail = "task_detail"
        case designSubStatus = "design_sub_status"
        case creatorName = "creator_name"
        case designerName = "designer_name"
        case currentHandlerName = "current_handler_name"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        task = try? c.decode(TaskListItemDTO.self, forKey: .task)
        taskDetail = try? c.decode(TaskDetailDTO.self, forKey: .taskDetail)
        designSubStatus = try? c.decode(String.self, forKey: .designSubStatus)
        creatorName = try? c.decode(String.self, forKey: .creatorName)
        designerName = try? c.decode(String.self, forKey: .designerName)
        currentHandlerName = try? c.decode(String.self, forKey: .currentHandlerName)
    }
}

public struct TaskEventDTO: Equatable, Sendable, Codable {
    public var idRaw: JSONValue?
    public var taskId: Int64
    public var sequence: Int
    public var eventType: String
    public var title: String?
    public var operatorName: String?
    public var actorName: String?
    public var payload: [String: JSONValue]?
    public var createdAt: String?

    public var id: String { idRaw?.stringValue ?? "\(taskId)-\(sequence)-\(eventType)" }

    enum CodingKeys: String, CodingKey {
        case idRaw = "id"
        case taskId = "task_id"
        case sequence
        case eventType = "event_type"
        case title
        case operatorName = "operator_name"
        case actorName = "actor_name"
        case payload
        case createdAt = "created_at"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        idRaw = try? c.decode(JSONValue.self, forKey: .idRaw)
        taskId = (try? c.decode(Int64.self, forKey: .taskId)) ?? 0
        sequence = (try? c.decode(Int.self, forKey: .sequence)) ?? 0
        eventType = (try? c.decode(String.self, forKey: .eventType)) ?? ""
        title = try? c.decode(String.self, forKey: .title)
        operatorName = try? c.decode(String.self, forKey: .operatorName)
        actorName = try? c.decode(String.self, forKey: .actorName)
        payload = try? c.decode([String: JSONValue].self, forKey: .payload)
        createdAt = try? c.decode(String.self, forKey: .createdAt)
    }
}

public struct TaskResourceFileDTO: Equatable, Sendable, Codable {
    public var revisionItemId: Int64?
    public var taskAssetId: Int64
    public var fileName: String
    public var mimeType: String?
    public var fileSize: Int64?
    public var availability: String?
    public var unavailableReason: String?
    public var downloadUrl: String?
    public var previewUrl: String?

    enum CodingKeys: String, CodingKey {
        case revisionItemId = "revision_item_id"
        case taskAssetId = "task_asset_id"
        case fileName = "file_name"
        case mimeType = "mime_type"
        case fileSize = "file_size"
        case availability
        case unavailableReason = "unavailable_reason"
        case downloadUrl = "download_url"
        case previewUrl = "preview_url"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        revisionItemId = try? c.decode(Int64.self, forKey: .revisionItemId)
        taskAssetId = (try? c.decode(Int64.self, forKey: .taskAssetId)) ?? 0
        fileName = (try? c.decode(String.self, forKey: .fileName)) ?? ""
        mimeType = try? c.decode(String.self, forKey: .mimeType)
        fileSize = try? c.decode(Int64.self, forKey: .fileSize)
        availability = try? c.decode(String.self, forKey: .availability)
        unavailableReason = try? c.decode(String.self, forKey: .unavailableReason)
        downloadUrl = try? c.decode(String.self, forKey: .downloadUrl)
        previewUrl = try? c.decode(String.self, forKey: .previewUrl)
    }
}

public struct TaskAssetGroupRevisionItemDTO: Equatable, Sendable, Codable {
    public var id: Int64
    public var revisionId: Int64
    public var taskAssetId: Int64
    public var sortOrder: Int
    public var itemName: String?
    public var file: TaskResourceFileDTO?

    enum CodingKeys: String, CodingKey {
        case id
        case revisionId = "revision_id"
        case taskAssetId = "task_asset_id"
        case sortOrder = "sort_order"
        case itemName = "item_name"
        case file
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        revisionId = (try? c.decode(Int64.self, forKey: .revisionId)) ?? 0
        taskAssetId = (try? c.decode(Int64.self, forKey: .taskAssetId)) ?? 0
        sortOrder = (try? c.decode(Int.self, forKey: .sortOrder)) ?? 0
        itemName = try? c.decode(String.self, forKey: .itemName)
        file = try? c.decode(TaskResourceFileDTO.self, forKey: .file)
    }
}

public struct TaskAssetGroupRevisionDTO: Equatable, Sendable, Codable {
    public var id: Int64
    public var groupId: Int64
    public var revisionNo: Int
    public var status: String
    public var mode: String
    public var sourceTaskAssetId: Int64?
    public var sourceFile: TaskResourceFileDTO?
    public var items: [TaskAssetGroupRevisionItemDTO]?

    enum CodingKeys: String, CodingKey {
        case id, status, mode, items
        case groupId = "group_id"
        case revisionNo = "revision_no"
        case sourceTaskAssetId = "source_task_asset_id"
        case sourceFile = "source_file"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        groupId = (try? c.decode(Int64.self, forKey: .groupId)) ?? 0
        revisionNo = (try? c.decode(Int.self, forKey: .revisionNo)) ?? 1
        status = (try? c.decode(String.self, forKey: .status)) ?? ""
        mode = (try? c.decode(String.self, forKey: .mode)) ?? "single"
        sourceTaskAssetId = try? c.decode(Int64.self, forKey: .sourceTaskAssetId)
        sourceFile = try? c.decode(TaskResourceFileDTO.self, forKey: .sourceFile)
        items = try? c.decode([TaskAssetGroupRevisionItemDTO].self, forKey: .items)
    }
}

public struct TaskAssetGroupDTO: Equatable, Sendable, Codable {
    public var id: Int64
    public var taskId: Int64
    public var workingRevisionId: Int64?
    public var finalizedRevisionId: Int64?
    public var lockVersion: Int64
    public var skuCode: String?
    public var productName: String?
    public var workingRevision: TaskAssetGroupRevisionDTO?
    public var finalizedRevision: TaskAssetGroupRevisionDTO?
    public var revisions: [TaskAssetGroupRevisionDTO]?

    enum CodingKeys: String, CodingKey {
        case id, revisions
        case taskId = "task_id"
        case workingRevisionId = "working_revision_id"
        case finalizedRevisionId = "finalized_revision_id"
        case lockVersion = "lock_version"
        case skuCode = "sku_code"
        case productName = "product_name"
        case workingRevision = "working_revision"
        case finalizedRevision = "finalized_revision"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        id = (try? c.decode(Int64.self, forKey: .id)) ?? 0
        taskId = (try? c.decode(Int64.self, forKey: .taskId)) ?? 0
        workingRevisionId = try? c.decode(Int64.self, forKey: .workingRevisionId)
        finalizedRevisionId = try? c.decode(Int64.self, forKey: .finalizedRevisionId)
        lockVersion = (try? c.decode(Int64.self, forKey: .lockVersion)) ?? 0
        skuCode = try? c.decode(String.self, forKey: .skuCode)
        productName = try? c.decode(String.self, forKey: .productName)
        workingRevision = try? c.decode(TaskAssetGroupRevisionDTO.self, forKey: .workingRevision)
        finalizedRevision = try? c.decode(TaskAssetGroupRevisionDTO.self, forKey: .finalizedRevision)
        revisions = try? c.decode([TaskAssetGroupRevisionDTO].self, forKey: .revisions)
    }
}

public struct ResourceBundleDTO: Equatable, Sendable, Codable {
    public var taskId: Int64
    public var workflowRevision: Int64
    public var groups: [TaskAssetGroupDTO]?
    public var referenceFiles: [TaskResourceFileDTO]?

    enum CodingKeys: String, CodingKey {
        case taskId = "task_id"
        case workflowRevision = "workflow_revision"
        case groups
        case referenceFiles = "reference_files"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        taskId = (try? c.decode(Int64.self, forKey: .taskId)) ?? 0
        workflowRevision = (try? c.decode(Int64.self, forKey: .workflowRevision)) ?? 0
        groups = try? c.decode([TaskAssetGroupDTO].self, forKey: .groups)
        referenceFiles = try? c.decode([TaskResourceFileDTO].self, forKey: .referenceFiles)
    }
}

public struct AssetDownloadInfoDTO: Equatable, Sendable, Codable {
    public var downloadUrl: String?
    public var previewUrl: String?
    public var filename: String?
    public var fileSize: Int64?
    public var previewAvailable: Bool

    enum CodingKeys: String, CodingKey {
        case downloadUrl = "download_url"
        case previewUrl = "preview_url"
        case filename
        case fileSize = "file_size"
        case previewAvailable = "preview_available"
    }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        downloadUrl = try? c.decode(String.self, forKey: .downloadUrl)
        previewUrl = try? c.decode(String.self, forKey: .previewUrl)
        filename = try? c.decode(String.self, forKey: .filename)
        fileSize = try? c.decode(Int64.self, forKey: .fileSize)
        previewAvailable = (try? c.decode(Bool.self, forKey: .previewAvailable)) ?? false
    }
}

// MARK: - Task UI Projection Models

public struct TaskFileEntry: Identifiable, Equatable, Sendable {
    public let id: String
    public let ext: String
    public let name: String
    public let sizeLabel: String
    public let fileSize: Int64
    public let roleLabel: String // 成稿 | 源文件 | 参考图 | 归档 | 缺失
    public let taskAssetId: Int64?
    public let availability: String?
    public let previewUrl: String?
    public let downloadUrl: String?

    public var isPreviewableImage: Bool {
        ["JPG", "JPEG", "PNG", "WEBP", "GIF", "BMP"].contains(ext.uppercased())
    }

    public init(
        id: String = UUID().uuidString,
        ext: String,
        name: String,
        sizeLabel: String,
        fileSize: Int64 = 0,
        roleLabel: String,
        taskAssetId: Int64? = nil,
        availability: String? = nil,
        previewUrl: String? = nil,
        downloadUrl: String? = nil
    ) {
        self.id = id
        self.ext = ext
        self.name = name
        self.sizeLabel = sizeLabel
        self.fileSize = fileSize
        self.roleLabel = roleLabel
        self.taskAssetId = taskAssetId
        self.availability = availability
        self.previewUrl = previewUrl
        self.downloadUrl = downloadUrl
    }
}

public struct TaskTimelineEntry: Identifiable, Equatable, Sendable {
    public let id: String
    public let operatorName: String
    public let actionLabel: String
    public let summary: String
    public let timeLabel: String

    public init(id: String, operatorName: String, actionLabel: String, summary: String, timeLabel: String) {
        self.id = id
        self.operatorName = operatorName
        self.actionLabel = actionLabel
        self.summary = summary
        self.timeLabel = timeLabel
    }
}

// MARK: - Task Client (V8 Contract)

public struct TaskClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    public func getBoardOverview() async throws -> TaskOperationalOverviewDTO? {
        let resp: ApiDataEnvelope<TaskOperationalOverviewDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/v1/task-board/overview",
            pathTemplate: "/v1/task-board/overview"
        )
        return resp.data
    }

    public func listTasks(
        filter: String? = nil,
        status: String? = nil,
        keyword: String? = nil,
        sort: String = TaskSortCatalog.defaultSort,
        page: Int = 1,
        pageSize: Int = 30
    ) async throws -> ApiPagedEnvelope<TaskListItemDTO> {
        let path = YongboHTTPTransport.buildQuery("/v1/tasks", parameters: [
            ("filter", filter),
            ("status", status),
            ("keyword", keyword),
            ("sort", TaskSortCatalog.normalize(sort)),
            ("page", String(page)),
            ("page_size", String(pageSize))
        ])
        return try await transport.sendJSON(
            method: "GET",
            pathAndQuery: path,
            pathTemplate: "/v1/tasks"
        )
    }

    public func getTaskDetail(taskId: Int64) async throws -> TaskAggregateDetailDTO? {
        let resp: ApiDataEnvelope<TaskAggregateDetailDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/v1/tasks/\(taskId)/detail",
            pathTemplate: "/v1/tasks/{id}/detail"
        )
        return resp.data
    }

    public func getResourceBundle(taskId: Int64) async throws -> ResourceBundleDTO? {
        let resp: ApiDataEnvelope<ResourceBundleDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/v1/tasks/\(taskId)/resource-bundle",
            pathTemplate: "/v1/tasks/{id}/resource-bundle"
        )
        return resp.data
    }

    public func listTaskEvents(taskId: Int64) async throws -> [TaskEventDTO] {
        let resp: ApiDataEnvelope<[TaskEventDTO]> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/v1/tasks/\(taskId)/events",
            pathTemplate: "/v1/tasks/{id}/events"
        )
        return resp.data ?? []
    }

    public func returnTaskToDesign(
        taskId: Int64,
        expectedWorkflowRevision: Int64,
        reason: String
    ) async throws -> ResourceBundleDTO? {
        struct ReturnBody: Encodable, Sendable {
            let decision: String
            let expected_workflow_revision: Int64
            let idempotency_key: String
            let reason: String
        }
        let body = ReturnBody(
            decision: "return_to_design",
            expected_workflow_revision: expectedWorkflowRevision,
            idempotency_key: "audit-return-\(taskId)-\(UUID().uuidString.replacingOccurrences(of: "-", with: ""))",
            reason: reason
        )
        let resp: ApiDataEnvelope<ResourceBundleDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/v1/tasks/\(taskId)/audit/decision",
            pathTemplate: "/v1/tasks/{id}/audit/decision",
            body: body
        )
        return resp.data
    }

    /// 审核定稿通过（1:1 对齐 Windows TaskClient.ApproveTaskAuditAsync）
    public func approveTaskAudit(
        taskId: Int64,
        expectedWorkflowRevision: Int64,
        bundle: ResourceBundleDTO?
    ) async throws -> ResourceBundleDTO? {
        struct GroupInput: Encodable, Sendable {
            let group_id: Int64
            let lock_version: Int64
            let mode: String
            let source_task_asset_id: Int64?
            let final_task_asset_ids: [Int64]
        }
        struct ApproveBody: Encodable, Sendable {
            let decision: String
            let expected_workflow_revision: Int64
            let idempotency_key: String
            let groups: [GroupInput]
        }
        let groupInputs: [GroupInput] = (bundle?.groups ?? []).map { g in
            let rev = g.workingRevision ?? g.finalizedRevision ?? g.revisions?.sorted(by: { $0.revisionNo > $1.revisionNo }).first
            let finals = (rev?.items ?? []).map(\.taskAssetId).filter { $0 > 0 }
            let srcId = rev?.sourceTaskAssetId ?? rev?.sourceFile?.taskAssetId
            return GroupInput(
                group_id: g.id,
                lock_version: g.lockVersion,
                mode: rev?.mode ?? "single",
                source_task_asset_id: srcId,
                final_task_asset_ids: finals
            )
        }
        let body = ApproveBody(
            decision: "approve",
            expected_workflow_revision: expectedWorkflowRevision,
            idempotency_key: "audit-approve-\(taskId)-\(UUID().uuidString.replacingOccurrences(of: "-", with: ""))",
            groups: groupInputs
        )
        let resp: ApiDataEnvelope<ResourceBundleDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/v1/tasks/\(taskId)/audit/decision",
            pathTemplate: "/v1/tasks/{id}/audit/decision",
            body: body
        )
        return resp.data
    }

    public func createTask(
        skuCode: String,
        productName: String,
        taskType: String = "new_design",
        demandText: String,
        specText: String? = nil,
        material: String? = nil
    ) async throws -> TaskListItemDTO? {
        struct CreateBody: Encodable, Sendable {
            let sku_code: String
            let product_name_snapshot: String
            let task_type: String
            let demand_text: String
            let spec_text: String?
            let material: String?
        }
        let resp: ApiDataEnvelope<TaskListItemDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/v1/tasks",
            pathTemplate: "/v1/tasks",
            body: CreateBody(
                sku_code: skuCode,
                product_name_snapshot: productName,
                task_type: taskType,
                demand_text: demandText,
                spec_text: specText?.isEmpty == true ? nil : specText,
                material: material?.isEmpty == true ? nil : material
            )
        )
        return resp.data
    }

    public func getTaskAssetPreview(taskAssetId: Int64, rendition: String = "preview") async throws -> AssetDownloadInfoDTO? {
        let path = YongboHTTPTransport.buildQuery("/v1/task-assets/\(taskAssetId)/preview", parameters: [
            ("rendition", rendition)
        ])
        let resp: ApiDataEnvelope<AssetDownloadInfoDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: path,
            pathTemplate: "/v1/task-assets/{task_asset_id}/preview"
        )
        return resp.data
    }

    public func getTaskAssetDownload(taskAssetId: Int64) async throws -> AssetDownloadInfoDTO? {
        let resp: ApiDataEnvelope<AssetDownloadInfoDTO> = try await transport.sendJSON(
            method: "GET",
            pathAndQuery: "/v1/task-assets/\(taskAssetId)/download",
            pathTemplate: "/v1/task-assets/{task_asset_id}/download"
        )
        return resp.data
    }

    /// 下载任务预览图或资源字节：相对路径通过 authenticated transport 拉取，绝对外链直接下载。
    public func downloadBytes(urlString: String) async throws -> Data {
        let trimmed = urlString.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.hasPrefix("http://") || trimmed.hasPrefix("https://"), let url = URL(string: trimmed) {
            let baseHost = await transport.baseURL.host?.lowercased()
            if let host = url.host?.lowercased(), host == baseHost {
                let rel = (url.path.isEmpty ? "/" : url.path) + (url.query.map { "?\($0)" } ?? "")
                let res = try await transport.sendBytes(method: "GET", pathAndQuery: rel, pathTemplate: url.path)
                return res.data
            }
            var req = URLRequest(url: url)
            req.timeoutInterval = 30
            let (data, _) = try await URLSession.shared.data(for: req)
            return data
        }
        let rel = trimmed.hasPrefix("/") ? trimmed : "/\(trimmed)"
        let res = try await transport.sendBytes(method: "GET", pathAndQuery: rel, pathTemplate: rel)
        return res.data
    }
}

// MARK: - Task Mapper (1:1 with Windows WorkspaceStore.cs)

public enum TaskMapper {
    public static func mapTaskStatus(_ raw: String?) -> String {
        let key = (raw ?? "").trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        switch key {
        case "pendingaudit", "pending_audit", "in_audit", "audit":
            return "待审核"
        case "returned", "rejected", "revision_required":
            return "已退回"
        case "completed", "approved", "done":
            return "已完成"
        case "archived":
            return "已归档"
        case "cancelled", "canceled":
            return "已取消"
        case "blocked":
            return "已阻塞"
        case "inprogress", "in_progress", "in_design":
            return "设计中"
        case "assigned":
            return "已分配"
        case "pendingassign", "pending_assign", "pool", "pending_claim":
            return "待分配"
        case "draft":
            return "草稿"
        default:
            return key.isEmpty ? "设计中" : (raw ?? "设计中")
        }
    }

    public static func mapTaskItem(_ dto: TaskListItemDTO) -> DesignTask {
        let code = dto.taskNo.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
            ? "TASK-\(dto.id)"
            : dto.taskNo
        let sku = nonEmpty(dto.skuCode) ?? nonEmpty(dto.primarySkuCode)
        let title = nonEmpty(dto.productNameSnapshot) ?? sku ?? code
        let shop = nonEmpty(dto.ownerDepartment) ?? sku ?? "默认部门"
        let assignee = nonEmpty(dto.designerName) ?? nonEmpty(dto.currentHandlerName) ?? "待指派"

        let updatedDate = parseDate(dto.updatedAt)
        let createdDate = parseDate(dto.createdAt)
        let deadlineDate = parseDate(dto.deadlineAt) ?? parseDate(dto.dueAt)

        return DesignTask(
            backendId: dto.id,
            id: code,
            title: title,
            shop: shop,
            assignee: assignee,
            state: mapTaskStatus(dto.taskStatus),
            rawStatus: dto.taskStatus,
            createdAt: createdDate,
            updatedAt: updatedDate,
            deadlineAt: deadlineDate,
            createdLabel: formatShortTime(createdDate),
            updatedLabel: formatShortTime(updatedDate),
            dueLabel: formatShortTime(deadlineDate),
            version: 1,
            workflowRevision: dto.workflowRevision,
            allowedActions: dto.allowedActions ?? [],
            skuCode: sku ?? ""
        )
    }

    public static func mapAssetRoleStatus(role: String, availability: String?) -> String {
        if availability?.caseInsensitiveCompare("archived") == .orderedSame { return "归档" }
        if availability?.caseInsensitiveCompare("missing") == .orderedSame { return "缺失" }
        switch role.lowercased() {
        case "source": return "源文件"
        case "final": return "成稿"
        case "reference": return "参考图"
        default: return "最新"
        }
    }

    public static func extractFiles(from bundle: ResourceBundleDTO?) -> [TaskFileEntry] {
        guard let bundle else { return [] }
        var files: [TaskFileEntry] = []

        if let refs = bundle.referenceFiles {
            for rf in refs {
                let name = rf.fileName.isEmpty ? "ref-\(rf.taskAssetId)" : rf.fileName
                files.append(TaskFileEntry(
                    id: "ref-\(rf.taskAssetId)-\(name)",
                    ext: extractExt(name),
                    name: name,
                    sizeLabel: ApiValueHelpers.formatBytes(rf.fileSize ?? 0),
                    fileSize: rf.fileSize ?? 0,
                    roleLabel: mapAssetRoleStatus(role: "reference", availability: rf.availability),
                    taskAssetId: rf.taskAssetId > 0 ? rf.taskAssetId : nil,
                    availability: rf.availability,
                    previewUrl: rf.previewUrl,
                    downloadUrl: rf.downloadUrl
                ))
            }
        }

        if let groups = bundle.groups {
            for group in groups {
                let rev = group.workingRevision
                    ?? group.finalizedRevision
                    ?? group.revisions?.sorted(by: { $0.revisionNo > $1.revisionNo }).first
                guard let rev else { continue }

                if let sf = rev.sourceFile {
                    let sfName = sf.fileName.isEmpty ? "source-\(sf.taskAssetId)" : sf.fileName
                    files.append(TaskFileEntry(
                        id: "src-\(group.id)-\(sf.taskAssetId)-\(sfName)",
                        ext: extractExt(sfName),
                        name: sfName,
                        sizeLabel: ApiValueHelpers.formatBytes(sf.fileSize ?? 0),
                        fileSize: sf.fileSize ?? 0,
                        roleLabel: mapAssetRoleStatus(role: "source", availability: sf.availability),
                        taskAssetId: sf.taskAssetId > 0 ? sf.taskAssetId : nil,
                        availability: sf.availability,
                        previewUrl: sf.previewUrl,
                        downloadUrl: sf.downloadUrl
                    ))
                }

                for item in (rev.items ?? []).sorted(by: { $0.sortOrder < $1.sortOrder }) {
                    let rf = item.file
                    let name = nonEmpty(rf?.fileName) ?? nonEmpty(item.itemName) ?? "asset-\(item.taskAssetId)"
                    let assetId = item.taskAssetId > 0 ? item.taskAssetId : (rf?.taskAssetId ?? 0)
                    files.append(TaskFileEntry(
                        id: "final-\(group.id)-\(item.id)-\(assetId)",
                        ext: extractExt(name),
                        name: name,
                        sizeLabel: ApiValueHelpers.formatBytes(rf?.fileSize ?? 0),
                        fileSize: rf?.fileSize ?? 0,
                        roleLabel: mapAssetRoleStatus(role: "final", availability: rf?.availability),
                        taskAssetId: assetId > 0 ? assetId : nil,
                        availability: rf?.availability,
                        previewUrl: rf?.previewUrl,
                        downloadUrl: rf?.downloadUrl
                    ))
                }
            }
        }
        return files
    }

    public static func mapEvents(_ events: [TaskEventDTO]) -> [TaskTimelineEntry] {
        events.map { e in
            let actor = nonEmpty(e.operatorName) ?? nonEmpty(e.actorName) ?? "系统"
            let action = mapEventTypeLabel(e.eventType, title: e.title)
            let summary = extractEventSummary(e)
            let time = formatShortTime(parseDate(e.createdAt))
            return TaskTimelineEntry(
                id: e.id,
                operatorName: actor,
                actionLabel: action,
                summary: summary,
                timeLabel: time
            )
        }
    }

    public static func mapEventTypeLabel(_ eventType: String?, title: String? = nil) -> String {
        let key = (eventType ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            .lowercased().replacingOccurrences(of: "-", with: "_")
        switch key {
        case "task.created", "task_created", "created": return "创建了任务"
        case "task.assigned", "task_assigned", "assigned": return "指派了负责人"
        case "task.reassigned", "task_reassigned": return "调整了负责人"
        case "task.assigned_to_me", "task_assigned_to_me": return "新设计任务指派给你"
        case "task.claimed", "task_claimed", "claimed", "module.claimed": return "领取了任务"
        case "task.batch_items_created", "task_batch_items_created": return "批量创建子项"
        case "task.reference.asset.formalized", "task_reference_asset_formalized", "task.reference.asset.finalized": return "归档了参考图素材"
        case "task.reference.asset.uploaded", "task_reference_asset_uploaded": return "上传了参考图素材"
        case "task.asset.uploaded", "task_asset_uploaded", "asset.uploaded": return "上传了设计稿文件"
        case "task.asset.deleted", "task_asset_deleted": return "移除了任务文件"
        case "task.design.submitted", "design_submitted", "submitted", "task.submitted": return "提交了设计稿待审"
        case "task.audit.approved", "audit_approved", "approved", "task.approved": return "审核通过并定稿"
        case "task.audit.returned", "audit_returned", "task.audit.returned_to_design", "returned", "return_to_design", "task.returned": return "审核退回修改"
        case "task.reopened", "task_reopened", "reopened": return "重新打开了任务"
        case "task.completed", "task_completed", "completed", "task.closed", "task_closed": return "完成了任务"
        case "task.cancelled", "task_cancelled", "cancelled": return "取消了任务"
        case "task.updated", "task_updated": return "更新了任务信息"
        case "task.status_changed", "task_status_changed": return "变更了任务状态"
        default:
            return nonEmpty(title) ?? (key.isEmpty ? "任务流转" : eventType ?? "任务流转")
        }
    }

    public static func extractEventSummary(_ e: TaskEventDTO) -> String {
        let p = e.payload
        if let reason = nonEmpty(p?["reason"]?.stringValue)
            ?? nonEmpty(p?["comment"]?.stringValue)
            ?? nonEmpty(p?["summary"]?.stringValue)
            ?? nonEmpty(p?["message"]?.stringValue) {
            return reason
        }
        var parts: [String] = []
        if let fn = nonEmpty(p?["file_name"]?.stringValue) ?? nonEmpty(p?["filename"]?.stringValue) {
            parts.append("文件：\(fn)")
        }
        if let dn = nonEmpty(p?["designer_name"]?.stringValue) ?? nonEmpty(p?["assignee_name"]?.stringValue) {
            parts.append("负责人：\(dn)")
        }
        if let sku = nonEmpty(p?["sku_code"]?.stringValue) {
            parts.append("SKU：\(sku)")
        }
        if let cnt = nonEmpty(p?["count"]?.stringValue) ?? nonEmpty(p?["item_count"]?.stringValue) ?? nonEmpty(p?["batch_item_count"]?.stringValue) {
            parts.append("共 \(cnt) 项")
        }
        if let st = nonEmpty(p?["to_status"]?.stringValue) ?? nonEmpty(p?["task_status"]?.stringValue) {
            parts.append("状态更新为「\(mapTaskStatus(st))」")
        }
        return parts.joined(separator: " · ")
    }

    public static func extractExt(_ filename: String) -> String {
        let ext = (filename as NSString).pathExtension.uppercased()
        if ext.isEmpty { return "FILE" }
        return ext.count > 4 ? String(ext.prefix(4)) : ext
    }

    public static func parseDate(_ raw: String?) -> Date? {
        guard let raw = nonEmpty(raw) else { return nil }
        // 截断超过 3 位的小数秒（Go/PostgreSQL 常返回 9 位纳秒如 .144319532Z，ISO8601DateFormatter 可能解析失败）
        let sanitized: String = {
            var s = raw.replacingOccurrences(of: " ", with: "T")
            if let dotIdx = s.firstIndex(of: ".") {
                let afterDot = s.index(after: dotIdx)
                var endFrac = afterDot
                while endFrac < s.endIndex && s[endFrac].isNumber {
                    endFrac = s.index(after: endFrac)
                }
                let frac = String(s[afterDot..<endFrac])
                let trimmedFrac = frac.count > 3 ? String(frac.prefix(3)) : frac
                s = String(s[..<afterDot]) + trimmedFrac + String(s[endFrac...])
            }
            return s
        }()

        let isoFrac = ISO8601DateFormatter()
        isoFrac.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let d = isoFrac.date(from: sanitized) { return d }
        let iso = ISO8601DateFormatter()
        iso.formatOptions = [.withInternetDateTime]
        if let d = iso.date(from: sanitized) { return d }

        if !sanitized.hasSuffix("Z"), !sanitized.contains("+") {
            if let d = isoFrac.date(from: sanitized + "Z") ?? iso.date(from: sanitized + "Z") {
                return d
            }
        }
        return nil
    }

    public static func formatLocalDateTime(_ raw: String?) -> String {
        guard let raw = nonEmpty(raw) else { return "—" }
        if let d = parseDate(raw) {
            return DateFormatting.yyyyMMddHHmm(d, timeZone: .current)
        }
        return raw.count > 16 ? String(raw.prefix(16)) : raw
    }

    public static func formatShortTime(_ date: Date?) -> String {
        guard let date else { return "—" }
        let cal = Calendar.current
        if cal.isDateInToday(date) {
            return DateFormatting.hhmm(date, timeZone: .current)
        }
        return DateFormatting.mmddHHmm(date, timeZone: .current)
    }

    private static func nonEmpty(_ s: String?) -> String? {
        guard let t = s?.trimmingCharacters(in: .whitespacesAndNewlines), !t.isEmpty else { return nil }
        return t
    }
}
