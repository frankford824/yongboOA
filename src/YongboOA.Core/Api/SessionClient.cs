using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace YongboOA.Core.Api;

public sealed record SessionBootstrapSnapshot(
    WorkflowUserDto User,
    OaActorDto? OaActor,
    AssetWorkbenchEntryDto? WorkbenchEntry,
    AssetWorkbenchBootstrapDto? WorkbenchBootstrap
);

/// <summary>当新入职员工使用一次性初始密码首次登录时抛出，服务端仅放行改密与登出接口。</summary>
public sealed class MustChangePasswordException : Exception
{
    public string Username { get; }
    public string DisplayName { get; }

    public MustChangePasswordException(string username, string displayName)
        : base("首次登录必须先修改初始密码。")
    {
        Username = username;
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? username : displayName;
    }
}

/// <summary>会话、身份与工作台入口客户端（遵循统一 OA Cookie 与主站 Bearer 双模式契约）。</summary>
public sealed class SessionClient
{
    private readonly YongboHttpTransport _transport;

    public SessionClient(YongboHttpTransport transport) => _transport = transport;

    public async Task<SessionBootstrapSnapshot> LoginAsync(
        string username,
        string password,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            throw new ArgumentException("请输入账号和密码。");

        var loginResp = await _transport.SendJsonAsync<ApiDataEnvelope<AuthResultDto>>(
            HttpMethod.Post,
            "/v1/auth/login",
            "/v1/auth/login",
            new { username = username.Trim(), password },
            cancellationToken: ct).ConfigureAwait(false);

        if (_transport.AuthMode == ApiAuthMode.MainBearer)
        {
            var token = loginResp.Data?.Session?.Token;
            if (string.IsNullOrWhiteSpace(token))
                throw new YongboApiException(new ApiErrorInfo(
                    HttpStatusCode.Unauthorized,
                    "MISSING_BEARER_TOKEN",
                    "主站登录成功但未返回 session.token；若访问的是 OA 域名，请切换为“统一 OA 工作台 (Cookie)”模式。",
                    "",
                    "POST",
                    "/v1/auth/login",
                    []));
            _transport.SetBearerToken(token);
        }
        else if (_transport.AuthMode == ApiAuthMode.UnifiedOaCookie)
        {
            _transport.MarkOaSessionEstablished(true);
        }

        var loginUser = loginResp.Data?.User;
        if (loginUser?.MustChangePassword == true)
        {
            throw new MustChangePasswordException(
                string.IsNullOrWhiteSpace(loginUser.Username) ? username.Trim() : loginUser.Username,
                loginUser.EffectiveName);
        }

        return await HydrateIdentityAsync(loginUser, ct).ConfigureAwait(false);
    }

    /// <summary>首次登录强制修改初始密码（成功后服务端将吊销旧会话，需以新密码重新登录）。</summary>
    public async Task ChangePasswordAsync(
        string oldPassword,
        string newPassword,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(oldPassword) || string.IsNullOrWhiteSpace(newPassword))
            throw new ArgumentException("请输入当前密码和新密码。");

        await _transport.SendNoContentAsync(
            HttpMethod.Put,
            "/v1/auth/password",
            "/v1/auth/password",
            new { old_password = oldPassword, new_password = newPassword, confirm = newPassword },
            cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<SessionBootstrapSnapshot> HydrateIdentityAsync(
        WorkflowUserDto? fallbackUser = null,
        CancellationToken ct = default)
    {
        // /v1/auth/me 可能返回 { data: WorkflowUser } 或 { data: { user: WorkflowUser } }
        var meDoc = await _transport.SendJsonAsync<JsonDocument>(
            HttpMethod.Get,
            "/v1/auth/me",
            "/v1/auth/me",
            cancellationToken: ct).ConfigureAwait(false);

        WorkflowUserDto? user = null;
        using (meDoc)
        {
            var root = meDoc.RootElement;
            if (root.TryGetProperty("data", out var dataEl))
            {
                if (dataEl.ValueKind == JsonValueKind.Object && dataEl.TryGetProperty("user", out var nestedUser))
                    user = JsonSerializer.Deserialize<WorkflowUserDto>(nestedUser.GetRawText(), YongboHttpTransport.JsonOptions);
                else if (dataEl.ValueKind == JsonValueKind.Object)
                    user = JsonSerializer.Deserialize<WorkflowUserDto>(dataEl.GetRawText(), YongboHttpTransport.JsonOptions);
            }
        }

        user ??= fallbackUser;
        if (user is null || (user.Id <= 0 && string.IsNullOrWhiteSpace(user.Username)))
        {
            throw new YongboApiException(new ApiErrorInfo(
                HttpStatusCode.Unauthorized, "EMPTY_IDENTITY", "服务端未确认本次登录身份。", "", "GET", "/v1/auth/me", []));
        }

        OaActorDto? oaActor = null;
        if (_transport.AuthMode == ApiAuthMode.UnifiedOaCookie)
        {
            try
            {
                var oaResp = await _transport.SendJsonAsync<ApiDataEnvelope<OaActorDto>>(
                    HttpMethod.Get, "/oa-api/me", "/oa-api/me", cancellationToken: ct).ConfigureAwait(false);
                oaActor = oaResp.Data;
            }
            catch (YongboApiException ex) when (ex.IsForbidden || ex.StatusCode == HttpStatusCode.ServiceUnavailable || ex.StatusCode == HttpStatusCode.NotFound)
            {
                // OA 扩展不可用时继续保留主站能力
            }
        }

        AssetWorkbenchEntryDto? entry = null;
        AssetWorkbenchBootstrapDto? bootstrap = null;
        try
        {
            var entryResp = await _transport.SendJsonAsync<ApiDataEnvelope<AssetWorkbenchEntryDto>>(
                HttpMethod.Get, "/v1/asset-workbench/entry", "/v1/asset-workbench/entry", cancellationToken: ct).ConfigureAwait(false);
            entry = entryResp.Data;

            if (string.Equals(entry?.State, "ready", StringComparison.OrdinalIgnoreCase))
            {
                var bootResp = await _transport.SendJsonAsync<ApiDataEnvelope<AssetWorkbenchBootstrapDto>>(
                    HttpMethod.Get, "/v1/asset-workbench/bootstrap", "/v1/asset-workbench/bootstrap", cancellationToken: ct).ConfigureAwait(false);
                bootstrap = bootResp.Data;
            }
        }
        catch (YongboApiException ex) when (ex.IsForbidden || ex.StatusCode == HttpStatusCode.NotFound)
        {
            // 非工作台成员
        }

        return new SessionBootstrapSnapshot(user, oaActor, entry, bootstrap);
    }

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        try
        {
            await _transport.SendNoContentAsync(
                HttpMethod.Post, "/v1/auth/logout", "/v1/auth/logout", new { }, cancellationToken: ct).ConfigureAwait(false);
        }
        catch
        {
            // 退出时即便远端失败也必须清空本地凭证与 CookieContainer
        }
        finally
        {
            _transport.ClearSession();
        }
    }
}
