using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using YongboOA.Core.Models;

namespace YongboOA.Core.Api;

/// <summary>应用授权目录、人员授权读写与预设套用。兼容精简目录结构（code + string[] levels）与完整目录结构，旧服务缺失时回退到本地默认目录。</summary>
public sealed class AppGrantsClient
{
    private readonly YongboHttpTransport _transport;

    public AppGrantsClient(YongboHttpTransport transport) => _transport = transport;

    public async Task<AppCatalogDto> GetCatalogAsync(CancellationToken ct = default)
    {
        var fallback = AppGrantsCatalogDefaults.BuildDefault();
        try
        {
            var resp = await _transport.SendJsonAsync<ApiDataEnvelope<JsonElement>>(
                HttpMethod.Get,
                "/oa-api/apps/catalog",
                "/oa-api/apps/catalog",
                cancellationToken: ct).ConfigureAwait(false);
            if (resp.Data.ValueKind != JsonValueKind.Object)
                return fallback;

            var defaultByCode = fallback.Apps.ToDictionary(a => a.AppCode, StringComparer.OrdinalIgnoreCase);
            var apps = new List<AppCatalogItemDto>();
            if (resp.Data.TryGetProperty("apps", out var appsEl) && appsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in appsEl.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var code = item.TryGetProperty("app_code", out var ac) ? ac.GetString()
                        : (item.TryGetProperty("code", out var c) ? c.GetString() : null);
                    if (string.IsNullOrWhiteSpace(code)) continue;
                    defaultByCode.TryGetValue(code, out var def);

                    var name = item.TryGetProperty("name", out var n) && !string.IsNullOrWhiteSpace(n.GetString())
                        ? n.GetString()!
                        : (def?.Name ?? code);
                    var group = item.TryGetProperty("group", out var g) && !string.IsNullOrWhiteSpace(g.GetString())
                        ? g.GetString()!
                        : (def?.Group ?? "");
                    var desc = item.TryGetProperty("description", out var d) && !string.IsNullOrWhiteSpace(d.GetString())
                        ? d.GetString()!
                        : (def?.Description ?? "");

                    var levels = new List<AppLevelOptionDto>();
                    if (item.TryGetProperty("levels", out var lvEl) && lvEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var lv in lvEl.EnumerateArray())
                        {
                            if (lv.ValueKind == JsonValueKind.String)
                            {
                                var val = lv.GetString() ?? "";
                                var defLv = def?.Levels.FirstOrDefault(x => string.Equals(x.Value, val, StringComparison.OrdinalIgnoreCase));
                                levels.Add(defLv ?? new AppLevelOptionDto { Value = val, Label = val });
                            }
                            else if (lv.ValueKind == JsonValueKind.Object)
                            {
                                var val = lv.TryGetProperty("value", out var v) ? (v.GetString() ?? "") : "";
                                var lbl = lv.TryGetProperty("label", out var l) ? (l.GetString() ?? val) : val;
                                var ld = lv.TryGetProperty("description", out var ldesc) ? (ldesc.GetString() ?? "") : "";
                                levels.Add(new AppLevelOptionDto { Value = val, Label = lbl, Description = ld });
                            }
                        }
                    }
                    if (levels.Count == 0 && def != null) levels = def.Levels;

                    apps.Add(new AppCatalogItemDto
                    {
                        AppCode = code,
                        Name = def?.Name ?? name,
                        Group = group,
                        Description = desc,
                        Levels = levels
                    });
                }
            }

            var presets = new List<AppGrantPresetDto>();
            if (resp.Data.TryGetProperty("presets", out var presetsEl) && presetsEl.ValueKind == JsonValueKind.Array)
            {
                try
                {
                    var parsedPresets = JsonSerializer.Deserialize<List<AppGrantPresetDto>>(presetsEl.GetRawText());
                    if (parsedPresets != null) presets = parsedPresets;
                }
                catch { }
            }

