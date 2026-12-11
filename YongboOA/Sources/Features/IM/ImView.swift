import SwiftUI
import YongboCore

/// 企业消息（OaModule.im）：会话列表 + 实时富消息流 + 本地 ImLocalCache 持久化 + 右侧快捷查单面板（ImQuickLookupPanel）。
public struct ImView: View {
    @Bindable var coordinator: AppCoordinator

    @State private var conversations: [ImConversationDTO] = []
    @State private var selectedConvId: String?
    @State private var messagesByConv: [String: [ImMessageDTO]] = [:]
    @State private var searchText: String = ""
    @State private var draftText: String = ""
    @State private var showQuickLookup: Bool = false
    @State private var showEmojiPopover: Bool = false
    @State private var previewRequest: NativeMediaPreviewRequest?

    private var settings: AppSettings { coordinator.settings }
    private var p: ThemePalette { settings.currentPalette }

    private let quickEmojis = ["👍", "👌", "✅", "🔥", "🎉", "🙏", "💡", "📦", "🎨", "🚀", "❤️", "😄"]

    private var filteredConversations: [ImConversationDTO] {
        let q = searchText.trimmingCharacters(in: .whitespacesAndNewlines)
        return conversations.filter { q.isEmpty || $0.title.localizedCaseInsensitiveContains(q) || $0.lastMessagePreview.localizedCaseInsensitiveContains(q) }
    }

    private var activeConversation: ImConversationDTO? {
        filteredConversations.first { $0.id == selectedConvId } ?? filteredConversations.first
    }

    private var activeMessages: [ImMessageDTO] {
        guard let id = activeConversation?.id else { return [] }
        return messagesByConv[id] ?? []
    }

