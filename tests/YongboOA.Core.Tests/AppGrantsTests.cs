using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Xunit;
using YongboOA.Core.Api;
using YongboOA.Core.Models;

namespace YongboOA.Core.Tests;

public sealed class AppGrantsTests
{
    [Fact]
    public void ExplicitGrantedApps_OverrideLegacySuperAdmin()
    {
        var actor = new OaActorDto
        {
            SuperAdmin = true,
            Roles = ["super_admin"],
            GrantedApps = new Dictionary<string, string>
            {
                ["design_tasks"] = "designer",
                ["material_library"] = "VIEW"
            },
            DataVisibility = new DataVisibilityDto
            {
                ShopScopeMode = "none",
                CanViewCost = false,
                SettlementVisible = false,
                PeopleScope = "self"
            }
        };

        var eval = AppGrantEvaluator.Evaluate(actor, new FrontendAccessDto { IsSuperAdmin = true });

        Assert.Equal(AppGrantLevels.Designer, eval.Apps[AppGrantCodes.DesignTasks]);
        Assert.Equal(AppGrantLevels.View, eval.Apps[AppGrantCodes.MaterialLibrary]);
        Assert.Equal(AppGrantLevels.None, eval.Apps[AppGrantCodes.CommerceOrders]);
        Assert.Equal(AppGrantLevels.None, eval.Apps[AppGrantCodes.OrgManagement]);
        Assert.Equal("none", eval.Visibility.ShopScopeMode);
        Assert.False(eval.Visibility.CanViewCost);
        Assert.False(eval.Visibility.SettlementVisible);
        Assert.Equal("self", eval.Visibility.PeopleScope);
    }

    [Fact]
    public void EmptyGrantedApps_FallsBackToLegacy()
    {
        var actor = new OaActorDto
        {
            SuperAdmin = true,
            GrantedApps = new Dictionary<string, string>()
        };

        var eval = AppGrantEvaluator.Evaluate(actor);

        Assert.Equal(AppGrantLevels.Super, eval.Apps[AppGrantCodes.OrgManagement]);
        Assert.Equal(AppGrantLevels.View, eval.Apps[AppGrantCodes.CommerceOrders]);
        Assert.Equal("all", eval.Visibility.ShopScopeMode);
        Assert.True(eval.Visibility.CanViewCost);
        Assert.Equal("company", eval.Visibility.PeopleScope);
    }

    [Theory]
    [MemberData(nameof(LegacyPersonas))]
    public void LegacyPersona_MatchesExpectedAppsAndVisibility(string persona, string placement, IReadOnlyDictionary<string, string> expected, string shop, bool cost, string people)
    {
        OaActorDto? actor = null;
        FrontendAccessDto? access = null;
        AssetWorkbenchBootstrapDto? bootstrap = null;
        switch (placement)
        {
            case "actor":
                actor = new OaActorDto { Roles = [persona] };
                break;
            case "access":
                access = new FrontendAccessDto { Roles = [persona] };
                break;
            default:
                bootstrap = new AssetWorkbenchBootstrapDto
                {
                    Access = new AssetWorkbenchAccessDto { AssetRoles = [persona] }
                };
                break;
        }

        var eval = AppGrantEvaluator.Evaluate(actor, access, bootstrap);

        foreach (var code in AppGrantCodes.All)
            Assert.Equal(expected[code], eval.Apps[code]);
        Assert.Equal(shop, eval.Visibility.ShopScopeMode);
        Assert.Equal(cost, eval.Visibility.CanViewCost);
        Assert.True(eval.Visibility.SettlementVisible);
        Assert.Equal(people, eval.Visibility.PeopleScope);
    }

    public static IEnumerable<object[]> LegacyPersonas()
    {
        foreach (var placement in new[] { "actor", "access", "bootstrap" })
        {
            yield return Row(placement, "super_admin", SuperApps(), "all", true, "company");
            yield return Row(placement, "operations", OperationsApps(), "assigned", true, "self");
            yield return Row(placement, "designer", DesignerApps(), "none", false, "self");
            yield return Row(placement, "asset_submitter", SubmitterApps(), "none", false, "self");
            yield return Row(placement, "warehouse_asset_reader", WarehouseApps(), "assigned", false, "self");
            yield return Row(placement, "asset_settlement", SettlementApps(), "none", false, "department");
        }
    }

