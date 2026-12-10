import Foundation

public enum RealtimeSignal: Equatable, Sendable {
    case connectionStateChanged(Bool)
    case event(RealtimeEventFrame)
    case fallbackPollDue
}

/// 可测试的 WebSocket 抽象，生产环境由 URLSessionWebSocketTask 实现。
public protocol RealtimeSocket: Sendable {
    func receiveText() async throws -> String?
    func close() async
}

public protocol RealtimeSocketConnector: Sendable {
    func connect(request: URLRequest) async throws -> any RealtimeSocket
}

private final class URLSessionRealtimeSocket: RealtimeSocket, @unchecked Sendable {
    private let task: URLSessionWebSocketTask
    private let session: URLSession

    init(task: URLSessionWebSocketTask, session: URLSession) {
        self.task = task
        self.session = session
    }

    func receiveText() async throws -> String? {
        let msg = try await task.receive()
        switch msg {
        case .string(let text):
            return text
        case .data(let data):
            return String(data: data, encoding: .utf8)
        @unknown default:
            return nil
        }
    }

    func close() async {
        task.cancel(with: .normalClosure, reason: nil)
        session.invalidateAndCancel()
    }
}

private struct DefaultRealtimeSocketConnector: RealtimeSocketConnector {
    func connect(request: URLRequest) async throws -> any RealtimeSocket {
        let config = URLSessionConfiguration.ephemeral
        config.httpShouldSetCookies = false
        config.timeoutIntervalForRequest = 10
        let session = URLSession(configuration: config)
        let task = session.webSocketTask(with: request)
        task.resume()
        return URLSessionRealtimeSocket(task: task, session: session)
    }
}

/// 实时失效提示客户端（GET /ws/v1）：
/// - 接收 `task_pool_count_changed` / `my_task_updated` / `notification_arrived` / IM 事件；
/// - 断线后按服务端契约降级为 15 秒轮询触发，并自动尝试重连。
public actor RealtimeClient {
    private let transport: YongboHTTPTransport
    private let connector: any RealtimeSocketConnector
    private let fallbackIntervalNanoseconds: UInt64

    public private(set) var isConnected: Bool = false
    private var loopTask: Task<Void, Never>?
    private var continuations: [UUID: AsyncStream<RealtimeSignal>.Continuation] = [:]

    public init(
        transport: YongboHTTPTransport,
        connector: (any RealtimeSocketConnector)? = nil,
        fallbackIntervalSeconds: Double = 15.0
    ) {
        self.transport = transport
        self.connector = connector ?? DefaultRealtimeSocketConnector()
        self.fallbackIntervalNanoseconds = UInt64(max(0.05, fallbackIntervalSeconds) * 1_000_000_000)
    }

    /// 订阅实时信号流（连接态变化、服务端事件帧、断线降级轮询提示）。
    public func signals() -> AsyncStream<RealtimeSignal> {
        let id = UUID()
        return AsyncStream { continuation in
            continuations[id] = continuation
            continuation.onTermination = { [weak self] _ in
                Task { await self?.removeContinuation(id: id) }
            }
        }
    }

    public func start() async {
        stop()
        let mode = await transport.authMode
        let authed = await transport.isAuthenticated
        guard mode != .demoOffline, authed else { return }

        loopTask = Task { [weak self] in
            await self?.runLoop()
        }
    }

    public func stop() {
        loopTask?.cancel()
        loopTask = nil
        setConnected(false)
    }

    private func removeContinuation(id: UUID) {
        continuations.removeValue(forKey: id)
    }

    private func emit(_ signal: RealtimeSignal) {
        for continuation in continuations.values {
            continuation.yield(signal)
        }
    }

    private func setConnected(_ value: Bool) {
        guard isConnected != value else { return }
        isConnected = value
        emit(.connectionStateChanged(value))
    }

    private func buildWebSocketRequest() async -> URLRequest? {
        let baseURL = await transport.baseURL
        let mode = await transport.authMode
        guard var comps = URLComponents(url: baseURL, resolvingAgainstBaseURL: false) else {
            return nil
        }
        comps.scheme = (comps.scheme?.lowercased() == "https") ? "wss" : "ws"
        comps.path = "/ws/v1"
        comps.query = nil
        comps.fragment = nil
        guard let wsURL = comps.url else { return nil }

        var request = URLRequest(url: wsURL)
        request.timeoutInterval = 10

        if mode == .unifiedOaCookie {
            let origin = await transport.originHeaderValue
            request.setValue(origin, forHTTPHeaderField: "Origin")
            let storage = await transport.cookieStorage
            if let cookies = storage.cookies(for: baseURL), !cookies.isEmpty {
                let headerFields = HTTPCookie.requestHeaderFields(with: cookies)
                for (k, v) in headerFields {
                    request.setValue(v, forHTTPHeaderField: k)
                }
            }
        } else if mode == .mainBearer {
            if let token = await transport.bearerToken, !token.isEmpty {
                request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
            }
        }
        return request
    }

    private func runLoop() async {
        while !Task.isCancelled {
            var socket: (any RealtimeSocket)?
            do {
                guard let request = await buildWebSocketRequest() else { break }
                let connected = try await connector.connect(request: request)
                socket = connected
                setConnected(true)

                while !Task.isCancelled {
                    guard let text = try await connected.receiveText() else { break }
                    if let data = text.data(using: .utf8),
                       let frame = try? YongboJSON.decoder.decode(RealtimeEventFrame.self, from: data),
                       !frame.type.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                        emit(.event(frame))
                    }
                }
            } catch is CancellationError {
                if let socket { await socket.close() }
                setConnected(false)
                break
            } catch {
                // 断线降级为 15 秒轮询
            }

            if let socket {
                await socket.close()
            }
            setConnected(false)

            if Task.isCancelled { break }
            do {
                try await Task.sleep(nanoseconds: fallbackIntervalNanoseconds)
                if !Task.isCancelled {
                    emit(.fallbackPollDue)
                }
            } catch {
                break
            }
        }
    }
}
