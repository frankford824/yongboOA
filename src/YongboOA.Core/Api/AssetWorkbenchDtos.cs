using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YongboOA.Core.Api;

/// <summary>
/// 金额字段容错反序列化器：
/// 当后端因 settlement_visible=false 对收入金额进行脱敏（返回 "" / null / 0 / 字符串数字）时，
/// 保证绝不抛出 JsonException。
/// </summary>
public sealed class SafeDecimalConverter : JsonConverter<decimal>
{
    public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Number => reader.TryGetDecimal(out var d) ? d : 0m,
            JsonTokenType.String => decimal.TryParse(reader.GetString()?.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var s) ? s : 0m,
            JsonTokenType.Null => 0m,
            _ => 0m
        };
    }

    public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options)
        => writer.WriteNumberValue(value);
}

public sealed class SafeNullableDecimalConverter : JsonConverter<decimal?>
{
    public override decimal? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Number => reader.TryGetDecimal(out var d) ? d : null,
            JsonTokenType.String => decimal.TryParse(reader.GetString()?.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var s) ? s : null,
            JsonTokenType.Null => null,
            _ => null
        };
    }

    public override void Write(Utf8JsonWriter writer, decimal? value, JsonSerializerOptions options)
    {
        if (value.HasValue) writer.WriteNumberValue(value.Value);
        else writer.WriteNullValue();
    }
}

// =========================================================================
// 工作台个人档案、成员、权限、分组、审计事件与通知
// =========================================================================

public sealed class AssetWorkbenchProfileDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("user_id")] public long UserId { get; set; }
    [JsonPropertyName("personnel_no")] public string? PersonnelNo { get; set; }
    [JsonPropertyName("worker_type")] public string WorkerType { get; set; } = "";
    [JsonPropertyName("job_grade")] public string JobGrade { get; set; } = "";
    [JsonPropertyName("real_name")] public string RealName { get; set; } = "";
    [JsonPropertyName("phone")] public string? Phone { get; set; }
    [JsonPropertyName("province")] public string? Province { get; set; }
    [JsonPropertyName("city")] public string? City { get; set; }
    [JsonPropertyName("id_card")] public string? IdCard { get; set; }
    [JsonPropertyName("gender")] public string? Gender { get; set; }
    [JsonPropertyName("alipay_account")] public string? AlipayAccount { get; set; }
    [JsonPropertyName("onboarded_at")] public string? OnboardedAt { get; set; }
    [JsonPropertyName("grade_hidden")] public bool GradeHidden { get; set; }
    [JsonPropertyName("settlement_visible")] public bool? SettlementVisible { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("pii_completed")] public bool PiiCompleted { get; set; }
    [JsonPropertyName("access_disabled")] public bool AccessDisabled { get; set; }
}

public sealed class PersonnelSuggestionDto
{
    [JsonPropertyName("user_id")] public long UserId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("username")] public string Username { get; set; } = "";
    [JsonPropertyName("personnel_no")] public string? PersonnelNo { get; set; }
    [JsonPropertyName("worker_type")] public string? WorkerType { get; set; }
    [JsonPropertyName("job_grade")] public string? JobGrade { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
    [JsonPropertyName("access_disabled")] public bool AccessDisabled { get; set; }
}

public sealed class PersonnelSuggestionListDto
{
    [JsonPropertyName("items")] public List<PersonnelSuggestionDto> Items { get; set; } = [];
    [JsonPropertyName("total")] public int Total { get; set; }
}

public sealed class WorkbenchMemberDto
{
    [JsonPropertyName("user_id")] public long UserId { get; set; }
    [JsonPropertyName("username")] public string Username { get; set; } = "";
    [JsonPropertyName("display_name")] public string? DisplayName { get; set; }
    [JsonPropertyName("real_name")] public string? RealName { get; set; }
    [JsonPropertyName("personnel_no")] public string? PersonnelNo { get; set; }
    [JsonPropertyName("worker_type")] public string? WorkerType { get; set; }
    [JsonPropertyName("job_grade")] public string? JobGrade { get; set; }
    [JsonPropertyName("identity_type")] public string? IdentityType { get; set; }
    [JsonPropertyName("membership_status")] public string? MembershipStatus { get; set; }
    [JsonPropertyName("settlement_visible")] public bool? SettlementVisible { get; set; }
    [JsonPropertyName("asset_roles")] public List<string> AssetRoles { get; set; } = [];
    [JsonPropertyName("role_labels")] public List<string> RoleLabels { get; set; } = [];
    [JsonPropertyName("policy_revision")] public long PolicyRevision { get; set; }

    [JsonIgnore]
    public string BestName => !string.IsNullOrWhiteSpace(RealName) ? RealName!
        : (!string.IsNullOrWhiteSpace(DisplayName) ? DisplayName! : Username);
}

public sealed class WorkbenchGroupDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("member_count")] public int MemberCount { get; set; }
}

public sealed class WorkbenchGroupMemberDto
{
    [JsonPropertyName("user_id")] public long UserId { get; set; }
    [JsonPropertyName("username")] public string? Username { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("real_name")] public string? RealName { get; set; }
    [JsonPropertyName("personnel_no")] public string? PersonnelNo { get; set; }
}

public sealed class AccountMergePreviewDto
{
    [JsonPropertyName("source_user_id")] public long SourceUserId { get; set; }
    [JsonPropertyName("canonical_user_id")] public long CanonicalUserId { get; set; }
    [JsonPropertyName("can_merge")] public bool CanMerge { get; set; }
    [JsonPropertyName("blockers")] public List<string> Blockers { get; set; } = [];
    [JsonPropertyName("summary")] public JsonElement? Summary { get; set; }
}

public sealed class DeletionTraceDto
{
    [JsonPropertyName("submission_no")] public string? SubmissionNo { get; set; }
    [JsonPropertyName("difficulty_class")] public string? DifficultyClass { get; set; }
    [JsonPropertyName("business_month")] public string? BusinessMonth { get; set; }
    [JsonPropertyName("work_id")] public long? WorkId { get; set; }
    [JsonPropertyName("order_no")] public string? OrderNo { get; set; }
    [JsonPropertyName("filename")] public string? Filename { get; set; }
    [JsonPropertyName("relative_path")] public string? RelativePath { get; set; }
    [JsonPropertyName("directory")] public string? Directory { get; set; }
    [JsonPropertyName("voided_at")] public string? VoidedAt { get; set; }
}