    public var body: some View {
        HStack(spacing: 0) {
            conversationSidebar
                .frame(width: 268)
                .frame(maxHeight: .infinity)

            Rectangle().fill(p.lineColor).frame(width: 1)

            chatCenterPane
                .frame(maxWidth: .infinity, maxHeight: .infinity)

            if showQuickLookup {
                Rectangle().fill(p.lineColor).frame(width: 1)
                quickLookupPanel
                    .frame(width: 284)
                    .frame(maxHeight: .infinity)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(p.bgColor)
        .task(id: coordinator.isDemoMode) {
            await loadConversationsAndCache()
        }
        .task(id: "\(activeConversation?.id ?? "")-\(coordinator.isDemoMode)") {
            if let conv = activeConversation, !coordinator.isDemoMode, conv.backendId > 0 {
                await loadLiveMessages(for: conv)
            }
        }
        .sheet(item: $previewRequest) { req in
            NativeMediaPreviewSheet(request: req, settings: settings) { msg, sym in
                coordinator.showToast(msg, symbol: sym)
            }
        }
    }

    private var conversationSidebar: some View {
        VStack(spacing: 0) {
            HStack {
                Image(systemName: "magnifyingglass").foregroundStyle(p.mutedColor)
                TextField("搜索会话或聊天记录…", text: $searchText)
                    .textFieldStyle(.plain)
            }
            .padding(10)
            .background(p.feedColor)

            Divider().overlay(p.lineColor)

            ScrollView {
                LazyVStack(spacing: 4) {
                    ForEach(filteredConversations) { conv in
                        let selected = activeConversation?.id == conv.id
                        Button {
                            selectedConvId = conv.id
                            clearUnread(for: conv.id)
                        } label: {
                            HStack(spacing: 10) {
                                ZStack {
                                    RoundedRectangle(cornerRadius: 10)
                                        .fill(conv.isGroup ? p.accentSoftColor : p.feedColor)
                                        .frame(width: 38, height: 38)
                                    Image(systemName: conv.isGroup ? "person.3.fill" : "person.fill")
                                        .foregroundStyle(conv.isGroup ? p.accentColor : p.subColor)
                                }

                                VStack(alignment: .leading, spacing: 3) {
                                    HStack {
                                        Text(conv.title)
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13), weight: .semibold))
                                            .foregroundStyle(p.fgColor)
                                            .lineLimit(1)
                                        Spacer()
                                        Text(conv.lastMessageTime)
                                            .font(.caption2)
                                            .foregroundStyle(p.mutedColor)
                                    }
                                    HStack {
                                        Text(conv.lastMessagePreview)
                                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11.5)))
                                            .foregroundStyle(p.mutedColor)
                                            .lineLimit(1)
                                        Spacer()
                                        if conv.unreadCount > 0 {
                                            Text("\(conv.unreadCount)")
                                                .font(.system(size: 10, weight: .bold))
                                                .foregroundStyle(Color.white)
                                                .padding(.horizontal, 6)
                                                .padding(.vertical, 1)
                                                .background(p.accentColor, in: Capsule())
                                        }
                                    }
                                }
                            }
                            .padding(9)
                            .background(selected ? p.accentSoftColor : Color.clear, in: RoundedRectangle(cornerRadius: 10))
                        }
                        .buttonStyle(.plain)
                    }
                }
                .padding(8)
            }
        }
        .background(p.feedColor.opacity(0.5))
    }

    private var chatCenterPane: some View {
        VStack(spacing: 0) {
            HStack {
                if let conv = activeConversation {
                    VStack(alignment: .leading, spacing: 2) {
                        HStack(spacing: 6) {
                            Text(conv.title)
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(15), weight: .bold))
                                .foregroundStyle(p.fgColor)
                            if conv.isGroup {
                                YongboStatusPill("\(conv.memberCount) 人群聊", tone: .neutral, settings: settings)
                            }
                        }
                        Text("消息已自动同步并本地加密存档")
                            .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(11)))
                            .foregroundStyle(p.mutedColor)
                    }
                }
                Spacer()
                Button {
                    withAnimation(.snappy(duration: 0.2)) {
                        showQuickLookup.toggle()
                    }
                } label: {
                    Label(showQuickLookup ? "收起查数栏" : "快捷查单查数", systemImage: "sidebar.right")
                }
                .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 12)
            .background(p.cardColor)

            Divider().overlay(p.lineColor)

            ScrollView {
                LazyVStack(spacing: 12) {
                    ForEach(activeMessages) { msg in
                        messageBubble(msg)
                    }
                }
                .padding(18)
            }

            Divider().overlay(p.lineColor)

            VStack(spacing: 8) {
                HStack(spacing: 8) {
                    Button {
                        showEmojiPopover.toggle()
                    } label: {
                        Image(systemName: "face.smiling")
                    }
                    .buttonStyle(YongboButtonStyle(.secondary, settings: settings))
                    .popover(isPresented: $showEmojiPopover) {
                        LazyVGrid(columns: [GridItem(.adaptive(minimum: 34))], spacing: 8) {
                            ForEach(quickEmojis, id: \.self) { emoji in
                                Button(emoji) {
                                    draftText += emoji
                                    showEmojiPopover = false
                                }
                                .buttonStyle(.plain)
                                .font(.title3)
                            }
                        }
                        .padding(12)
                        .frame(width: 220)
                    }

                    Button {
                        coordinator.openModule(.tasks)
                        coordinator.showToast("已切换至设计任务，可将消息快速转为任务单", symbol: "checklist")
                    } label: {
                        Label("转任务单", systemImage: "checklist")
                    }
                    .buttonStyle(YongboButtonStyle(.secondary, settings: settings))

                    Spacer()
                }

                HStack(spacing: 10) {
                    TextField("输入消息，按回车发送…", text: $draftText)
                        .textFieldStyle(.roundedBorder)
                        .onSubmit { sendDraftMessage() }

                    Button {
                        sendDraftMessage()
                    } label: {
                        Label("发送", systemImage: "paperplane.fill")
                    }
                    .buttonStyle(YongboButtonStyle(.primary, settings: settings))
                    .disabled(draftText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
                }
            }
            .padding(12)
            .background(p.cardColor)
        }
    }

    private func messageBubble(_ msg: ImMessageDTO) -> some View {
        HStack(alignment: .top) {
            if msg.isSelf { Spacer(minLength: 60) }

            VStack(alignment: msg.isSelf ? .trailing : .leading, spacing: 4) {
                Text("\(msg.senderName) · \(msg.sentAtLabel)")
                    .font(.caption2)
                    .foregroundStyle(p.mutedColor)

                VStack(alignment: .leading, spacing: 6) {
                    Text(msg.text)
                        .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13)))
                        .foregroundStyle(msg.isSelf ? Color.white : p.fgColor)
                        .textSelection(.enabled)

                    if let file = msg.attachmentFileName {
                        Button {
                            openAttachment(msg: msg, fileName: file)
                        } label: {
                            Label(file, systemImage: "paperclip")
                                .font(.caption)
                                .foregroundStyle(msg.isSelf ? Color.white : p.fgColor)
                                .padding(.horizontal, 8)
                                .padding(.vertical, 4)
                                .background(
                                    msg.isSelf ? Color.white.opacity(0.18) : p.feedColor,
                                    in: RoundedRectangle(cornerRadius: 6)
                                )
                        }
                        .buttonStyle(.plain)
                    }
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 9)
                .background(msg.isSelf ? p.accentColor : p.cardColor, in: RoundedRectangle(cornerRadius: 12))
                .overlay(
                    RoundedRectangle(cornerRadius: 12)
                        .strokeBorder(msg.isSelf ? Color.clear : p.lineColor, lineWidth: 0.75)
                )
            }

            if !msg.isSelf { Spacer(minLength: 60) }
        }
    }

    private var quickLookupPanel: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Label("边聊边查 · 快捷协同", systemImage: "bolt.circle.fill")
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(13.5), weight: .bold))
                    .foregroundStyle(p.fgColor)

                VStack(alignment: .leading, spacing: 8) {
                    Text("常用直达")
                        .font(.caption.bold())
                        .foregroundStyle(p.mutedColor)

                    if coordinator.canAccess(module: .orders) {
                        quickJumpRow("查订单与履约", icon: "list.bullet.rectangle.portrait", module: .orders)
                    }
                    if coordinator.canAccess(module: .tasks) {
                        quickJumpRow("查设计任务", icon: "checklist", module: .tasks)
                    }
                    if coordinator.canAccess(module: .delivery) {
                        quickJumpRow("查定制交稿台", icon: "tray.and.arrow.up", module: .delivery)
                    }
                    if coordinator.canAccess(module: .settle) {
                        quickJumpRow("查计件结算", icon: "yensign.circle", module: .settle)
                    }
                }

                Divider().overlay(p.lineColor)

                VStack(alignment: .leading, spacing: 6) {
                    Text("关联进行中任务")
                        .font(.caption.bold())
                        .foregroundStyle(p.mutedColor)
                    ForEach(coordinator.homeTasks.prefix(3)) { task in
                        VStack(alignment: .leading, spacing: 2) {
                            Text(task.title)
                                .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12), weight: .medium))
                                .foregroundStyle(p.fgColor)
                                .lineLimit(1)
                            Text("\(task.id) · \(task.state) · \(task.assignee)")
                                .font(.caption2)
                                .foregroundStyle(p.mutedColor)
                        }
                        .padding(8)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(p.feedColor, in: RoundedRectangle(cornerRadius: 8))
                    }
                }
            }
            .padding(14)
        }
        .background(p.cardColor)
    }

    private func quickJumpRow(_ title: String, icon: String, module: OaModule) -> some View {
        Button {
            coordinator.openModule(module)
        } label: {
            HStack {
                Image(systemName: icon).foregroundStyle(p.accentColor)
                Text(title)
                    .font(MacFontCatalog.font(settings.font, size: settings.scaleUI(12.5)))
                    .foregroundStyle(p.fgColor)
                Spacer()
                Image(systemName: "arrow.up.right").font(.caption2).foregroundStyle(p.mutedColor)
            }
            .padding(9)
            .background(p.feedColor, in: RoundedRectangle(cornerRadius: 8))
        }
        .buttonStyle(.plain)
    }

    private func loadConversationsAndCache() async {
        if coordinator.isDemoMode {
            conversations = [
                ImConversationDTO(id: "g-design", title: "山野春季主视觉项目群", isGroup: true, memberCount: 6, unreadCount: 2, isPinned: true, lastMessagePreview: "林禾：v4 主图已上传，麻烦审一下出血区", lastMessageTime: "14:18"),
                ImConversationDTO(id: "g-ops", title: "电商运营与供应链协同", isGroup: true, memberCount: 11, unreadCount: 0, isPinned: true, lastMessagePreview: "陈安：300g 艺术棉纸库存告警已发起采购", lastMessageTime: "11:40"),
                ImConversationDTO(id: "d-zhouning", title: "周宁（财务结算）", isGroup: false, memberCount: 2, unreadCount: 1, lastMessagePreview: "12 月第 1 期计件批次已生成，请复核", lastMessageTime: "昨天")
            ]
            selectedConvId = conversations.first?.id

            var loadedMap: [String: [ImMessageDTO]] = [:]
            for conv in conversations {
                let cached = await ImLocalCache.shared.loadMessages(for: conv.id)
                if !cached.isEmpty { loadedMap[conv.id] = cached }
            }
            if loadedMap["g-design"] == nil {
                loadedMap["g-design"] = [
                    ImMessageDTO(conversationId: "g-design", senderName: "林禾", isSelf: false, text: "春季主视觉 v4 已经按 12mm 安全区重新排版了，附高清预览图。", attachmentFileName: "主视觉-v4.png", sentAtLabel: "14:15"),
                    ImMessageDTO(conversationId: "g-design", senderName: coordinator.currentUserDisplayName, isSelf: true, text: "收到，我点开原图预览确认一下，没问题就直接归档素材库。", sentAtLabel: "14:18")
                ]
            }
            if loadedMap["g-ops"] == nil {
                loadedMap["g-ops"] = [
                    ImMessageDTO(conversationId: "g-ops", senderName: "陈安", isSelf: false, text: "300g 艺术棉纸只剩 42 张，我已经在供应链 360° 核对完在途采购单 PO-20261209-014。", sentAtLabel: "11:40")
                ]
            }
            if loadedMap["d-zhouning"] == nil {
                loadedMap["d-zhouning"] = [
                    ImMessageDTO(conversationId: "d-zhouning", senderName: "周宁", isSelf: false, text: "12 月第 1 期计件批次 SET-202612-01 已生成，有 2 条员工自助补录待审核。", sentAtLabel: "昨天 17:50")
                ]
            }
            messagesByConv = loadedMap
            return
        }

        do {
            let liveList = try await coordinator.facade.im.listConversations()
            conversations = liveList
            if selectedConvId == nil || !liveList.contains(where: { $0.id == selectedConvId }) {
                selectedConvId = liveList.first?.id
            }
            if let active = activeConversation, active.backendId > 0 {
                await loadLiveMessages(for: active)
            }
        } catch {
            conversations = []
            messagesByConv = [:]
            coordinator.showToast("企业消息拉取失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
        }
    }

    private func loadLiveMessages(for conv: ImConversationDTO) async {
        let cached = await ImLocalCache.shared.loadMessages(for: conv.id)
        if !cached.isEmpty && messagesByConv[conv.id] == nil {
            messagesByConv[conv.id] = cached
        }
        do {
            let live = try await coordinator.facade.im.listMessages(
                conversationId: conv.backendId,
                afterSeq: 0,
                currentUserId: coordinator.session?.user.id
            )
            messagesByConv[conv.id] = live
            await ImLocalCache.shared.saveMessages(live, for: conv.id)
            if let last = live.last, let idx = conversations.firstIndex(where: { $0.id == conv.id }) {
                conversations[idx].lastMessagePreview = "\(last.senderName)：\(last.text)"
                conversations[idx].lastMessageTime = last.sentAtLabel
            }
        } catch {
            coordinator.showToast("聊天记录加载失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
        }
    }

    private func clearUnread(for convId: String) {
        if let idx = conversations.firstIndex(where: { $0.id == convId }) {
            conversations[idx].unreadCount = 0
        }
    }

    private func openAttachment(msg: ImMessageDTO, fileName: String) {
        if coordinator.isDemoMode {
            previewRequest = NativeMediaPreviewRequest(
                title: fileName, fileName: fileName, previewURL: nil, fileSize: 0,
                deliveryChannel: "演示模式", cacheKey: "demo-im-\(msg.id)"
            )
            return
        }
        guard let conv = activeConversation, conv.backendId > 0 else { return }
        Task {
            do {
                if msg.chatFileId > 0 {
                    let bin = try await coordinator.facade.im.downloadChatFile(conversationId: conv.backendId, seq: msg.seq)
                    let saved = try await LocalMediaCache.shared.putPreviewFile(key: "im-file-\(conv.backendId)-\(msg.seq)", fileName: bin.fileName ?? fileName, data: bin.data)
                    previewRequest = NativeMediaPreviewRequest(
                        title: bin.fileName ?? fileName,
                        fileName: bin.fileName ?? fileName,
                        previewURL: saved,
                        downloadURL: saved,
                        fileSize: Int64(bin.data.count),
                        deliveryChannel: "企业消息附件",
                        cacheKey: "im-file-\(conv.backendId)-\(msg.seq)"
                    )
                } else if msg.assetId > 0 {
                    let info = try? await coordinator.facade.tasksAndAssets.getSystemAssetPreview(assetId: msg.assetId)
                    let base = await coordinator.facade.transport.baseURL
                    let url = info?.previewUrl.flatMap { s in
                        (s.hasPrefix("http") ? URL(string: s) : URL(string: s, relativeTo: base)?.absoluteURL)
                    }
                    previewRequest = NativeMediaPreviewRequest(
                        title: fileName,
                        fileName: fileName,
                        previewURL: url,
                        downloadURL: url,
                        fileSize: info?.fileSize ?? 0,
                        deliveryChannel: "企业消息素材",
                        cacheKey: "im-asset-\(msg.assetId)"
                    )
                } else {
                    coordinator.showToast("该消息附件未提供下载地址", symbol: "info.circle")
                }
            } catch {
                coordinator.showToast("附件加载失败：\(error.localizedDescription)", symbol: "exclamationmark.triangle.fill")
            }
        }
    }

    private func sendDraftMessage() {
        let text = draftText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty, let conv = activeConversation else { return }
        draftText = ""

        if coordinator.isDemoMode {
            let msg = ImMessageDTO(
                conversationId: conv.id,
                senderName: coordinator.currentUserDisplayName,
                isSelf: true,
                text: text,
                sentAtLabel: "刚刚"
            )
            var list = messagesByConv[conv.id] ?? []
            list.append(msg)
            messagesByConv[conv.id] = list
            if let idx = conversations.firstIndex(where: { $0.id == conv.id }) {
                conversations[idx].lastMessagePreview = "我：\(text)"
                conversations[idx].lastMessageTime = "刚刚"
            }
            Task { await ImLocalCache.shared.saveMessages(list, for: conv.id) }
            return
        }

        Task {
            do {
                let sent = try await coordinator.facade.im.sendMessage(
                    conversationId: conv.backendId,
                    body: text,
                    currentUserId: coordinator.session?.user.id
                )
                if let sent {
                    var list = messagesByConv[conv.id] ?? []
                    list.append(sent)
                    messagesByConv[conv.id] = list
                    if let idx = conversations.firstIndex(where: { $0.id == conv.id }) {
                        conversations[idx].lastMessagePreview = "我：\(text)"
                        conversations[idx].lastMessageTime = sent.sentAtLabel
                    }
                    await ImLocalCache.shared.saveMessages(list, for: conv.id)
                }
            } catch {
                draftText = text
                coordinator.showToast("消息发送失败：\(error.localizedDescription)", symbol: "xmark.circle.fill")
            }
        }
    }
}