            return new AppCatalogDto
            {
                Apps = apps.Count > 0 ? apps : fallback.Apps,
                Presets = presets.Count > 0 ? presets : fallback.Presets
            };
        }
        catch (YongboApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return fallback;
        }
        catch
        {
            return fallback;
        }
    }

    public async Task<UserAppGrantsDto?> GetUserGrantsAsync(long userId, CancellationToken ct = default)
    {
        var path = $"/oa-api/people/{userId}/app-grants";
        try
        {
            var resp = await _transport.SendJsonAsync<ApiDataEnvelope<UserAppGrantsDto>>(
                HttpMethod.Get,
                path,
                "/oa-api/people/{userId}/app-grants",
                cancellationToken: ct).ConfigureAwait(false);
            return resp.Data;
        }
        catch (YongboApiException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<UserAppGrantsDto?> SaveUserGrantsAsync(long userId, SaveUserAppGrantsRequestDto req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(req);
        var path = $"/oa-api/people/{userId}/app-grants";
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<UserAppGrantsDto>>(
            HttpMethod.Put,
            path,
            "/oa-api/people/{userId}/app-grants",
            req,
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    public async Task<UserAppGrantsDto?> ApplyPresetAsync(long userId, string presetCode, string? reason = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(presetCode))
            throw new ArgumentException("请指定授权预设。", nameof(presetCode));

        var path = $"/oa-api/people/{userId}/app-grants/apply-preset";
        var resp = await _transport.SendJsonAsync<ApiDataEnvelope<UserAppGrantsDto>>(
            HttpMethod.Post,
            path,
            "/oa-api/people/{userId}/app-grants/apply-preset",
            new ApplyPresetBody { PresetCode = presetCode.Trim(), Reason = reason },
            cancellationToken: ct).ConfigureAwait(false);
        return resp.Data;
    }

    private sealed class ApplyPresetBody
    {
        [JsonPropertyName("preset_code")] public string PresetCode { get; set; } = "";
        [JsonPropertyName("reason")] public string? Reason { get; set; }
    }
}

/// <summary>旧版服务未提供 /oa-api/apps/catalog 时使用的内置目录，等级与六类岗位预设与 <see cref="AppGrantEvaluator"/> 一致。</summary>
public static class AppGrantsCatalogDefaults
{
    public static AppCatalogDto BuildDefault()
    {
        return new AppCatalogDto
        {
            Apps =
            [
                App(AppGrantCodes.CommerceOrders, "订单与履约", "电商与供应链", "查看订单、履约进度，以及店铺对账与经营看板。"),
                App(AppGrantCodes.ScmInventory, "供应链与库存", "电商与供应链", "查看或管理库存、采购与供应链全景。"),
                App(AppGrantCodes.DesignTasks, "设计任务", "商品视觉与素材", "发起设计需求、执行设计或管理设计任务。"),
                App(AppGrantCodes.MaterialLibrary, "成品素材库", "商品视觉与素材", "查看或管理已归档的成品素材。"),
                App(AppGrantCodes.CustomDelivery, "定制交稿台", "定制交付与计件", "提交定制交稿，或管理交稿目录。"),
                App(AppGrantCodes.PieceworkSettlement, "计件与结算", "定制交付与计件", "查看本人计件，或办理、管理结算。"),
                App(AppGrantCodes.FinanceApproval, "财务审批", "中台与管理", "提交费用单据，或审批财务申请。"),
                App(AppGrantCodes.OrgManagement, "组织与人员", "中台与管理", "办理人事，或管理组织与应用授权。")
            ],
            Presets =
            [
                Preset("super_admin", "超级管理员", "可进入全部业务，并管理组织与授权。"),
                Preset("operations", "运营", "查看订单、库存与素材，可提设计需求和费用。"),
                Preset("designer", "设计师", "执行设计任务，查看素材，并看到本人计件。"),
                Preset("asset_submitter", "交稿人员", "提交定制交稿，查看素材，并看到本人计件。"),
                Preset("warehouse_asset_reader", "仓储只读", "查看库存与成品素材，不能改数。"),
                Preset("asset_settlement", "结算专员", "办理计件结算，并查看相关素材。")
            ]
        };
    }

    private static AppCatalogItemDto App(string code, string name, string group, string description)
    {
        return new AppCatalogItemDto
        {
            AppCode = code,
            Name = name,
            Group = group,
            Description = description,
            Levels = AppGrantCodes.LevelsFor(code).Select(value => new AppLevelOptionDto
            {
                Value = value,
                Label = LevelLabel(code, value),
                Description = LevelDescription(code, value)
            }).ToList()
        };
    }

    private static AppGrantPresetDto Preset(string code, string name, string description)
    {
        var eval = AppGrantEvaluator.Evaluate(new OaActorDto { Roles = [code] });
        return new AppGrantPresetDto
        {
            Code = code,
            Name = name,
            Description = description,
            Apps = new Dictionary<string, string>(eval.Apps, StringComparer.OrdinalIgnoreCase),
            DataVisibility = new DataVisibilityDto
            {
                ShopScopeMode = eval.Visibility.ShopScopeMode,
                CanViewCost = eval.Visibility.CanViewCost,
                SettlementVisible = eval.Visibility.SettlementVisible,
                PeopleScope = eval.Visibility.PeopleScope
            }
        };
    }

    private static string LevelLabel(string appCode, string level) => level switch
    {
        AppGrantLevels.None => "不可用",
        AppGrantLevels.View => "查看",
        AppGrantLevels.Manage => "管理",
        AppGrantLevels.Requester => "提需求",
        AppGrantLevels.Designer => "设计执行",
        AppGrantLevels.Manager => "设计管理",
        AppGrantLevels.Submit when appCode == AppGrantCodes.FinanceApproval => "提交",
        AppGrantLevels.Submit => "提交交稿",
        AppGrantLevels.Self => "仅本人",
        AppGrantLevels.Settlement => "办理结算",
        AppGrantLevels.Admin => "结算管理",
        AppGrantLevels.Approve => "审批",
        AppGrantLevels.Hr => "人事",
        AppGrantLevels.Executive => "高管",
        AppGrantLevels.Super => "超级管理",
        _ => level
    };

    private static string LevelDescription(string appCode, string level) => (appCode, level) switch
    {
        (_, AppGrantLevels.None) => "不能进入该应用。",
        (AppGrantCodes.CommerceOrders, AppGrantLevels.View) => "可查看订单、对账与经营看板。",
        (AppGrantCodes.ScmInventory, AppGrantLevels.View) => "可查看库存与供应链。",
        (AppGrantCodes.ScmInventory, AppGrantLevels.Manage) => "可管理库存、采购与供应链。",
        (AppGrantCodes.DesignTasks, AppGrantLevels.Requester) => "可发起设计需求。",
        (AppGrantCodes.DesignTasks, AppGrantLevels.Designer) => "可领取并完成设计任务。",
        (AppGrantCodes.DesignTasks, AppGrantLevels.Manager) => "可分派并管理设计任务。",
        (AppGrantCodes.MaterialLibrary, AppGrantLevels.View) => "可查看成品素材。",
        (AppGrantCodes.MaterialLibrary, AppGrantLevels.Manage) => "可管理成品素材。",
        (AppGrantCodes.CustomDelivery, AppGrantLevels.Submit) => "可提交定制交稿。",
        (AppGrantCodes.CustomDelivery, AppGrantLevels.Manage) => "可管理交稿目录与交稿。",
        (AppGrantCodes.PieceworkSettlement, AppGrantLevels.Self) => "只能查看本人计件。",
        (AppGrantCodes.PieceworkSettlement, AppGrantLevels.Settlement) => "可办理计件结算。",
        (AppGrantCodes.PieceworkSettlement, AppGrantLevels.Admin) => "可管理结算规则与结果。",
        (AppGrantCodes.FinanceApproval, AppGrantLevels.Submit) => "可提交财务申请。",
        (AppGrantCodes.FinanceApproval, AppGrantLevels.Approve) => "可审批财务申请。",
        (AppGrantCodes.OrgManagement, AppGrantLevels.Hr) => "可办理组织与人员事务。",
        (AppGrantCodes.OrgManagement, AppGrantLevels.Executive) => "可查看公司范围的组织信息。",
        (AppGrantCodes.OrgManagement, AppGrantLevels.Super) => "可管理组织，并分配应用授权。",
        _ => ""
    };
}