public sealed class WorkbenchEventDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("actor_user_id")] public long? ActorUserId { get; set; }
    [JsonPropertyName("actor_display_name")] public string? ActorDisplayName { get; set; }
    [JsonPropertyName("actor_username")] public string? ActorUsername { get; set; }
    [JsonPropertyName("event_type")] public string EventType { get; set; } = "";
    [JsonPropertyName("entity_type")] public string EntityType { get; set; } = "";
    [JsonPropertyName("entity_id")] public long? EntityId { get; set; }
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
    [JsonPropertyName("created_at")] public string CreatedAt { get; set; } = "";
    [JsonPropertyName("deletion_trace")] public DeletionTraceDto? DeletionTrace { get; set; }
}

public sealed class WorkbenchNotificationDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("user_id")] public long? UserId { get; set; }
    [JsonPropertyName("notification_type")] public string NotificationType { get; set; } = "";
    [JsonPropertyName("payload")] public JsonElement? Payload { get; set; }
    [JsonPropertyName("is_read")] public bool IsRead { get; set; }
    [JsonPropertyName("read_at")] public string? ReadAt { get; set; }
    [JsonPropertyName("created_at")] public string CreatedAt { get; set; } = "";
}

public sealed class WorkbenchSavedViewDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("user_id")] public long UserId { get; set; }
    [JsonPropertyName("view_type")] public string ViewType { get; set; } = "";
    [JsonPropertyName("view_name")] public string ViewName { get; set; } = "";
    [JsonPropertyName("config_json")] public Dictionary<string, object?> ConfigJson { get; set; } = new();
    [JsonPropertyName("is_default")] public bool IsDefault { get; set; }
}

// =========================================================================
// 网盘浏览、全站搜索、压缩包在线预览、运营素材与内网加速媒体分发
// =========================================================================

public sealed class WorkbenchDriveOrderDto
{
    [JsonPropertyName("order_no")] public string OrderNo { get; set; } = "";
    [JsonPropertyName("submission_item_id")] public long? SubmissionItemId { get; set; }
    [JsonPropertyName("submission_item_ids")] public List<long>? SubmissionItemIds { get; set; }
    [JsonPropertyName("file_count")] public int FileCount { get; set; }
    [JsonPropertyName("latest_at")] public string? LatestAt { get; set; }
}

public sealed class WorkbenchDriveFolderDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("file_count")] public int FileCount { get; set; }
    [JsonPropertyName("direct_file_count")] public int DirectFileCount { get; set; }
    [JsonPropertyName("latest_at")] public string? LatestAt { get; set; }
}

public sealed class WorkbenchDriveFolderBrowseDto
{
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("folders")] public List<WorkbenchDriveFolderDto> Folders { get; set; } = [];
    [JsonPropertyName("files")] public List<WorkbenchDriveFileFullDto> Files { get; set; } = [];
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("page")] public int Page { get; set; }
    [JsonPropertyName("size")] public int Size { get; set; }
    [JsonPropertyName("truncated")] public bool Truncated { get; set; }
}

public sealed class WorkbenchDriveFileFullDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("submission_id")] public long SubmissionId { get; set; }
    [JsonPropertyName("submission_item_id")] public long SubmissionItemId { get; set; }
    [JsonPropertyName("submission_no")] public string SubmissionNo { get; set; } = "";
    [JsonPropertyName("owner_user_id")] public long OwnerUserId { get; set; }
    [JsonPropertyName("owner_name")] public string? OwnerName { get; set; }
    [JsonPropertyName("owner_username")] public string? OwnerUsername { get; set; }
    [JsonPropertyName("supplement_date")] public string? SupplementDate { get; set; }
    [JsonPropertyName("owner_worker_type")] public string? OwnerWorkerType { get; set; }
    [JsonPropertyName("upload_directory_id")] public long? UploadDirectoryId { get; set; }
    [JsonPropertyName("upload_directory_name")] public string UploadDirectoryName { get; set; } = "";
    [JsonPropertyName("difficulty_class")] public string? DifficultyClass { get; set; }
    [JsonPropertyName("order_no")] public string OrderNo { get; set; } = "";
    [JsonPropertyName("original_filename")] public string OriginalFilename { get; set; } = "";
    [JsonPropertyName("display_name")] public string? DisplayName { get; set; }
    [JsonPropertyName("relative_path")] public string? RelativePath { get; set; }
    [JsonPropertyName("upload_batch_id")] public string? UploadBatchId { get; set; }
    [JsonPropertyName("is_folder_upload")] public bool IsFolderUpload { get; set; }
    [JsonPropertyName("file_type")] public string FileType { get; set; } = "";
    [JsonPropertyName("mime_type")] public string MimeType { get; set; } = "";
    [JsonPropertyName("file_size")] public long FileSize { get; set; }
    [JsonPropertyName("preview_status")] public string PreviewStatus { get; set; } = "";
    [JsonPropertyName("qc_status")] public string? QcStatus { get; set; }
    [JsonPropertyName("pricing_status")] public string? PricingStatus { get; set; }
    [JsonPropertyName("settlement_status")] public string? SettlementStatus { get; set; }
    [JsonPropertyName("page_count")] public int? PageCount { get; set; }
    [JsonPropertyName("gross_amount"), JsonConverter(typeof(SafeNullableDecimalConverter))] public decimal? GrossAmount { get; set; }
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("operation_source")] public string? OperationSource { get; set; }
    [JsonPropertyName("created_at")] public string CreatedAt { get; set; } = "";

    [JsonIgnore]
    public string EffectiveName => !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName! : OriginalFilename;

    [JsonIgnore]
    public bool IsArchive
    {
        get
        {
            var ext = Path.GetExtension(OriginalFilename).ToLowerInvariant();
            return ext is ".zip" or ".tar" or ".tgz" or ".gz" or ".7z" or ".rar";
        }
    }
}

public sealed class ArchiveVirtualFolderDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("file_count")] public int FileCount { get; set; }
}