    [Fact]
    public void LegacyActions_RaiseFinanceAndPeopleWithoutBecomingSuper()
    {
        var actor = new OaActorDto
        {
            Roles = ["designer"],
            Actions = new Dictionary<string, bool>
            {
                ["finance.approve"] = true,
                ["people.manage"] = true,
                ["finance.submit"] = true
            }
        };

        var eval = AppGrantEvaluator.Evaluate(actor);

        Assert.Equal(AppGrantLevels.Designer, eval.Apps[AppGrantCodes.DesignTasks]);
        Assert.Equal(AppGrantLevels.Approve, eval.Apps[AppGrantCodes.FinanceApproval]);
        Assert.Equal(AppGrantLevels.Hr, eval.Apps[AppGrantCodes.OrgManagement]);
        Assert.Equal("department", eval.Visibility.PeopleScope);
        Assert.NotEqual(AppGrantLevels.Super, eval.Apps[AppGrantCodes.OrgManagement]);
    }

    [Fact]
    public void HiddenSettlementProfile_ForcesSettlementInvisibleOnLegacyPath()
    {
        var eval = AppGrantEvaluator.Evaluate(
            new OaActorDto { Roles = ["designer"] },
            bootstrap: new AssetWorkbenchBootstrapDto
            {
                Profile = new AssetWorkbenchProfileDto { SettlementVisible = false }
            });

        Assert.False(eval.Visibility.SettlementVisible);
        Assert.Equal(AppGrantLevels.Designer, eval.Apps[AppGrantCodes.DesignTasks]);
    }

    [Fact]
    public void ModuleCatalog_UsesNewGroupsAndAppCodes()
    {
        Assert.Equal(
            new[] { "", "沟通", "电商与供应链", "商品视觉与素材", "定制交付与计件", "中台与管理" },
            OaModuleCatalog.Groups);
        Assert.Equal("工作台", OaModuleCatalog.Get(OaModule.Work).Title);
        Assert.Equal("企业消息", OaModuleCatalog.Get(OaModule.Im).Title);
        Assert.Equal("订单与履约", OaModuleCatalog.Get(OaModule.Orders).Title);
        Assert.Equal("店铺对账与盈亏", OaModuleCatalog.Get(OaModule.Recon).Title);
        Assert.Equal("供应链与库存", OaModuleCatalog.Get(OaModule.Goods).Title);
        Assert.Equal("设计任务", OaModuleCatalog.Get(OaModule.Tasks).Title);
        Assert.Equal("成品素材库", OaModuleCatalog.Get(OaModule.Assets).Title);
        Assert.Equal("定制交稿台", OaModuleCatalog.Get(OaModule.Delivery).Title);
        Assert.Equal("upload", OaModuleCatalog.Get(OaModule.Delivery).Icon);
        Assert.Equal("计件与结算", OaModuleCatalog.Get(OaModule.Settle).Title);
        Assert.Equal("财务审批", OaModuleCatalog.Get(OaModule.Approve).Title);
        Assert.Equal("组织与人员", OaModuleCatalog.Get(OaModule.People).Title);
        Assert.Equal("经营看板", OaModuleCatalog.Get(OaModule.Dash).Title);
        Assert.Equal("通知", OaModuleCatalog.Get(OaModule.Inbox).Title);
        Assert.Equal("消息", OaModuleCatalog.Get(OaModule.Inbox).Group);

        Assert.Null(OaModuleCatalog.AppCodeForModule(OaModule.Work));
        Assert.Null(OaModuleCatalog.AppCodeForModule(OaModule.Im));
        Assert.Null(OaModuleCatalog.AppCodeForModule(OaModule.Inbox));
        Assert.Equal(AppGrantCodes.CommerceOrders, OaModuleCatalog.AppCodeForModule(OaModule.Orders));
        Assert.Equal(AppGrantCodes.CommerceOrders, OaModuleCatalog.AppCodeForModule(OaModule.Recon));
        Assert.Equal(AppGrantCodes.CommerceOrders, OaModuleCatalog.AppCodeForModule(OaModule.Dash));
        Assert.Equal(AppGrantCodes.ScmInventory, OaModuleCatalog.AppCodeForModule(OaModule.Goods));
        Assert.Equal(AppGrantCodes.DesignTasks, OaModuleCatalog.AppCodeForModule(OaModule.Tasks));
        Assert.Equal(AppGrantCodes.MaterialLibrary, OaModuleCatalog.AppCodeForModule(OaModule.Assets));
        Assert.Equal(AppGrantCodes.CustomDelivery, OaModuleCatalog.AppCodeForModule(OaModule.Delivery));
        Assert.Equal(AppGrantCodes.PieceworkSettlement, OaModuleCatalog.AppCodeForModule(OaModule.Settle));
        Assert.Equal(AppGrantCodes.FinanceApproval, OaModuleCatalog.AppCodeForModule(OaModule.Approve));
        Assert.Equal(AppGrantCodes.OrgManagement, OaModuleCatalog.AppCodeForModule(OaModule.People));
        Assert.Contains(nameof(OaModule.Delivery), Enum.GetNames<OaModule>());
    }

