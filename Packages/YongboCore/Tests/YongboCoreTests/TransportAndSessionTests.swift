import Foundation
import Testing
@testable import YongboCore

private actor MockHTTPExecutor: HTTPExecutor {
    struct StubResponse: Sendable {
        let statusCode: Int
        let headers: [String: String]
        let body: Data
    }

    private var recorded: [URLRequest] = []
    private let handler: @Sendable (URLRequest) async throws -> StubResponse

    init(handler: @escaping @Sendable (URLRequest) async throws -> StubResponse) {
        self.handler = handler
    }

    func data(for request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        recorded.append(request)
        let stub = try await handler(request)
        let url = request.url ?? URL(string: "https://oa.yongbo.cloud")!
        let response = HTTPURLResponse(
            url: url,
            statusCode: stub.statusCode,
            httpVersion: "HTTP/1.1",
            headerFields: stub.headers
        )!
        return (stub.body, response)
    }

    func requests() -> [URLRequest] {
        recorded
    }
}

@Suite("YongboHTTPTransport 与 SessionClient")
struct TransportAndSessionTests {
    @Test("OA v2 StandardError 解析 code、message、trace_id、violations 与 detailsJSON")
    func parseV2ErrorWithDetails() {
        let body = """
        {
          "error": {
            "code": "MISSING_PROFILE",
            "message": "部分人员缺少计件结算档案",
            "trace_id": "tr-98765",
            "details": {
              "missing_count": 3,
              "first_user_id": "1024"
            },
            "violations": [
              { "field": "business_month", "code": "required", "message": "月份必填" }
            ]
          }
        }
        """
        let info = YongboAPIError.parseError(
            statusCode: 422,
            method: "POST",
            pathTemplate: "/v1/asset-workbench/settlement/batches",
            rawBody: body,
            headerTraceId: nil
        )
        #expect(info.code == "MISSING_PROFILE")
        #expect(info.traceId == "tr-98765")
        #expect(info.violations.count == 1)
        #expect(info.tryGetDetailInt64("missing_count") == 3)
        #expect(info.tryGetDetailInt64("first_user_id") == 1024)
    }

    @Test("拒绝 HTML 200 误解析为 JSON")
    func rejectHtml200Response() async {
        let mock = MockHTTPExecutor { _ in
            MockHTTPExecutor.StubResponse(
                statusCode: 200,
                headers: ["Content-Type": "text/html; charset=utf-8", "X-Trace-ID": "html-1"],
                body: Data("<html><body>Login</body></html>".utf8)
            )
        }
        let transport = YongboHTTPTransport(
            baseURL: "https://oa.yongbo.cloud",
            authMode: .unifiedOaCookie,
            executorFactory: { _, _, _ in mock }
        )

        do {
            let _: ApiDataEnvelope<WorkflowUserDTO> = try await transport.sendJSON(
                method: "GET",
                pathAndQuery: "/v1/auth/me",
                pathTemplate: "/v1/auth/me"
            )
            Issue.record("应当抛出 UNEXPECTED_MEDIA_TYPE")
        } catch let err as YongboAPIError {
            #expect(err.errorCode == "UNEXPECTED_MEDIA_TYPE")
            #expect(err.traceId == "html-1")
        } catch {
            Issue.record("非预期错误类型: \(error)")
        }
    }

    @Test("统一 OA Cookie 登录注入 Origin 与 X-OA-Error-Format 并完成身份水合")
    func unifiedOaLoginAndHydrate() async throws {
        let mock = MockHTTPExecutor { req in
            let path = req.url?.path ?? ""
            switch path {
            case "/v1/auth/login":
                let json = """
                {"data":{"user":{"id":101,"username":"frank","display_name":"Frank","must_change_password":false}}}
                """
                return .init(statusCode: 200, headers: ["Content-Type": "application/json"], body: Data(json.utf8))
            case "/v1/auth/me":
                let json = """
                {"data":{"user":{"id":101,"username":"frank","display_name":"Frank","roles":["operations"]}}}
                """
                return .init(statusCode: 200, headers: ["Content-Type": "application/json"], body: Data(json.utf8))
            case "/oa-api/me":
                let json = """
                {"data":{"id":101,"name":"Frank","department":"运营部","super_admin":false,"granted_apps":{"commerce_orders":"view","finance_approval":"submit"},"data_visibility":{"shop_scope_mode":"assigned","can_view_cost":true,"settlement_visible":true,"people_scope":"self"}}}
                """
                return .init(statusCode: 200, headers: ["Content-Type": "application/json"], body: Data(json.utf8))
            case "/v1/asset-workbench/entry":
                let json = """
                {"data":{"state":"ready"}}
                """
                return .init(statusCode: 200, headers: ["Content-Type": "application/json"], body: Data(json.utf8))
            case "/v1/asset-workbench/bootstrap":
                let json = """
                {"data":{"app":"asset-workbench","is_admin":false,"profile":{"id":1,"user_id":101,"real_name":"Frank","settlement_visible":true}}}
                """
                return .init(statusCode: 200, headers: ["Content-Type": "application/json"], body: Data(json.utf8))
            default:
                return .init(statusCode: 404, headers: ["Content-Type": "application/json"], body: Data("{}".utf8))
            }
        }

        let facade = YongboAPIFacade(
            baseURL: "https://oa.yongbo.cloud",
            authMode: .unifiedOaCookie,
            executorFactory: { _, _, _ in mock }
        )

        let snapshot = try await facade.session.login(username: "frank", password: "secret")
        #expect(snapshot.user.id == 101)
        #expect(snapshot.oaActor?.department == "运营部")
        #expect(snapshot.grants.canAccess(module: .orders) == true)
        #expect(snapshot.grants.canAccess(module: .approve) == true)
        #expect(snapshot.grants.canAccess(module: .people) == false)

        let reqs = await mock.requests()
        let loginReq = try #require(reqs.first)
        #expect(loginReq.value(forHTTPHeaderField: "Origin") == "https://oa.yongbo.cloud")
        #expect(loginReq.value(forHTTPHeaderField: "X-OA-Error-Format") == "v2")
    }