public sealed class ArchiveVirtualFileDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("mime_type")] public string MimeType { get; set; } = "";
    [JsonPropertyName("file_type")] public string FileType { get; set; } = "";
    [JsonPropertyName("file_size")] public long FileSize { get; set; }
    [JsonPropertyName("preview_url")] public string? PreviewUrl { get; set; }
    [JsonPropertyName("download_url")] public string? DownloadUrl { get; set; }
}

public sealed class ArchiveBrowseResultDto
{
    [JsonPropertyName("file_id")] public long FileId { get; set; }
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("format")] public string Format { get; set; } = "";
    [JsonPropertyName("folders")] public List<ArchiveVirtualFolderDto> Folders { get; set; } = [];
    [JsonPropertyName("files")] public List<ArchiveVirtualFileDto> Files { get; set; } = [];
}

public sealed class FileDownloadMetaDto
{
    [JsonPropertyName("file_id")] public long FileId { get; set; }
    [JsonPropertyName("filename")] public string Filename { get; set; } = "";
    [JsonPropertyName("mime_type")] public string MimeType { get; set; } = "";
    [JsonPropertyName("file_size")] public long FileSize { get; set; }
    [JsonPropertyName("download_url")] public string DownloadUrl { get; set; } = "";
    [JsonPropertyName("expires_at")] public string? ExpiresAt { get; set; }
}

public sealed class FileBatchDownloadManifestDto
{
    [JsonPropertyName("items")] public List<FileDownloadMetaDto> Items { get; set; } = [];
    [JsonPropertyName("failures")] public List<BatchFileFailureDto>? Failures { get; set; }
}

public sealed class BatchFileFailureDto
{
    [JsonPropertyName("file_id")] public long FileId { get; set; }
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
}

public sealed class BatchFileMutationResultDto
{
    [JsonPropertyName("deleted")] public List<long>? Deleted { get; set; }
    [JsonPropertyName("moved")] public List<long>? Moved { get; set; }
    [JsonPropertyName("repriced_count")] public int? RepricedCount { get; set; }
    [JsonPropertyName("message")] public string? Message { get; set; }
    [JsonPropertyName("failures")] public List<BatchFileFailureDto>? Failures { get; set; }
}

public sealed class OverviewSearchLocateDto
{
    [JsonPropertyName("source")] public string? Source { get; set; }
    [JsonPropertyName("file_id")] public long? FileId { get; set; }
    [JsonPropertyName("submission_id")] public long? SubmissionId { get; set; }
    [JsonPropertyName("item_id")] public long? ItemId { get; set; }
    [JsonPropertyName("order_no")] public string? OrderNo { get; set; }
    [JsonPropertyName("material_id")] public long? MaterialId { get; set; }
    [JsonPropertyName("resource_id")] public string? ResourceId { get; set; }
    [JsonPropertyName("query")] public string? Query { get; set; }
}

public sealed class OverviewSearchRowDto
{
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    [JsonPropertyName("scope")] public string? Scope { get; set; }
    [JsonPropertyName("source_label")] public string? SourceLabel { get; set; }
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("primary_code")] public string PrimaryCode { get; set; } = "";
    [JsonPropertyName("secondary_code")] public string? SecondaryCode { get; set; }
    [JsonPropertyName("order_no")] public string? OrderNo { get; set; }
    [JsonPropertyName("creator_name")] public string? CreatorName { get; set; }
    [JsonPropertyName("business_month")] public string? BusinessMonth { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
    [JsonPropertyName("page_count")] public int? PageCount { get; set; }
    [JsonPropertyName("amount"), JsonConverter(typeof(SafeNullableDecimalConverter))] public decimal? Amount { get; set; }
    [JsonPropertyName("created_at")] public string CreatedAt { get; set; } = "";
    [JsonPropertyName("locate")] public OverviewSearchLocateDto? Locate { get; set; }
}

public sealed class OverviewSearchResultDto
{
    [JsonPropertyName("items")] public List<OverviewSearchRowDto> Items { get; set; } = [];
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("page")] public int Page { get; set; }
    [JsonPropertyName("size")] public int Size { get; set; }
}

// =========================================================================
// 运营素材库、客户端发布素材与内网加速媒体分发
// =========================================================================

public sealed class MediaCapabilitiesDto
{
    [JsonPropertyName("lan_available")] public bool LanAvailable { get; set; }
    [JsonPropertyName("gateway_id")] public string GatewayId { get; set; } = "";
    [JsonPropertyName("gateway_url")] public string GatewayUrl { get; set; } = "";
}

public sealed class MediaDeliveryChannelDto
{
    [JsonPropertyName("state")] public string State { get; set; } = "";
    [JsonPropertyName("url")] public string? Url { get; set; }
    [JsonPropertyName("gateway_id")] public string? GatewayId { get; set; }
    [JsonPropertyName("expires_at")] public string? ExpiresAt { get; set; }
}

public sealed class MediaAccessRequestDto
{
    [JsonPropertyName("resource_kind")] public string ResourceKind { get; set; } = "asset";
    [JsonPropertyName("resource_id")] public string ResourceId { get; set; } = "";
    [JsonPropertyName("item_id")] public long? ItemId { get; set; }
    [JsonPropertyName("purpose")] public string Purpose { get; set; } = "preview";
    [JsonPropertyName("rendition")] public string Rendition { get; set; } = "preview";
    [JsonPropertyName("delivery")] public string? Delivery { get; set; }
    [JsonPropertyName("expected_source_version")] public string? ExpectedSourceVersion { get; set; }
}

public sealed class MediaDeliveryInfoDto
{
    [JsonPropertyName("download_mode")] public string DownloadMode { get; set; } = "";
    [JsonPropertyName("download_url")] public string? DownloadUrl { get; set; }
    [JsonPropertyName("filename")] public string Filename { get; set; } = "";
    [JsonPropertyName("file_size")] public long FileSize { get; set; }
    [JsonPropertyName("mime_type")] public string? MimeType { get; set; }
    [JsonPropertyName("preview_available")] public bool PreviewAvailable { get; set; }
    [JsonPropertyName("access_hint")] public string? AccessHint { get; set; }
    [JsonPropertyName("expires_at")] public string? ExpiresAt { get; set; }
    [JsonPropertyName("source_version")] public string? SourceVersion { get; set; }
    [JsonPropertyName("content_id")] public string? ContentId { get; set; }
    [JsonPropertyName("rendition")] public string? Rendition { get; set; }
    [JsonPropertyName("state")] public string? State { get; set; }
    [JsonPropertyName("job_id")] public string? JobId { get; set; }
    [JsonPropertyName("retryable")] public bool Retryable { get; set; }
    [JsonPropertyName("error_code")] public string? ErrorCode { get; set; }
    [JsonPropertyName("lan_delivery")] public MediaDeliveryChannelDto? LanDelivery { get; set; }
    [JsonPropertyName("cloud_delivery")] public MediaDeliveryChannelDto? CloudDelivery { get; set; }
    [JsonPropertyName("items")] public List<MediaDeliveryInfoDto>? Items { get; set; }