    [Fact]
    public void DefaultCatalog_CoversEightAppsAndSixPresets()
    {
        var catalog = AppGrantsCatalogDefaults.BuildDefault();

        Assert.Equal(AppGrantCodes.All, catalog.Apps.Select(app => app.AppCode).ToArray());
        Assert.Equal(6, catalog.Presets.Count);
        Assert.Equal(
            new[] { "super_admin", "operations", "designer", "asset_submitter", "warehouse_asset_reader", "asset_settlement" },
            catalog.Presets.Select(preset => preset.Code).ToArray());

        foreach (var app in catalog.Apps)
        {
            Assert.False(string.IsNullOrWhiteSpace(app.Name));
            Assert.False(string.IsNullOrWhiteSpace(app.Group));
            Assert.Equal(AppGrantCodes.LevelsFor(app.AppCode), app.Levels.Select(level => level.Value).ToArray());
        }

        foreach (var preset in catalog.Presets)
        {
            var eval = AppGrantEvaluator.Evaluate(new OaActorDto { Roles = [preset.Code] });
            foreach (var code in AppGrantCodes.All)
                Assert.Equal(eval.Apps[code], preset.Apps[code]);
            Assert.Equal(eval.Visibility.ShopScopeMode, preset.DataVisibility.ShopScopeMode);
            Assert.Equal(eval.Visibility.CanViewCost, preset.DataVisibility.CanViewCost);
            Assert.Equal(eval.Visibility.PeopleScope, preset.DataVisibility.PeopleScope);
        }
    }

    [Fact]
    public void GrantDtos_UseSnakeCaseJsonNames()
    {
        var actor = new OaActorDto
        {
            GrantedApps = new Dictionary<string, string> { ["design_tasks"] = "designer" },
            DataVisibility = new DataVisibilityDto
            {
                ShopScopeMode = "all",
                CanViewCost = true,
                SettlementVisible = false,
                PeopleScope = "company"
            }
        };

        var json = JsonSerializer.Serialize(actor, YongboHttpTransport.JsonOptions);
        Assert.Contains("\"granted_apps\"", json);
        Assert.Contains("\"data_visibility\"", json);
        Assert.Contains("\"shop_scope_mode\":\"all\"", json);
        Assert.Contains("\"can_view_cost\":true", json);
        Assert.Contains("\"settlement_visible\":false", json);
        Assert.Contains("\"people_scope\":\"company\"", json);

        var restored = JsonSerializer.Deserialize<OaActorDto>(json, YongboHttpTransport.JsonOptions);
        Assert.NotNull(restored);
        Assert.Equal("designer", restored!.GrantedApps!["design_tasks"]);
        Assert.Equal("all", restored.DataVisibility!.ShopScopeMode);
        Assert.True(restored.DataVisibility.CanViewCost);

        var catalogJson = JsonSerializer.Serialize(AppGrantsCatalogDefaults.BuildDefault().Apps[0], YongboHttpTransport.JsonOptions);
        Assert.Contains("\"app_code\":\"commerce_orders\"", catalogJson);
        Assert.Contains("\"levels\"", catalogJson);

        var saveJson = JsonSerializer.Serialize(new SaveUserAppGrantsRequestDto
        {
            Apps = new Dictionary<string, string> { ["org_management"] = "hr" },
            Reason = "入职"
        }, YongboHttpTransport.JsonOptions);
        using var saveDoc = JsonDocument.Parse(saveJson);
        Assert.Equal("入职", saveDoc.RootElement.GetProperty("reason").GetString());
        Assert.Equal("hr", saveDoc.RootElement.GetProperty("apps").GetProperty("org_management").GetString());
        Assert.True(saveDoc.RootElement.TryGetProperty("data_visibility", out _));
    }

