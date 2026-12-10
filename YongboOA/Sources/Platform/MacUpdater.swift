import AppKit
import Foundation
import Observation
import YongboCore

public enum MacUpdatePhase: Equatable, Sendable {
    case idle
    case checking
    case upToDate
    case available(UpdateManifest, forced: Bool, forceReason: String?)
    case downloading(progress: Double)
    case verifying
    case readyToRelaunch(stagedAppURL: URL)
    case failed(String)
}

public struct MacInstallEnvironment: Equatable, Sendable {
    public let bundleURL: URL
    public let isTranslocated: Bool
    public let isTargetWritable: Bool

    public var supportsInPlaceSwap: Bool {
        !isTranslocated && isTargetWritable && bundleURL.pathExtension == "app"
    }
}

/// macOS 加固版 OTA 热更新器：
/// - 原生 Ed25519 验签 + SHA-256 流式校验 + `codesign --verify --deep --strict`；
/// - 环境守护：自动检测 App Translocation（Downloads 只读随机路径）与 `/Applications` 权限；
/// - 优雅退出（NSApp.terminate）+ 独立辅助进程同卷原子替换 App Bundle + 清除 quarantine + 自动重启。
@MainActor
@Observable
public final class MacUpdater {
    public var phase: MacUpdatePhase = .idle
    public var isDialogPresented: Bool = false

    public var isForceUpdateActive: Bool {
        if case .available(_, let forced, _) = phase { return forced }
        return false
    }

    public init() {}

    public func inspectInstallEnvironment() -> MacInstallEnvironment {
        let bundleURL = Bundle.main.bundleURL
        let path = bundleURL.path
        let isTranslocated = path.contains("/AppTranslocation/")
        let parentDir = bundleURL.deletingLastPathComponent().path
        let isWritable = FileManager.default.isWritableFile(atPath: parentDir)
        return MacInstallEnvironment(
            bundleURL: bundleURL,
            isTranslocated: isTranslocated,
            isTargetWritable: isWritable
        )
    }

    public func checkForUpdates(manifestURLString: String? = nil, publicKeyBase64: String? = nil) async {
        phase = .checking
        guard let urlStr = manifestURLString,
              let manifestURL = URL(string: urlStr),
              let sigURL = URL(string: urlStr + ".sig"),
              let pubKey = publicKeyBase64, !pubKey.isEmpty else {
            phase = .upToDate
            return
        }

        do {
            async let manifestRes = URLSession.shared.data(from: manifestURL)
            async let sigRes = URLSession.shared.data(from: sigURL)
            let ((mData, _), (sData, _)) = try await (manifestRes, sigRes)
            let sigText = String(decoding: sData, as: UTF8.self)
            let manifest = try UpdateVerifier.verifyAndDecodeManifest(
                manifestData: mData,
                signatureBase64: sigText,
                publicKeyBase64: pubKey
            )

            switch UpdateVerifier.evaluate(manifest: manifest) {
            case .upToDate:
                phase = .upToDate
            case .optionalUpdate(let m):
                phase = .available(m, forced: false, forceReason: nil)
                isDialogPresented = true
            case .forcedUpdate(let m, let reason):
                phase = .available(m, forced: true, forceReason: reason)
                NSApp.activate(ignoringOtherApps: true)
                isDialogPresented = true
            }
        } catch {
            phase = .failed(error.localizedDescription)
        }
    }

    /// 供设置页实机演示/验收可选更新与强制更新遮罩体验。
    public func presentSimulatedUpdate(forced: Bool) {
        let sample = UpdateManifest(
            version: "1.0.4",
            build: 5,
            minimumSystem: "26.0",
            arch: "arm64",
            file: "YongboOA-1.0.4-mac-arm64.zip",
            size: 38_420_000,
            sha256: "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            notes: [
                "新增 macOS 原生 Ed25519 + SHA-256 + codesign 原子热更新引擎",
                "对账中心支持店铺链接 P&L 多 Sheet 零依赖 XLSX 导出",
                "优化 LocalMediaCache 内存 LRU 与 Finder 资产工作台滚动帧率"
            ],
            publishedAt: "2026-12-10",
            forceUpdate: forced,
            minSupportedBuild: forced ? 5 : 4,
            minSupportedVersion: forced ? "1.0.4" : "1.0.3",
            forceReason: forced ? "服务端已升级安全协议，请立即更新至 v1.0.4 (build 5) 后继续使用。" : nil
        )
        phase = .available(sample, forced: forced, forceReason: sample.forceReason)
        isDialogPresented = true
    }

    /// 校验新 `.app` 的代码签名完整性。
    public static func verifyCodeSignature(appBundleURL: URL) async -> Bool {
        await Task.detached(priority: .utility) {
            let proc = Process()
            proc.executableURL = URL(fileURLWithPath: "/usr/bin/codesign")
            proc.arguments = ["--verify", "--deep", "--strict", appBundleURL.path]
            do {
                try proc.run()
                proc.waitUntilExit()
                return proc.terminationStatus == 0
            } catch {
                return false
            }
        }.value
    }

    /// 拉起独立 detached 更新辅助脚本：等待主进程优雅退出 → 原子替换 App Bundle → 移除 quarantine → 重启。
    public func launchDetachedSwapAndTerminate(stagedAppURL: URL, appDelegate: YongboAppDelegate?) throws {
        let env = inspectInstallEnvironment()
        guard env.supportsInPlaceSwap else {
            NSWorkspace.shared.activateFileViewerSelecting([stagedAppURL])
            return
        }

        let pid = ProcessInfo.processInfo.processIdentifier
        let targetPath = env.bundleURL.path.replacingOccurrences(of: "'", with: "'\\''")
        let stagedPath = stagedAppURL.path.replacingOccurrences(of: "'", with: "'\\''")

        let script = """
        #!/bin/zsh
        set -e
        for i in {1..40}; do
          kill -0 \(pid) 2>/dev/null || break
          sleep 0.25
        done
        TARGET='\(targetPath)'
        STAGED='\(stagedPath)'
        BACKUP="${TARGET}.old.$$"
        mv "$TARGET" "$BACKUP"
        if mv "$STAGED" "$TARGET"; then
          rm -rf "$BACKUP"
          xattr -dr com.apple.quarantine "$TARGET" 2>/dev/null || true
          open -n "$TARGET"
        else
          mv "$BACKUP" "$TARGET"
          exit 1
        fi
        """

        let scriptURL = FileManager.default.temporaryDirectory
            .appendingPathComponent("yongbo-ota-swap-\(UUID().uuidString).sh")
        try Data(script.utf8).write(to: scriptURL, options: .atomic)
        try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: scriptURL.path)

        let proc = Process()
        proc.executableURL = URL(fileURLWithPath: "/bin/zsh")
        proc.arguments = [scriptURL.path]
        try proc.run()

        appDelegate?.isExplicitlyQuitting = true
        NSApp.terminate(nil)
    }
}