    [JsonIgnore] public bool UsedLan => !string.IsNullOrWhiteSpace(LanDelivery?.Url) && string.Equals(DownloadUrl, LanDelivery!.Url, StringComparison.Ordinal);
}

public sealed class SystemAssetRowDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("material_id")] public long? MaterialId { get; set; }
    [JsonPropertyName("resource_id")] public string? ResourceId { get; set; }
    [JsonPropertyName("source_type")] public string? SourceType { get; set; }
    [JsonPropertyName("source_label")] public string? SourceLabel { get; set; }
    [JsonPropertyName("asset_no")] public string? AssetNo { get; set; }
    [JsonPropertyName("scope_sku_code")] public string? ScopeSkuCode { get; set; }
    [JsonPropertyName("sku_code")] public string? SkuCode { get; set; }
    [JsonPropertyName("primary_sku_code")] public string? PrimarySkuCode { get; set; }
    [JsonPropertyName("file_name")] public string? FileName { get; set; }
    [JsonPropertyName("original_filename")] public string? OriginalFilename { get; set; }
    [JsonPropertyName("preview_url")] public string? PreviewUrl { get; set; }
    [JsonPropertyName("download_url")] public string? DownloadUrl { get; set; }
    [JsonPropertyName("mime_type")] public string? MimeType { get; set; }
    [JsonPropertyName("product_name")] public string? ProductName { get; set; }
    [JsonPropertyName("task_no")] public string? TaskNo { get; set; }
    [JsonPropertyName("business_lane")] public string? BusinessLane { get; set; }
    [JsonPropertyName("created_by_name")] public string? CreatedByName { get; set; }
    [JsonPropertyName("preview_available")] public bool PreviewAvailable { get; set; }
    [JsonPropertyName("origin_path")] public string? OriginPath { get; set; }
    [JsonPropertyName("created_at")] public string? CreatedAt { get; set; }
    [JsonPropertyName("resource_group_id")] public long? ResourceGroupId { get; set; }
    [JsonPropertyName("resource_mode")] public string? ResourceMode { get; set; }
    [JsonPropertyName("resource_item_count")] public int? ResourceItemCount { get; set; }

    [JsonIgnore]
    public string DisplayTitle => !string.IsNullOrWhiteSpace(ProductName) ? ProductName!
        : (!string.IsNullOrWhiteSpace(FileName) ? FileName!
        : (!string.IsNullOrWhiteSpace(OriginalFilename) ? OriginalFilename! : $"素材 #{Id}"));

    [JsonIgnore]
    public string DisplaySku => !string.IsNullOrWhiteSpace(PrimarySkuCode) ? PrimarySkuCode!
        : (!string.IsNullOrWhiteSpace(SkuCode) ? SkuCode! : (ScopeSkuCode ?? ""));
}

public sealed class MaterialFolderRowDto
{
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("source_type")] public string SourceType { get; set; } = "";
    [JsonPropertyName("file_count")] public int FileCount { get; set; }
    [JsonPropertyName("direct_file_count")] public int DirectFileCount { get; set; }
}

public sealed class MaterialBrowseResultDto
{
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("folders")] public List<MaterialFolderRowDto> Folders { get; set; } = [];
    [JsonPropertyName("files")] public List<SystemAssetRowDto> Files { get; set; } = [];
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("page")] public int Page { get; set; }
    [JsonPropertyName("size")] public int Size { get; set; }
}

public sealed class SystemSearchResultDto
{
    [JsonPropertyName("items")] public List<SystemAssetRowDto> Items { get; set; } = [];
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("page")] public int Page { get; set; }
    [JsonPropertyName("size")] public int Size { get; set; }
}

public sealed class ClientMaterialRowDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("asset_id")] public long AssetId { get; set; }
    [JsonPropertyName("source_type")] public string? SourceType { get; set; }
    [JsonPropertyName("source_ref")] public string? SourceRef { get; set; }
    [JsonPropertyName("resource_id")] public string? ResourceId { get; set; }
    [JsonPropertyName("source_label")] public string? SourceLabel { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("filename_snapshot")] public string FilenameSnapshot { get; set; } = "";
    [JsonPropertyName("mime_type_snapshot")] public string MimeTypeSnapshot { get; set; } = "";
    [JsonPropertyName("file_size_snapshot")] public long FileSizeSnapshot { get; set; }
    [JsonPropertyName("sku_code")] public string? SkuCode { get; set; }
    [JsonPropertyName("primary_sku_code")] public string? PrimarySkuCode { get; set; }
    [JsonPropertyName("business_lane")] public string? BusinessLane { get; set; }
    [JsonPropertyName("preview_available")] public bool PreviewAvailable { get; set; }
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("sort_order")] public int SortOrder { get; set; }
    [JsonPropertyName("resource_group_id")] public long? ResourceGroupId { get; set; }
    [JsonPropertyName("published_at")] public string? PublishedAt { get; set; }
}

public sealed class ClientMaterialSearchResultDto
{
    [JsonPropertyName("items")] public List<ClientMaterialRowDto> Items { get; set; } = [];
    [JsonPropertyName("total")] public int Total { get; set; }
    [JsonPropertyName("page")] public int Page { get; set; }
    [JsonPropertyName("size")] public int Size { get; set; }
}

public sealed class WorkbenchBatchJobDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("job_id")] public string JobId { get; set; } = "";
    [JsonPropertyName("job_type")] public string JobType { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("action")] public string Action { get; set; } = "";
    [JsonPropertyName("total_count")] public int TotalCount { get; set; }
    [JsonPropertyName("processed_count")] public int ProcessedCount { get; set; }
    [JsonPropertyName("failed_count")] public int FailedCount { get; set; }
    [JsonPropertyName("error_message")] public string? ErrorMessage { get; set; }
    [JsonPropertyName("created_at")] public string CreatedAt { get; set; } = "";
}