    [Fact]
    public async Task AppGrantsClient_FallsBackOn404_AndWritesGrantEndpoints()
    {
        var mock = new MockHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/oa-api/apps/catalog")
                return Task.FromResult(Json("{\"error\":{\"code\":\"NOT_FOUND\",\"message\":\"missing\"}}", HttpStatusCode.NotFound));
            if (req.Method == HttpMethod.Get && path == "/oa-api/people/15/app-grants")
                return Task.FromResult(Json("{\"error\":{\"code\":\"NOT_FOUND\",\"message\":\"missing\"}}", HttpStatusCode.NotFound));
            if (req.Method == HttpMethod.Put && path == "/oa-api/people/15/app-grants")
                return Task.FromResult(Json("""{"data":{"user_id":15,"source":"manual","apps":{"design_tasks":"designer"},"data_visibility":{"shop_scope_mode":"none","can_view_cost":false,"settlement_visible":true,"people_scope":"self"},"updated_at":"2026-12-01T00:00:00Z"}}"""));
            if (req.Method == HttpMethod.Post && path == "/oa-api/people/15/app-grants/apply-preset")
                return Task.FromResult(Json("""{"data":{"user_id":15,"source":"preset","apps":{"commerce_orders":"view"},"data_visibility":{"shop_scope_mode":"assigned","can_view_cost":true,"settlement_visible":true,"people_scope":"self"}}}"""));
            return Task.FromResult(Json("{}", HttpStatusCode.NotFound));
        });

        using var api = new YongboApiFacade("https://oa.yongbo.cloud", customBusinessHandlerFactory: () => mock);
        var catalog = await api.AppGrants.GetCatalogAsync();
        Assert.Equal(8, catalog.Apps.Count);
        Assert.Null(await api.AppGrants.GetUserGrantsAsync(15));

        var saved = await api.AppGrants.SaveUserGrantsAsync(15, new SaveUserAppGrantsRequestDto
        {
            Apps = new Dictionary<string, string> { ["design_tasks"] = "designer" },
            DataVisibility = new DataVisibilityDto { ShopScopeMode = "none", CanViewCost = false },
            Reason = "岗位调整"
        });
        Assert.Equal(15, saved!.UserId);
        Assert.Equal("designer", saved.Apps["design_tasks"]);
        Assert.Equal(DateTimeOffset.Parse("2026-12-01T00:00:00Z"), saved.UpdatedAt);

        var applied = await api.AppGrants.ApplyPresetAsync(15, "operations", "套用运营预设");
        Assert.Equal("preset", applied!.Source);
        Assert.Equal(AppGrantLevels.View, applied.Apps["commerce_orders"]);

        var put = mock.Captured.Single(item => item.Method == HttpMethod.Put);
        using var putBody = JsonDocument.Parse(put.Body!);
        Assert.Equal("岗位调整", putBody.RootElement.GetProperty("reason").GetString());
        Assert.Equal("designer", putBody.RootElement.GetProperty("apps").GetProperty("design_tasks").GetString());
        Assert.Equal("none", putBody.RootElement.GetProperty("data_visibility").GetProperty("shop_scope_mode").GetString());

        var post = mock.Captured.Single(item => item.Method == HttpMethod.Post);
        Assert.EndsWith("/oa-api/people/15/app-grants/apply-preset", post.Uri.AbsolutePath);
        using var postBody = JsonDocument.Parse(post.Body!);
        Assert.Equal("operations", postBody.RootElement.GetProperty("preset_code").GetString());
        Assert.Equal("套用运营预设", postBody.RootElement.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task AppGrantsClient_UsesServerCatalogWhenPresent()
    {
        var mock = new MockHandler((_, _) => Task.FromResult(Json("""
            {"data":{"apps":[{"app_code":"commerce_orders","name":"订单","group":"电商与供应链","description":"服务端","levels":[{"value":"none","label":"无","description":""},{"value":"view","label":"查看","description":""}]}],"presets":[{"code":"operations","name":"运营","description":"","apps":{"commerce_orders":"view"},"data_visibility":{"shop_scope_mode":"assigned","can_view_cost":true,"settlement_visible":true,"people_scope":"self"}}]}}
            """)));
        using var api = new YongboApiFacade("https://oa.yongbo.cloud", customBusinessHandlerFactory: () => mock);

        var catalog = await api.AppGrants.GetCatalogAsync();

        var app = Assert.Single(catalog.Apps);
        Assert.Equal("commerce_orders", app.AppCode);
        Assert.Equal("服务端", app.Description);
        Assert.Equal("operations", Assert.Single(catalog.Presets).Code);
    }

    private static object[] Row(string placement, string persona, Dictionary<string, string> apps, string shop, bool cost, string people)
        => [persona, placement, apps, shop, cost, people];

    private static Dictionary<string, string> SuperApps() => new(StringComparer.OrdinalIgnoreCase)
    {
        [AppGrantCodes.CommerceOrders] = AppGrantLevels.View,
        [AppGrantCodes.ScmInventory] = AppGrantLevels.Manage,
        [AppGrantCodes.DesignTasks] = AppGrantLevels.Manager,
        [AppGrantCodes.MaterialLibrary] = AppGrantLevels.Manage,
        [AppGrantCodes.CustomDelivery] = AppGrantLevels.Manage,
        [AppGrantCodes.PieceworkSettlement] = AppGrantLevels.Admin,
        [AppGrantCodes.FinanceApproval] = AppGrantLevels.Approve,
        [AppGrantCodes.OrgManagement] = AppGrantLevels.Super
    };

    private static Dictionary<string, string> OperationsApps() => new(StringComparer.OrdinalIgnoreCase)
    {
        [AppGrantCodes.CommerceOrders] = AppGrantLevels.View,
        [AppGrantCodes.ScmInventory] = AppGrantLevels.View,
        [AppGrantCodes.DesignTasks] = AppGrantLevels.Requester,
        [AppGrantCodes.MaterialLibrary] = AppGrantLevels.View,
        [AppGrantCodes.CustomDelivery] = AppGrantLevels.None,
        [AppGrantCodes.PieceworkSettlement] = AppGrantLevels.None,
        [AppGrantCodes.FinanceApproval] = AppGrantLevels.Submit,
        [AppGrantCodes.OrgManagement] = AppGrantLevels.None
    };

    private static Dictionary<string, string> DesignerApps() => new(StringComparer.OrdinalIgnoreCase)
    {
        [AppGrantCodes.CommerceOrders] = AppGrantLevels.None,
        [AppGrantCodes.ScmInventory] = AppGrantLevels.None,
        [AppGrantCodes.DesignTasks] = AppGrantLevels.Designer,
        [AppGrantCodes.MaterialLibrary] = AppGrantLevels.View,
        [AppGrantCodes.CustomDelivery] = AppGrantLevels.None,
        [AppGrantCodes.PieceworkSettlement] = AppGrantLevels.Self,
        [AppGrantCodes.FinanceApproval] = AppGrantLevels.None,
        [AppGrantCodes.OrgManagement] = AppGrantLevels.None
    };

    private static Dictionary<string, string> SubmitterApps() => new(StringComparer.OrdinalIgnoreCase)
    {
        [AppGrantCodes.CommerceOrders] = AppGrantLevels.None,
        [AppGrantCodes.ScmInventory] = AppGrantLevels.None,
        [AppGrantCodes.DesignTasks] = AppGrantLevels.None,
        [AppGrantCodes.MaterialLibrary] = AppGrantLevels.View,
        [AppGrantCodes.CustomDelivery] = AppGrantLevels.Submit,
        [AppGrantCodes.PieceworkSettlement] = AppGrantLevels.Self,
        [AppGrantCodes.FinanceApproval] = AppGrantLevels.None,
        [AppGrantCodes.OrgManagement] = AppGrantLevels.None
    };

    private static Dictionary<string, string> WarehouseApps() => new(StringComparer.OrdinalIgnoreCase)
    {
        [AppGrantCodes.CommerceOrders] = AppGrantLevels.None,
        [AppGrantCodes.ScmInventory] = AppGrantLevels.View,
        [AppGrantCodes.DesignTasks] = AppGrantLevels.None,
        [AppGrantCodes.MaterialLibrary] = AppGrantLevels.View,
        [AppGrantCodes.CustomDelivery] = AppGrantLevels.None,
        [AppGrantCodes.PieceworkSettlement] = AppGrantLevels.None,
        [AppGrantCodes.FinanceApproval] = AppGrantLevels.None,
        [AppGrantCodes.OrgManagement] = AppGrantLevels.None
    };

    private static Dictionary<string, string> SettlementApps() => new(StringComparer.OrdinalIgnoreCase)
    {
        [AppGrantCodes.CommerceOrders] = AppGrantLevels.None,
        [AppGrantCodes.ScmInventory] = AppGrantLevels.None,
        [AppGrantCodes.DesignTasks] = AppGrantLevels.None,
        [AppGrantCodes.MaterialLibrary] = AppGrantLevels.View,
        [AppGrantCodes.CustomDelivery] = AppGrantLevels.None,
        [AppGrantCodes.PieceworkSettlement] = AppGrantLevels.Settlement,
        [AppGrantCodes.FinanceApproval] = AppGrantLevels.None,
        [AppGrantCodes.OrgManagement] = AppGrantLevels.None
    };

    private static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK)
        => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class MockHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string?, Task<HttpResponseMessage>> _responder;
        public List<(HttpMethod Method, Uri Uri, string? Body)> Captured { get; } = [];

        public MockHandler(Func<HttpRequestMessage, string?, Task<HttpResponseMessage>> responder) => _responder = responder;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = request.Content == null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            Captured.Add((request.Method, request.RequestUri!, body));
            return await _responder(request, body).ConfigureAwait(false);
        }
    }
}
