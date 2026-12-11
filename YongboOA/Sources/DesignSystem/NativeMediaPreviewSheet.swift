import AppKit
import AVKit
import ImageIO
import PDFKit
import QuickLookUI
import SwiftUI
import YongboCore

/// 基于 ImageIO 的安全降采样解码器：防止 15MB+ 设计原图解码为近百 MB 未压缩 RGBA 位图撑爆堆内存。
public enum ImageDownsampler {
    public static func decodeImage(from url: URL, maxPixelSize: Int = 2400) -> NSImage? {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil) else {
            return NSImage(contentsOf: url)
        }
        return makeThumbnail(from: source, maxPixelSize: maxPixelSize) ?? NSImage(contentsOf: url)
    }

    public static func decodeImage(from data: Data, maxPixelSize: Int = 2400) -> NSImage? {
        guard let source = CGImageSourceCreateWithData(data as CFData, nil) else {
            return NSImage(data: data)
        }
        return makeThumbnail(from: source, maxPixelSize: maxPixelSize) ?? NSImage(data: data)
    }

    private static func makeThumbnail(from source: CGImageSource, maxPixelSize: Int) -> NSImage? {
        let options: [CFString: Any] = [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceShouldCacheImmediately: true,
            kCGImageSourceThumbnailMaxPixelSize: maxPixelSize
        ]
        guard let cgImage = CGImageSourceCreateThumbnailAtIndex(source, 0, options as CFDictionary) else {
            return nil
        }
        return NSImage(cgImage: cgImage, size: NSSize(width: cgImage.width, height: cgImage.height))
    }
}

public struct NativeMediaPreviewRequest: Identifiable, Equatable, Sendable {
    public let id = UUID()
    public let title: String
    public let fileName: String
    public let localURL: URL?
    public let previewURL: URL?
    public let downloadURL: URL?
    public let fileSize: Int64
    public let deliveryChannel: String
    public let cacheKey: String

    public init(
        title: String,
        fileName: String,
        localURL: URL? = nil,
        previewURL: URL? = nil,
        downloadURL: URL? = nil,
        fileSize: Int64 = 0,
        deliveryChannel: String = "云端",
        cacheKey: String = ""
    ) {
        self.title = title
        self.fileName = fileName
        self.localURL = localURL
        self.previewURL = previewURL
        self.downloadURL = downloadURL
        self.fileSize = fileSize
        self.deliveryChannel = deliveryChannel
        self.cacheKey = cacheKey.isEmpty ? fileName : cacheKey
    }

    public enum MediaKind: String, Sendable {
        case image
        case video
        case audio
        case pdf
        case designWithPreview
        case downloadOnly
    }

    public var mediaKind: MediaKind {
        let ext = (fileName as NSString).pathExtension.lowercased()
        if ["png", "jpg", "jpeg", "webp", "gif", "bmp", "heic", "tif", "tiff"].contains(ext) {
            return .image
        }
        if ["mp4", "mov", "m4v", "webm"].contains(ext) {
            return .video
        }
        if ["mp3", "m4a", "wav", "aac", "flac"].contains(ext) {
            return .audio
        }
        if ext == "pdf" {
            return .pdf
        }
        if ["psd", "psb", "ai", "eps", "cdr", "sketch", "fig"].contains(ext) {
            return previewURL != nil ? .designWithPreview : .downloadOnly
        }
        return .downloadOnly
    }
}

/// macOS 原生多媒体预览器（对齐 48a1aa5 + 发挥 macOS 原生框架）：
/// - 图片/PSD 预览图：优先命中 LocalMediaCache 零流量秒开，无级缩放 + 1:1 / 适应窗口；
/// - 音视频：AVKit（Apple Silicon 硬件解码）；
/// - PDF：PDFKit（原生矢量渲染、缩放、翻页与文本选取）；
/// - 源文件：一键系统 QuickLook 预览 + NSWorkspace 调用本机 Photoshop/Illustrator 打开。
public struct NativeMediaPreviewSheet: View {
    let request: NativeMediaPreviewRequest
    let settings: AppSettings
    let onToast: (String, String) -> Void
    @Environment(\.dismiss) private var dismiss