public sealed class WorkbenchBatchJobListDto
{
    [JsonPropertyName("items")] public List<WorkbenchBatchJobDto> Items { get; set; } = [];
    [JsonPropertyName("total")] public int Total { get; set; }
}

public sealed class ClientMaterialBatchUpdateResultDto
{
    [JsonPropertyName("requested")] public int Requested { get; set; }
    [JsonPropertyName("created")] public int Created { get; set; }
    [JsonPropertyName("updated")] public int Updated { get; set; }
    [JsonPropertyName("enabled")] public int Enabled { get; set; }
    [JsonPropertyName("disabled")] public int Disabled { get; set; }
    [JsonPropertyName("removed")] public int Removed { get; set; }
    [JsonPropertyName("failed")] public int Failed { get; set; }
    [JsonPropertyName("async_required")] public bool AsyncRequired { get; set; }
    [JsonPropertyName("job_id")] public string? JobId { get; set; }
    [JsonPropertyName("job")] public WorkbenchBatchJobDto? Job { get; set; }
    [JsonPropertyName("message")] public string? Message { get; set; }
}

// =========================================================================
// 计件结算全套 DTO（脱敏容错 + 批次 + 质检纠错 + 补录 + 统计报表）
// =========================================================================

public sealed class WorkbenchSubmissionRowDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("submission_no")] public string SubmissionNo { get; set; } = "";
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("submitted_at")] public string? SubmittedAt { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("item_count")] public int ItemCount { get; set; }
    [JsonPropertyName("file_count")] public int FileCount { get; set; }
    [JsonPropertyName("page_count")] public int PageCount { get; set; }
    [JsonPropertyName("gross_total"), JsonConverter(typeof(SafeDecimalConverter))] public decimal GrossTotal { get; set; }
}

public sealed class WorkbenchSubmissionItemRowDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("submission_id")] public long SubmissionId { get; set; }
    [JsonPropertyName("payee_user_id")] public long PayeeUserId { get; set; }
    [JsonPropertyName("entry_kind")] public string EntryKind { get; set; } = "normal";
    [JsonPropertyName("order_no")] public string OrderNo { get; set; } = "";
    [JsonPropertyName("difficulty_class")] public string DifficultyClass { get; set; } = "";
    [JsonPropertyName("finalized")] public bool Finalized { get; set; }
    [JsonPropertyName("page_count")] public int PageCount { get; set; }
    [JsonPropertyName("item_count")] public int ItemCount { get; set; }
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("gross_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal GrossAmount { get; set; }
    [JsonPropertyName("pricing_status")] public string PricingStatus { get; set; } = "";
    [JsonPropertyName("qc_status")] public string QcStatus { get; set; } = "";
    [JsonPropertyName("settlement_status")] public string SettlementStatus { get; set; } = "";
}