    @Test("首次登录返回 must_change_password 时抛出 MustChangePasswordError")
    func mustChangePasswordFlow() async {
        let mock = MockHTTPExecutor { _ in
            let json = """
            {"data":{"user":{"id":202,"username":"newbie","display_name":"新同事","must_change_password":true}}}
            """
            return .init(statusCode: 200, headers: ["Content-Type": "application/json"], body: Data(json.utf8))
        }
        let facade = YongboAPIFacade(
            baseURL: "https://oa.yongbo.cloud",
            authMode: .unifiedOaCookie,
            executorFactory: { _, _, _ in mock }
        )

        do {
            _ = try await facade.session.login(username: "newbie", password: "init-password")
            Issue.record("应当抛出 MustChangePasswordError")
        } catch let err as MustChangePasswordError {
            #expect(err.username == "newbie")
            #expect(err.displayName == "新同事")
        } catch {
            Issue.record("非预期错误: \(error)")
        }
    }

    @Test("AppGrantsClient 目录 404 时平滑回退到内置 8 应用 6 预设目录")
    func appGrantsCatalogFallbackOn404() async {
        let mock = MockHTTPExecutor { _ in
            .init(statusCode: 404, headers: ["Content-Type": "application/json"], body: Data("{\"error\":\"not found\"}".utf8))
        }
        let facade = YongboAPIFacade(
            baseURL: "https://oa.yongbo.cloud",
            authMode: .unifiedOaCookie,
            executorFactory: { _, _, _ in mock }
        )
        let catalog = await facade.appGrants.getCatalog()
        #expect(catalog.apps.count == 8)
        #expect(catalog.presets.count == 6)
    }

    @Test("统一 OA 登录响应的 Set-Cookie 持久化并在后续 /v1/auth/me 请求自动携带")
    func setCookiePersistedAcrossLoginAndMe() async throws {
        let mock = MockHTTPExecutor { req in
            let path = req.url?.path ?? ""
            if path == "/v1/auth/login" {
                return .init(
                    statusCode: 200,
                    headers: [
                        "Content-Type": "application/json",
                        "Set-Cookie": "oa_session=tok_998877; Path=/; HttpOnly; Secure"
                    ],
                    body: Data(#"{"data":{"user":{"id":101,"username":"frank","display_name":"Frank"}}}"#.utf8)
                )
            }
            if path == "/v1/auth/me" {
                let cookieHeader = req.value(forHTTPHeaderField: "Cookie") ?? ""
                guard cookieHeader.contains("oa_session=tok_998877") else {
                    return .init(statusCode: 401, headers: ["Content-Type": "application/json"], body: Data(#"{"code":"UNAUTHORIZED","message":"missing cookie"}"#.utf8))
                }
                return .init(statusCode: 200, headers: ["Content-Type": "application/json"], body: Data(#"{"data":{"id":101,"username":"frank","display_name":"Frank"}}"#.utf8))
            }
            return .init(statusCode: 404, headers: ["Content-Type": "application/json"], body: Data(#"{"error":"not found"}"#.utf8))
        }

        let facade = YongboAPIFacade(
            baseURL: "https://oa.yongbo.cloud",
            authMode: .unifiedOaCookie,
            executorFactory: { _, _, _ in mock }
        )

        let snap = try await facade.session.login(username: "frank", password: "secret")
        #expect(snap.user.id == 101)
        let stored = await facade.transport.cookieStorage.cookies(for: URL(string: "https://oa.yongbo.cloud")!) ?? []
        #expect(stored.contains { $0.name == "oa_session" && $0.value == "tok_998877" })
    }
}