    @State private var resolvedLocalFile: URL?
    @State private var loadedImage: NSImage?
    @State private var isLoading = false
    @State private var zoomScale: CGFloat = 1.0
    @State private var cacheHitFromDisk = false

    private var p: ThemePalette { settings.currentPalette }

    public var body: some View {
        VStack(spacing: 0) {
            topBar
            Divider().overlay(p.lineColor)

            ZStack {
                p.artboardBgColor

                if isLoading {
                    ProgressView("正在加载高清预览（二级缓存加速）…")
                } else {
                    previewCanvas
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)

            Divider().overlay(p.lineColor)
            bottomStatusBar
        }
        .frame(minWidth: 820, idealWidth: 960, minHeight: 580, idealHeight: 680)
        .task(id: request.id) {
            await loadMedia()
        }
    }

    private var topBar: some View {
        HStack(spacing: 10) {
            VStack(alignment: .leading, spacing: 2) {
                HStack(spacing: 8) {
                    Text(request.title)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(15), weight: .bold))
                        .foregroundStyle(p.fgColor)
                        .lineLimit(1)
                    YongboStatusPill(request.deliveryChannel, tone: request.deliveryChannel.contains("内网") ? .good : .accent, settings: settings)
                    if cacheHitFromDisk {
                        YongboStatusPill("本地缓存命中 · 0 流量", tone: .good, settings: settings, icon: "bolt.fill")
                    }
                }
                Text("\(request.fileName) · \(ApiValueHelpers.formatBytes(request.fileSize))")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                    .foregroundStyle(p.mutedColor)
            }

            Spacer()

            if request.mediaKind == .image || request.mediaKind == .designWithPreview {
                HStack(spacing: 6) {
                    Button { zoomScale = max(0.25, zoomScale - 0.25) } label: { Image(systemName: "minus.magnifyingglass") }
                        .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                    Text("\(Int(zoomScale * 100))%")
                        .font(.system(size: 11.5, weight: .semibold, design: .monospaced))
                        .frame(width: 46)
                    Button { zoomScale = min(5.0, zoomScale + 0.25) } label: { Image(systemName: "plus.magnifyingglass") }
                        .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                    Button("1:1") { zoomScale = 1.0 }.buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                }
            }

            if let local = resolvedLocalFile {
                Button {
                    QuickLookHelper.shared.preview(url: local)
                } label: {
                    Label("QuickLook", systemImage: "eye")
                }
                .buttonStyle(YongboButtonStyle(.secondary, settings: settings))

                Button {
                    NSWorkspace.shared.open(local)
                    onToast("已调用本机默认应用打开 \(request.fileName)", "arrow.up.forward.app")
                } label: {
                    Label("本机软件打开", systemImage: "arrow.up.forward.app")
                }
                .buttonStyle(YongboButtonStyle(.primary, settings: settings))
            }

            Button("关闭") { dismiss() }
                .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
        }
        .padding(.horizontal, 18)
        .padding(.vertical, 12)
        .background(p.cardColor)
    }

    @ViewBuilder
    private var previewCanvas: some View {
        switch request.mediaKind {
        case .image, .designWithPreview:
            if let image = loadedImage {
                ScrollView([.horizontal, .vertical]) {
                    Image(nsImage: image)
                        .resizable()
                        .aspectRatio(contentMode: .fit)
                        .scaleEffect(zoomScale)
                        .frame(
                            minWidth: 680 * zoomScale,
                            minHeight: 440 * zoomScale
                        )
                        .padding(24)
                }
                .gesture(
                    MagnificationGesture()
                        .onChanged { val in
                            zoomScale = min(max(val, 0.25), 5.0)
                        }
                )
            } else {
                designFilePlaceholder
            }

        case .video, .audio:
            if let mediaURL = resolvedLocalFile ?? request.previewURL ?? request.downloadURL {
                VideoPlayer(player: AVPlayer(url: mediaURL))
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                designFilePlaceholder
            }

        case .pdf:
            if let pdfURL = resolvedLocalFile ?? request.previewURL ?? request.downloadURL {
                PDFKitContainerView(url: pdfURL)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                designFilePlaceholder
            }

        case .downloadOnly:
            designFilePlaceholder
        }
    }

    private var designFilePlaceholder: some View {
        VStack(spacing: 16) {
            Image(systemName: iconForFile(request.fileName))
                .font(.system(size: 56))
                .foregroundStyle(p.accentColor)
                .symbolRenderingMode(.hierarchical)

            Text(request.fileName)
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(17), weight: .bold))
                .foregroundStyle(p.fgColor)

            Text("该设计源文件支持通过 macOS QuickLook 快速查看，或一键调用本机 Photoshop / Illustrator / 默认软件直接编辑。")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                .foregroundStyle(p.subColor)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 420)

            HStack(spacing: 12) {
                if let local = resolvedLocalFile {
                    Button {
                        QuickLookHelper.shared.preview(url: local)
                    } label: {
                        Label("空格 QuickLook 预览", systemImage: "eye.fill")
                    }
                    .buttonStyle(YongboButtonStyle(.secondary, settings: settings))

                    Button {
                        NSWorkspace.shared.open(local)
                        onToast("已调用本机软件打开 \(request.fileName)", "arrow.up.forward.app")
                    } label: {
                        Label("用本机软件打开", systemImage: "arrow.up.forward.app.fill")
                    }
                    .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                } else {
                    Button {
                        if let remote = request.downloadURL ?? request.previewURL {
                            NSWorkspace.shared.open(remote)
                        } else {
                            onToast("演示文件已就绪，接入真实下载链接后可直接唤起本机软件", "info.circle")
                        }
                    } label: {
                        Label("下载并用本机软件打开", systemImage: "arrow.down.circle.fill")
                    }
                    .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                }
            }
        }
        .padding(36)
        .yongboSurface(settings: settings, cornerRadius: 18)
    }

    private var bottomStatusBar: some View {
        HStack {
            Text("缓存键：\(request.cacheKey)")
                .font(.system(size: 11, design: .monospaced))
                .foregroundStyle(p.mutedColor)
            Spacer()
            Text("快捷键：双指捏合缩放 · Esc 关闭")
                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                .foregroundStyle(p.mutedColor)
        }
        .padding(.horizontal, 18)
        .padding(.vertical, 8)
        .background(p.cardColor)
    }

    private func loadMedia() async {
        isLoading = true
        defer { isLoading = false }

        if let local = request.localURL, FileManager.default.fileExists(atPath: local.path) {
            resolvedLocalFile = local
            if request.mediaKind == .image || request.mediaKind == .designWithPreview {
                loadedImage = await Task.detached(priority: .userInitiated) {
                    ImageDownsampler.decodeImage(from: local, maxPixelSize: 2400)
                }.value
            }
            return
        }

        // 先查 LocalMediaCache 持久化预览（零网络流量）
        if let cachedURL = await LocalMediaCache.shared.previewFileURL(forKey: request.cacheKey) {
            resolvedLocalFile = cachedURL
            cacheHitFromDisk = true
            if request.mediaKind == .image || request.mediaKind == .designWithPreview {
                loadedImage = await Task.detached(priority: .userInitiated) {
                    ImageDownsampler.decodeImage(from: cachedURL, maxPixelSize: 2400)
                }.value
            }
            return
        }

        // 下载远端预览并写入 LocalMediaCache
        if let remoteURL = request.previewURL ?? request.downloadURL {
            do {
                let (data, _) = try await URLSession.shared.data(from: remoteURL)
                let saved = try await LocalMediaCache.shared.putPreviewFile(
                    key: request.cacheKey,
                    fileName: request.fileName,
                    data: data
                )
                resolvedLocalFile = saved
                if request.mediaKind == .image || request.mediaKind == .designWithPreview {
                    loadedImage = await Task.detached(priority: .userInitiated) {
                        ImageDownsampler.decodeImage(from: data, maxPixelSize: 2400)
                    }.value
                }
                return
            } catch {
                // 回退占位图
            }
        }

        // 离线演示模式：生成一张高分辨率矢量演示画稿方便实机体验无级缩放
        if request.mediaKind == .image || request.mediaKind == .designWithPreview {
            loadedImage = Self.makeDemoArtworkImage(title: request.title, fileName: request.fileName)
        }
    }

    private func iconForFile(_ name: String) -> String {
        let ext = (name as NSString).pathExtension.lowercased()
        switch ext {
        case "pdf": return "doc.richtext.fill"
        case "mp4", "mov": return "film.fill"
        case "mp3", "wav": return "waveform"
        case "psd", "ai": return "paintbrush.pointed.fill"
        default: return "doc.fill"
        }
    }

    private static func makeDemoArtworkImage(title: String, fileName: String) -> NSImage {
        let size = NSSize(width: 960, height: 640)
        let image = NSImage(size: size)
        image.lockFocus()
        let rect = NSRect(origin: .zero, size: size)
        let grad = NSGradient(
            starting: NSColor(calibratedRed: 0.96, green: 0.93, blue: 0.89, alpha: 1.0),
            ending: NSColor(calibratedRed: 0.88, green: 0.82, blue: 0.75, alpha: 1.0)
        )
        grad?.draw(in: rect, angle: -35)

        NSColor(calibratedRed: 0.76, green: 0.24, blue: 0.19, alpha: 0.92).setFill()
        NSBezierPath(ovalIn: NSRect(x: 340, y: 240, width: 280, height: 280)).fill()

        let titleAttrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: 38, weight: .bold),
            .foregroundColor: NSColor(calibratedRed: 0.14, green: 0.12, blue: 0.11, alpha: 1.0)
        ]
        (title as NSString).draw(at: NSPoint(x: 64, y: 128), withAttributes: titleAttrs)

        let subAttrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.monospacedSystemFont(ofSize: 18, weight: .medium),
            .foregroundColor: NSColor(calibratedRed: 0.35, green: 0.31, blue: 0.28, alpha: 1.0)
        ]
        ("\(fileName) · 永箔高清预览画板（支持双指缩放与 1:1 审稿）" as NSString).draw(at: NSPoint(x: 64, y: 84), withAttributes: subAttrs)
        image.unlockFocus()
        return image
    }
}

private struct PDFKitContainerView: NSViewRepresentable {
    let url: URL

    func makeNSView(context: Context) -> PDFView {
        let view = PDFView()
        view.autoScales = true
        view.displayMode = .singlePageContinuous
        view.displaysPageBreaks = true
        view.document = PDFDocument(url: url)
        return view
    }

    func updateNSView(_ nsView: PDFView, context: Context) {
        if nsView.document?.documentURL != url {
            nsView.document = PDFDocument(url: url)
        }
    }
}

@MainActor
private final class QuickLookHelper: NSObject, @MainActor QLPreviewPanelDataSource {
    static let shared = QuickLookHelper()
    private var currentURL: URL?

    func preview(url: URL) {
        currentURL = url
        guard let panel = QLPreviewPanel.shared() else { return }
        panel.dataSource = self
        panel.reloadData()
        panel.makeKeyAndOrderFront(nil)
    }

    func numberOfPreviewItems(in panel: QLPreviewPanel!) -> Int {
        currentURL == nil ? 0 : 1
    }

    func previewPanel(_ panel: QLPreviewPanel!, previewItemAt index: Int) -> (any QLPreviewItem)! {
        currentURL as NSURL?
    }
}