public sealed class WorkbenchMySettlementMonthFullDto
{
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("item_count")] public int ItemCount { get; set; }
    [JsonPropertyName("page_count")] public int PageCount { get; set; }
    [JsonPropertyName("supplement_item_count")] public int SupplementItemCount { get; set; }
    [JsonPropertyName("supplement_page_count")] public int SupplementPageCount { get; set; }
    [JsonPropertyName("pending_pricing_count")] public int PendingPricingCount { get; set; }
    [JsonPropertyName("gross_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal GrossAmount { get; set; }
    [JsonPropertyName("deduction_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal DeductionAmount { get; set; }
    [JsonPropertyName("quality_actual_deduction_amount"), JsonConverter(typeof(SafeNullableDecimalConverter))] public decimal? QualityActualDeductionAmount { get; set; }
    [JsonPropertyName("welfare_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal WelfareAmount { get; set; }
    [JsonPropertyName("supplement_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal SupplementAmount { get; set; }
    [JsonPropertyName("adjustment_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal AdjustmentAmount { get; set; }
    [JsonPropertyName("net_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal NetAmount { get; set; }
    [JsonPropertyName("actual_net_amount"), JsonConverter(typeof(SafeNullableDecimalConverter))] public decimal? ActualNetAmount { get; set; }
    [JsonPropertyName("confirmed_net_amount"), JsonConverter(typeof(SafeNullableDecimalConverter))] public decimal? ConfirmedNetAmount { get; set; }
    [JsonPropertyName("pending_confirmation_amount"), JsonConverter(typeof(SafeNullableDecimalConverter))] public decimal? PendingConfirmationAmount { get; set; }
    [JsonPropertyName("confirmed")] public bool Confirmed { get; set; }
    [JsonPropertyName("settlement_state")] public string SettlementState { get; set; } = "";
}

public sealed class WorkbenchMySettlementFullDto
{
    [JsonPropertyName("generated_at")] public string? GeneratedAt { get; set; }
    [JsonPropertyName("current_month")] public string CurrentMonth { get; set; } = "";
    [JsonPropertyName("estimated_net_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal EstimatedNetAmount { get; set; }
    [JsonPropertyName("months")] public List<WorkbenchMySettlementMonthFullDto> Months { get; set; } = [];
    [JsonPropertyName("supplement_permission")] public SupplementPermissionDto? SupplementPermission { get; set; }
    [JsonPropertyName("supplement_permissions")] public List<SupplementPermissionDto>? SupplementPermissions { get; set; }
    [JsonPropertyName("supplements")] public List<SettlementSupplementDto> Supplements { get; set; } = [];
}

public sealed class SettlementPayrollRowDto
{
    [JsonPropertyName("personnel_no")] public string? PersonnelNo { get; set; }
    [JsonPropertyName("payee_user_id")] public long PayeeUserId { get; set; }
    [JsonPropertyName("payee_name")] public string? PayeeName { get; set; }
    [JsonPropertyName("worker_type")] public string? WorkerType { get; set; }
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("row_type")] public string RowType { get; set; } = "normal_piecework";
    [JsonPropertyName("item_count")] public int ItemCount { get; set; }
    [JsonPropertyName("page_count")] public int PageCount { get; set; }
    [JsonPropertyName("gross_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal GrossAmount { get; set; }
    [JsonPropertyName("error_count")] public int ErrorCount { get; set; }
    [JsonPropertyName("deduction_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal DeductionAmount { get; set; }
    [JsonPropertyName("quality_actual_deduction_amount"), JsonConverter(typeof(SafeNullableDecimalConverter))] public decimal? QualityActualDeductionAmount { get; set; }
    [JsonPropertyName("welfare_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal WelfareAmount { get; set; }
    [JsonPropertyName("supplement_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal SupplementAmount { get; set; }
    [JsonPropertyName("adjustment_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal AdjustmentAmount { get; set; }
    [JsonPropertyName("net_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal NetAmount { get; set; }
    [JsonPropertyName("actual_net_amount"), JsonConverter(typeof(SafeNullableDecimalConverter))] public decimal? ActualNetAmount { get; set; }
    [JsonPropertyName("difficulty_piece_counts")] public Dictionary<string, int>? DifficultyPieceCounts { get; set; }

    /// <summary>对齐服务端 458fff09 / cf80b090 口径：常规毛额与补录毛额分字段存储，单行计件毛额为二者之和。</summary>
    [JsonIgnore]
    public decimal PieceworkGross => (Math.Round(GrossAmount * 100m, MidpointRounding.AwayFromZero)
        + Math.Round(SupplementAmount * 100m, MidpointRounding.AwayFromZero)) / 100m;
}

public sealed class SettlementPreviewDto
{
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("payroll_rows")] public List<SettlementPayrollRowDto> PayrollRows { get; set; } = [];
    [JsonPropertyName("totals")] public SettlementPayrollRowDto? Totals { get; set; }
}

public sealed class SettlementBatchFullDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("batch_no")] public string BatchNo { get; set; } = "";
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("item_count")] public int ItemCount { get; set; }
    [JsonPropertyName("gross_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal GrossAmount { get; set; }
    [JsonPropertyName("deduction_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal DeductionAmount { get; set; }
    [JsonPropertyName("welfare_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal WelfareAmount { get; set; }
    [JsonPropertyName("supplement_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal SupplementAmount { get; set; }
    [JsonPropertyName("adjustment_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal AdjustmentAmount { get; set; }
    [JsonPropertyName("net_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal NetAmount { get; set; }
    [JsonPropertyName("confirmed_at")] public string? ConfirmedAt { get; set; }
    [JsonPropertyName("cancelled_at")] public string? CancelledAt { get; set; }
    [JsonPropertyName("cancel_reason")] public string? CancelReason { get; set; }
}

public sealed class SettlementBatchDetailDto
{
    [JsonPropertyName("actual_net_amount"), JsonConverter(typeof(SafeNullableDecimalConverter))] public decimal? ActualNetAmount { get; set; }
    [JsonPropertyName("batch")] public SettlementBatchFullDto? Batch { get; set; }
    [JsonPropertyName("payroll_rows")] public List<SettlementPayrollRowDto> PayrollRows { get; set; } = [];
}

public sealed class SettlementAdjustmentDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("batch_id")] public long? BatchId { get; set; }
    [JsonPropertyName("payee_user_id")] public long PayeeUserId { get; set; }
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("adjustment_type")] public string AdjustmentType { get; set; } = "";
    [JsonPropertyName("amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal Amount { get; set; }
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
}

public sealed class QualityActualDeductionItemDto
{
    [JsonPropertyName("payee_user_id")] public long PayeeUserId { get; set; }
    [JsonPropertyName("quality_actual_deduction_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal QualityActualDeductionAmount { get; set; }
    [JsonPropertyName("payroll_row_type")] public string? PayrollRowType { get; set; }
}

public sealed class QualityActualDeductionsResponseDto
{
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("locked")] public bool Locked { get; set; }
    [JsonPropertyName("deductions")] public List<QualityActualDeductionItemDto> Deductions { get; set; } = [];
}

public sealed class QualityImportReviewRowDto
{
    [JsonPropertyName("sheet")] public int Sheet { get; set; }
    [JsonPropertyName("row")] public int Row { get; set; }
    [JsonPropertyName("payee_name")] public string PayeeName { get; set; } = "";
    [JsonPropertyName("occurred_date")] public string OccurredDate { get; set; } = "";
    [JsonPropertyName("difficulty_class")] public string DifficultyClass { get; set; } = "";
    [JsonPropertyName("error_count")] public int ErrorCount { get; set; }
    [JsonPropertyName("issue_description")] public string IssueDescription { get; set; } = "";
    [JsonPropertyName("order_no")] public string OrderNo { get; set; } = "";
    [JsonPropertyName("file_name")] public string FileName { get; set; } = "";
    [JsonPropertyName("payroll_row_type")] public string PayrollRowType { get; set; } = "";
    [JsonPropertyName("needs_payroll_type")] public bool NeedsPayrollType { get; set; }
    [JsonPropertyName("match_status")] public string MatchStatus { get; set; } = "";
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("blocking")] public bool Blocking { get; set; }
}

public sealed class QualityImportRowOverrideDto
{
    [JsonPropertyName("sheet")] public int Sheet { get; set; }
    [JsonPropertyName("row")] public int Row { get; set; }
    [JsonPropertyName("payroll_row_type")] public string PayrollRowType { get; set; } = "normal_piecework";
}

public sealed class ErrorImportRecordDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("payee_user_id")] public long? PayeeUserId { get; set; }
    [JsonPropertyName("payee_name")] public string? PayeeName { get; set; }
    [JsonPropertyName("order_no")] public string OrderNo { get; set; } = "";
    [JsonPropertyName("difficulty_class")] public string DifficultyClass { get; set; } = "";
    [JsonPropertyName("occurred_date")] public string? OccurredDate { get; set; }
    [JsonPropertyName("error_count")] public int ErrorCount { get; set; }
    [JsonPropertyName("deduction_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal DeductionAmount { get; set; }
    [JsonPropertyName("payroll_row_type")] public string? PayrollRowType { get; set; }
    [JsonPropertyName("match_status")] public string MatchStatus { get; set; } = "";
}

public sealed class ErrorImportBatchDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("import_no")] public string ImportNo { get; set; } = "";
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("original_filename")] public string OriginalFilename { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("total_rows")] public int TotalRows { get; set; }
    [JsonPropertyName("matched_rows")] public int MatchedRows { get; set; }
    [JsonPropertyName("unmatched_rows")] public int UnmatchedRows { get; set; }
    [JsonPropertyName("ambiguous_rows")] public int AmbiguousRows { get; set; }
    [JsonPropertyName("error_count")] public int ErrorCount { get; set; }
    [JsonPropertyName("deduction_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal DeductionAmount { get; set; }
    [JsonPropertyName("error_message")] public string? ErrorMessage { get; set; }
    [JsonPropertyName("created_at")] public string CreatedAt { get; set; } = "";
    [JsonPropertyName("records")] public List<ErrorImportRecordDto>? Records { get; set; }
}

public sealed class SupplementPermissionDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("payee_user_id")] public long PayeeUserId { get; set; }
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
    [JsonPropertyName("granted_at")] public string? GrantedAt { get; set; }
}

public sealed class SettlementSupplementFileDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("display_name")] public string? DisplayName { get; set; }
    [JsonPropertyName("original_filename")] public string? OriginalFilename { get; set; }

    [JsonIgnore]
    public string BestName => !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName! : (OriginalFilename ?? "");
}

public sealed class SettlementSupplementDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("submission_item_id")] public long? SubmissionItemId { get; set; }
    [JsonPropertyName("payee_user_id")] public long PayeeUserId { get; set; }
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("linked_batch_id")] public long? LinkedBatchId { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("order_no")] public string OrderNo { get; set; } = "";
    [JsonPropertyName("supplement_date")] public string? SupplementDate { get; set; }
    [JsonPropertyName("difficulty_class")] public string DifficultyClass { get; set; } = "";
    [JsonPropertyName("finalized")] public bool Finalized { get; set; }
    [JsonPropertyName("page_count")] public int PageCount { get; set; }
    [JsonPropertyName("gross_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal GrossAmount { get; set; }
    [JsonPropertyName("files")] public List<SettlementSupplementFileDto>? Files { get; set; }
}

public sealed class SettlementSupplementImportResultDto
{
    [JsonPropertyName("created")] public List<SettlementSupplementDto> Created { get; set; } = [];
    [JsonPropertyName("failures")] public List<ExcelRowFailureDto> Failures { get; set; } = [];
}

public sealed class ExcelRowFailureDto
{
    [JsonPropertyName("row")] public int Row { get; set; }
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
}

public sealed class SettlementReportDifficultyMetricDto
{
    [JsonPropertyName("difficulty_class")] public string DifficultyClass { get; set; } = "";
    [JsonPropertyName("difficulty_coefficient"), JsonConverter(typeof(SafeDecimalConverter))] public decimal DifficultyCoefficient { get; set; }
    [JsonPropertyName("coefficient_subtotal"), JsonConverter(typeof(SafeDecimalConverter))] public decimal CoefficientSubtotal { get; set; }
    [JsonPropertyName("order_count")] public int OrderCount { get; set; }
    [JsonPropertyName("item_count")] public int ItemCount { get; set; }
    [JsonPropertyName("page_count")] public int PageCount { get; set; }
    [JsonPropertyName("gross_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal GrossAmount { get; set; }
    [JsonPropertyName("error_count")] public int ErrorCount { get; set; }
    [JsonPropertyName("deduction_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal DeductionAmount { get; set; }
    [JsonPropertyName("error_rate"), JsonConverter(typeof(SafeDecimalConverter))] public decimal ErrorRate { get; set; }
}

public sealed class SettlementReportRowDto
{
    [JsonPropertyName("personnel_no")] public string PersonnelNo { get; set; } = "";
    [JsonPropertyName("worker_type")] public string WorkerType { get; set; } = "";
    [JsonPropertyName("payee_user_id")] public long PayeeUserId { get; set; }
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("row_type")] public string RowType { get; set; } = "";
    [JsonPropertyName("creator_name")] public string CreatorName { get; set; } = "";
    [JsonPropertyName("job_grade")] public string JobGrade { get; set; } = "";
    [JsonPropertyName("order_count")] public int OrderCount { get; set; }
    [JsonPropertyName("item_count")] public int ItemCount { get; set; }
    [JsonPropertyName("page_count")] public int PageCount { get; set; }
    [JsonPropertyName("gross_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal GrossAmount { get; set; }
    [JsonPropertyName("error_count")] public int ErrorCount { get; set; }
    [JsonPropertyName("deduction_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal DeductionAmount { get; set; }
    [JsonPropertyName("quality_actual_deduction_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal QualityActualDeductionAmount { get; set; }
    [JsonPropertyName("welfare_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal WelfareAmount { get; set; }
    [JsonPropertyName("supplement_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal SupplementAmount { get; set; }
    [JsonPropertyName("adjustment_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal AdjustmentAmount { get; set; }
    [JsonPropertyName("net_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal NetAmount { get; set; }
    [JsonPropertyName("actual_net_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal ActualNetAmount { get; set; }
    [JsonPropertyName("monthly_coefficient"), JsonConverter(typeof(SafeDecimalConverter))] public decimal MonthlyCoefficient { get; set; }
    [JsonPropertyName("monthly_contribution_rate"), JsonConverter(typeof(SafeDecimalConverter))] public decimal MonthlyContributionRate { get; set; }
    [JsonPropertyName("monthly_error_rate"), JsonConverter(typeof(SafeDecimalConverter))] public decimal MonthlyErrorRate { get; set; }
    [JsonPropertyName("error_rate"), JsonConverter(typeof(SafeDecimalConverter))] public decimal ErrorRate { get; set; }
    [JsonPropertyName("difficulty_metrics")] public List<SettlementReportDifficultyMetricDto> DifficultyMetrics { get; set; } = [];

    /// <summary>对齐服务端 458fff09 / cf80b090 口径：常规毛额与补录毛额之和。</summary>
    [JsonIgnore]
    public decimal PieceworkGross => (Math.Round(GrossAmount * 100m, MidpointRounding.AwayFromZero)
        + Math.Round(SupplementAmount * 100m, MidpointRounding.AwayFromZero)) / 100m;
}

public sealed class SettlementReportDto
{
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("difficulty_classes")] public List<string> DifficultyClasses { get; set; } = [];
    [JsonPropertyName("rows")] public List<SettlementReportRowDto> Rows { get; set; } = [];
    [JsonPropertyName("totals")] public SettlementReportRowDto? Totals { get; set; }
    [JsonPropertyName("generated_at")] public string? GeneratedAt { get; set; }
    [JsonPropertyName("settlement_data_mode")] public string? SettlementDataMode { get; set; }
}

// =========================================================================
// 计价规则与批量重算（5 类规则 + supersede + reprice-batch）
// =========================================================================

public sealed class DifficultyClassDto
{
    [JsonPropertyName("code")] public string Code { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("difficulty_coefficient"), JsonConverter(typeof(SafeDecimalConverter))] public decimal DifficultyCoefficient { get; set; } = 1m;
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("sort_order")] public int SortOrder { get; set; }
}

public sealed class PriceMatrixRowDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("worker_type")] public string WorkerType { get; set; } = "";
    [JsonPropertyName("job_grade")] public string JobGrade { get; set; } = "";
    [JsonPropertyName("difficulty_class")] public string DifficultyClass { get; set; } = "";
    [JsonPropertyName("unit_price"), JsonConverter(typeof(SafeDecimalConverter))] public decimal UnitPrice { get; set; }
    [JsonPropertyName("effective_from")] public string EffectiveFrom { get; set; } = "";
    [JsonPropertyName("effective_to")] public string? EffectiveTo { get; set; }
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("remark")] public string? Remark { get; set; }
}

public sealed class DeductionRuleRowDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("worker_type")] public string WorkerType { get; set; } = "";
    [JsonPropertyName("job_grade")] public string JobGrade { get; set; } = "";
    [JsonPropertyName("difficulty_class")] public string DifficultyClass { get; set; } = "";
    [JsonPropertyName("deduction_amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal DeductionAmount { get; set; }
    [JsonPropertyName("effective_from")] public string EffectiveFrom { get; set; } = "";
    [JsonPropertyName("effective_to")] public string? EffectiveTo { get; set; }
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("remark")] public string? Remark { get; set; }
}

public sealed class WelfareRuleRowDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("rule_name")] public string RuleName { get; set; } = "";
    [JsonPropertyName("worker_type")] public string WorkerType { get; set; } = "";
    [JsonPropertyName("job_grade")] public string JobGrade { get; set; } = "";
    [JsonPropertyName("rule_type")] public string RuleType { get; set; } = "";
    [JsonPropertyName("amount"), JsonConverter(typeof(SafeDecimalConverter))] public decimal Amount { get; set; }
    [JsonPropertyName("effective_from")] public string EffectiveFrom { get; set; } = "";
    [JsonPropertyName("effective_to")] public string? EffectiveTo { get; set; }
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("remark")] public string? Remark { get; set; }
}

public sealed class PromoCouponRowDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("coupon_code")] public string CouponCode { get; set; } = "";
    [JsonPropertyName("coupon_name")] public string CouponName { get; set; } = "";
    [JsonPropertyName("mode")] public string Mode { get; set; } = "";
    [JsonPropertyName("amount"), JsonConverter(typeof(SafeNullableDecimalConverter))] public decimal? Amount { get; set; }
    [JsonPropertyName("percent"), JsonConverter(typeof(SafeNullableDecimalConverter))] public decimal? Percent { get; set; }
    [JsonPropertyName("priority")] public int Priority { get; set; }
    [JsonPropertyName("worker_type")] public string WorkerType { get; set; } = "";
    [JsonPropertyName("job_grade")] public string JobGrade { get; set; } = "";
    [JsonPropertyName("difficulty_class")] public string DifficultyClass { get; set; } = "";
    [JsonPropertyName("effective_from")] public string EffectiveFrom { get; set; } = "";
    [JsonPropertyName("effective_to")] public string? EffectiveTo { get; set; }
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("remark")] public string? Remark { get; set; }
}

public sealed class BatchRepriceScopeDto
{
    [JsonPropertyName("rule_id")] public long RuleId { get; set; }
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("payee_user_id")] public long? PayeeUserId { get; set; }
    [JsonPropertyName("payee_user_ids")] public List<long>? PayeeUserIds { get; set; }
    [JsonPropertyName("submitted_from")] public string? SubmittedFrom { get; set; }
    [JsonPropertyName("submitted_to")] public string? SubmittedTo { get; set; }
    [JsonPropertyName("include_priced")] public bool IncludePriced { get; set; }
}

public sealed class BatchRepricePreviewItemDto
{
    [JsonPropertyName("item_id")] public long ItemId { get; set; }
    [JsonPropertyName("payee_user_id")] public long PayeeUserId { get; set; }
    [JsonPropertyName("order_no")] public string OrderNo { get; set; } = "";
    [JsonPropertyName("submitted_on")] public string SubmittedOn { get; set; } = "";
    [JsonPropertyName("old_gross"), JsonConverter(typeof(SafeDecimalConverter))] public decimal OldGross { get; set; }
    [JsonPropertyName("new_gross"), JsonConverter(typeof(SafeDecimalConverter))] public decimal NewGross { get; set; }
}

public sealed class BatchRepricePreviewDto
{
    [JsonPropertyName("rule_id")] public long RuleId { get; set; }
    [JsonPropertyName("business_month")] public string BusinessMonth { get; set; } = "";
    [JsonPropertyName("count")] public int Count { get; set; }
    [JsonPropertyName("old_gross"), JsonConverter(typeof(SafeDecimalConverter))] public decimal OldGross { get; set; }
    [JsonPropertyName("new_gross"), JsonConverter(typeof(SafeDecimalConverter))] public decimal NewGross { get; set; }
    [JsonPropertyName("preview_token")] public string PreviewToken { get; set; } = "";
    [JsonPropertyName("items")] public List<BatchRepricePreviewItemDto> Items { get; set; } = [];
}

public sealed class BatchRepriceResultDto
{
    [JsonPropertyName("updated")] public int Updated { get; set; }
    [JsonPropertyName("old_gross"), JsonConverter(typeof(SafeDecimalConverter))] public decimal OldGross { get; set; }
    [JsonPropertyName("new_gross"), JsonConverter(typeof(SafeDecimalConverter))] public decimal NewGross { get; set; }
}
