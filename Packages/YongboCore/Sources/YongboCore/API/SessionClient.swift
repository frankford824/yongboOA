import Foundation

public struct SessionBootstrapSnapshot: Equatable, Sendable {
    public let user: WorkflowUserDTO
    public let oaActor: OaActorDTO?
    public let workbenchEntry: AssetWorkbenchEntryDTO?
    public let workbenchBootstrap: AssetWorkbenchBootstrapDTO?
    public let grants: AppGrantEvaluation

    public init(
        user: WorkflowUserDTO,
        oaActor: OaActorDTO? = nil,
        workbenchEntry: AssetWorkbenchEntryDTO? = nil,
        workbenchBootstrap: AssetWorkbenchBootstrapDTO? = nil
    ) {
        self.user = user
        self.oaActor = oaActor
        self.workbenchEntry = workbenchEntry
        self.workbenchBootstrap = workbenchBootstrap
        self.grants = AppGrantEvaluator.evaluate(
            actor: oaActor,
            access: user.frontendAccess,
            bootstrap: workbenchBootstrap
        )
    }
}

/// 会话、身份与工作台入口客户端（严格对齐统一 OA Cookie 与主站 Bearer 双模式契约）。
public struct SessionClient: Sendable {
    private let transport: YongboHTTPTransport

    public init(transport: YongboHTTPTransport) {
        self.transport = transport
    }

    public func login(username: String, password: String) async throws -> SessionBootstrapSnapshot {
        let trimmedUser = username.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmedUser.isEmpty, !password.isEmpty else {
            throw YongboAPIError(info: ApiErrorInfo(
                statusCode: 400,
                code: "INVALID_CREDENTIALS",
                message: "请输入账号和密码。",
                traceId: "",
                method: "POST",
                pathTemplate: "/v1/auth/login"
            ))
        }

        struct LoginBody: Encodable, Sendable {
            let username: String
            let password: String
        }

        let loginResp: ApiDataEnvelope<AuthResultDTO> = try await transport.sendJSON(
            method: "POST",
            pathAndQuery: "/v1/auth/login",
            pathTemplate: "/v1/auth/login",
            body: LoginBody(username: trimmedUser, password: password)
        )

        let mode = await transport.authMode
        if mode == .mainBearer {
            guard let token = loginResp.data?.session?.token,
                  !token.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                throw YongboAPIError(info: ApiErrorInfo(
                    statusCode: 401,
                    code: "MISSING_BEARER_TOKEN",
                    message: "主站登录成功但未返回 session.token；若访问的是 OA 域名，请切换为“统一 OA 工作台 (Cookie)”模式。",
                    traceId: "",
                    method: "POST",
                    pathTemplate: "/v1/auth/login"
                ))
            }
            await transport.setBearerToken(token)
        } else if mode == .unifiedOaCookie {
            await transport.markOaSessionEstablished(true)
        }

        let loginUser = loginResp.data?.user
        if loginUser?.mustChangePassword == true {
            let effectiveUsername = (loginUser?.username.isEmpty == false) ? loginUser!.username : trimmedUser
            throw MustChangePasswordError(
                username: effectiveUsername,
                displayName: loginUser?.effectiveName ?? effectiveUsername
            )
        }

        return try await hydrateIdentity(fallbackUser: loginUser)
    }

    /// 首次登录强制修改初始密码（成功后服务端将吊销旧会话，需以新密码重新登录）。
    public func changePassword(oldPassword: String, newPassword: String) async throws {
        guard !oldPassword.isEmpty, !newPassword.isEmpty else {
            throw YongboAPIError(info: ApiErrorInfo(
                statusCode: 400,
                code: "INVALID_PASSWORD",
                message: "请输入当前密码和新密码。",
                traceId: "",
                method: "PUT",
                pathTemplate: "/v1/auth/password"
            ))
        }

        struct ChangePasswordBody: Encodable, Sendable {
            let old_password: String
            let new_password: String
            let confirm: String
        }

        try await transport.sendNoContent(
            method: "PUT",
            pathAndQuery: "/v1/auth/password",
            pathTemplate: "/v1/auth/password",
            body: ChangePasswordBody(old_password: oldPassword, new_password: newPassword, confirm: newPassword)
        )
    }

    public func hydrateIdentity(fallbackUser: WorkflowUserDTO? = nil) async throws -> SessionBootstrapSnapshot {
        // /v1/auth/me 可能返回 { data: WorkflowUser } 或 { data: { user: WorkflowUser } }
        let rawMeData = try await transport.sendRawJSON(
            method: "GET",
            pathAndQuery: "/v1/auth/me",
            pathTemplate: "/v1/auth/me"
        )

        var resolvedUser: WorkflowUserDTO?
        if let rootObj = try? JSONSerialization.jsonObject(with: rawMeData) as? [String: Any],
           let dataObj = rootObj["data"] as? [String: Any] {
            let targetObj: [String: Any] = (dataObj["user"] as? [String: Any]) ?? dataObj
            if let userData = try? JSONSerialization.data(withJSONObject: targetObj) {
                resolvedUser = try? YongboJSON.decoder.decode(WorkflowUserDTO.self, from: userData)
            }
        }

        let finalUser = resolvedUser ?? fallbackUser
        guard let user = finalUser, (user.id > 0 || !user.username.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty) else {
            throw YongboAPIError(info: ApiErrorInfo(
                statusCode: 401,
                code: "EMPTY_IDENTITY",
                message: "服务端未确认本次登录身份。",
                traceId: "",
                method: "GET",
                pathTemplate: "/v1/auth/me"
            ))
        }

        var oaActor: OaActorDTO?
        if await transport.authMode == .unifiedOaCookie {
            do {
                let oaResp: ApiDataEnvelope<OaActorDTO> = try await transport.sendJSON(
                    method: "GET",
                    pathAndQuery: "/oa-api/me",
                    pathTemplate: "/oa-api/me"
                )
                oaActor = oaResp.data
            } catch let err as YongboAPIError where err.isForbidden || err.statusCode == 503 || err.isNotFound {
                // OA 扩展不可用时继续保留主站能力
            }
        }

        var entry: AssetWorkbenchEntryDTO?
        var bootstrap: AssetWorkbenchBootstrapDTO?
        do {
            let entryResp: ApiDataEnvelope<AssetWorkbenchEntryDTO> = try await transport.sendJSON(
                method: "GET",
                pathAndQuery: "/v1/asset-workbench/entry",
                pathTemplate: "/v1/asset-workbench/entry"
            )
            entry = entryResp.data
            if entry?.state.caseInsensitiveCompare("ready") == .orderedSame {
                let bootResp: ApiDataEnvelope<AssetWorkbenchBootstrapDTO> = try await transport.sendJSON(
                    method: "GET",
                    pathAndQuery: "/v1/asset-workbench/bootstrap",
                    pathTemplate: "/v1/asset-workbench/bootstrap"
                )
                bootstrap = bootResp.data
            }
        } catch let err as YongboAPIError where err.isForbidden || err.isNotFound {
            // 非工作台成员
        }

        return SessionBootstrapSnapshot(
            user: user,
            oaActor: oaActor,
            workbenchEntry: entry,
            workbenchBootstrap: bootstrap
        )
    }

    public func logout() async {
        struct EmptyBody: Encodable, Sendable {}
        do {
            try await transport.sendNoContent(
                method: "POST",
                pathAndQuery: "/v1/auth/logout",
                pathTemplate: "/v1/auth/logout",
                body: EmptyBody()
            )
        } catch {
            // 退出时即便远端失败也必须清空本地会话
        }
        await transport.clearSession()
    }
}
