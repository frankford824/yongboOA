using System.Net.WebSockets;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YongboOA.Core.Api;

public sealed record ImConversation(
    long Id,
    string Kind,
    string Name,
    [property: JsonPropertyName("first_seq")] long First,
    [property: JsonPropertyName("last_seq")] long Last,
    [property: JsonPropertyName("read_only")] bool ReadOnly,
    [property: JsonPropertyName("can_invite")] bool CanInvite,
    string? Role = null,
    [property: JsonPropertyName("peer_id")] long Peer = 0,
    [property: JsonPropertyName("read_seq")] long Read = 0,
    [property: JsonPropertyName("peer_read_seq")] long PeerRead = 0,
    bool Pinned = false,
    bool Muted = false,
    [property: JsonPropertyName("pinned_message_seq")] long PinSeq = 0);

public sealed record ImPerson(long Id, string Name, string Status);

public sealed record ImMessage(
    long Seq,
    [property: JsonPropertyName("sender_id")] long Sender,
    [property: JsonPropertyName("sender_name")] string Name,
    [property: JsonPropertyName("client_msg_id")] string Key,
    string Body,
    [property: JsonPropertyName("created_at")] DateTimeOffset Created,
    [property: JsonPropertyName("reply_to_seq")] long ReplyTo = 0,
    [property: JsonPropertyName("forwarded_from")] string? Forwarded = null,
    [property: JsonPropertyName("asset_id")] long Asset = 0,
    [property: JsonPropertyName("asset_name")] string? AssetName = null,
    [property: JsonPropertyName("edited_at")] DateTimeOffset? Edited = null,
    bool Revoked = false,
    [property: JsonPropertyName("chat_file_id")] long ChatFile = 0,
    [property: JsonPropertyName("card_kind")] string? CardKind = null,
    [property: JsonPropertyName("card_id")] string? CardId = null,
    [property: JsonPropertyName("card_title")] string? CardTitle = null);

public sealed record ImGroupMember(long Id, string Name, string Role);

public sealed record ImAttachment(long Id, string Name, bool ChatFile = false);

public sealed record ImPage(
    List<ImMessage> Messages,
    [property: JsonPropertyName("first_seq")] long First,
    [property: JsonPropertyName("last_seq")] long Last,
    [property: JsonPropertyName("next_seq")] long Next,
    [property: JsonPropertyName("has_more")] bool More);

public sealed record ImInvite(
    [property: JsonPropertyName("user_id")] long User,
    string Name,
    [property: JsonPropertyName("history_start_seq")] long First,
    [property: JsonPropertyName("expires_at")] DateTimeOffset Expires);

public sealed class ImClient(YongboHttpTransport transport)
{
    private const string Root = "/v1/im";

    private async Task<T> Call<T>(HttpMethod method, string path, CancellationToken ct, object? body = null)
    {
        if (transport.AuthMode != ApiAuthMode.UnifiedOaCookie
            || transport.BaseAddress.Host != "oa.yongbo.cloud"
            || transport.BaseAddress.Scheme != "https")
        {
            throw new InvalidOperationException("企业消息请使用 oa.yongbo.cloud 的统一 OA 登录。");
        }

        var response = await transport.SendJsonAsync<ApiDataEnvelope<T>>(
            method, Root + path, Root + path.Split('?')[0], body, cancellationToken: ct).ConfigureAwait(false);
        return response.Data ?? throw new InvalidDataException("消息服务未返回数据。");
    }

    public Task<List<ImConversation>> List(CancellationToken ct)
        => Call<List<ImConversation>>(HttpMethod.Get, "/conversations", ct);

    public Task<List<ImPerson>> People(string q, CancellationToken ct)
        => Call<List<ImPerson>>(HttpMethod.Get, "/people?q=" + Uri.EscapeDataString(q), ct);

    public Task<ImConversation> Direct(long id, CancellationToken ct)
        => Call<ImConversation>(HttpMethod.Post, "/direct", ct, new { peer_id = id });

    public Task<ImPage> History(long id, long after, CancellationToken ct, string q = "")
        => Call<ImPage>(
            HttpMethod.Get,
            $"/conversations/{id}/messages?after_seq={after}" + (string.IsNullOrEmpty(q) ? "" : "&q=" + Uri.EscapeDataString(q)),
            ct);

    public Task<ImMessage> Send(long id, string key, string body, CancellationToken ct, long replyTo = 0, ImAttachment? attachment = null)
        => Call<ImMessage>(HttpMethod.Post, $"/conversations/{id}/messages", ct,
            new { client_msg_id = key, body, reply_to_seq = replyTo,
                asset_id = attachment is { ChatFile: false } ? attachment.Id : 0,
                asset_name = attachment is { ChatFile: false } ? attachment.Name : null,
                chat_file_id = attachment is { ChatFile: true } ? attachment.Id : 0 });

    public Task<ImMessage> SendCard(long id, string key, string kind, string cardId, string title, CancellationToken ct)
        => Call<ImMessage>(HttpMethod.Post, $"/conversations/{id}/messages", ct,
            new { client_msg_id = key, card_kind = kind, card_id = cardId, card_title = title });

    public async Task<ImAttachment> Upload(long conversation, string filePath, CancellationToken ct)
    {
        await using var file = File.OpenRead(filePath);
        if (file.Length is <= 0 or > 300L * 1024 * 1024)
            throw new InvalidDataException("附件大小应在 1 字节至 300 MB 之间。");
        using var data = new StreamContent(file);
        data.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(Guid.NewGuid().ToString()), "client_upload_id");
        form.Add(data, "file", Path.GetFileName(filePath));
        var path = $"/v1/im/conversations/{conversation}/files";
        using var response = await transport.SendRawAsync(HttpMethod.Post, path, "/v1/im/conversations/{id}/files", form,
            cancellationToken: ct, timeout: TimeSpan.FromMinutes(8)).ConfigureAwait(false);
        var payload = await JsonSerializer.DeserializeAsync<ApiDataEnvelope<ImAttachment>>(
            await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), new JsonSerializerOptions(JsonSerializerDefaults.Web), ct).ConfigureAwait(false);
        return payload?.Data is { Id: > 0 } saved ? saved with { ChatFile = true } : throw new InvalidDataException("未获取到聊天附件编号。");
    }

    public async Task<string> AttachmentDownloadUrl(long conversation, ImMessage message, ResourceClient resources, CancellationToken ct)
    {
        if (message.ChatFile > 0) return $"/v1/im/conversations/{conversation}/messages/{message.Seq}/file";
        var info = await resources.GetTaskAssetDownloadAsync(message.Asset, ct).ConfigureAwait(false);
        return info?.DownloadUrl ?? throw new InvalidDataException("资产未返回授权下载地址。");
    }

    public async Task DownloadChatFile(long conversation, long seq, Stream destination, CancellationToken ct)
    {
        using var response = await transport.SendRawAsync(HttpMethod.Get, $"/v1/im/conversations/{conversation}/messages/{seq}/file",
            "/v1/im/conversations/{id}/messages/{seq}/file", cancellationToken: ct, timeout: TimeSpan.FromMinutes(8)).ConfigureAwait(false);
        await response.Content.CopyToAsync(destination, ct).ConfigureAwait(false);
    }

    public Task<ImConversation> CreateGroup(string key, string name, IEnumerable<long> members, CancellationToken ct)
        => Call<ImConversation>(HttpMethod.Post, "/groups", ct, new { client_group_id = key, name, member_ids = members });

    public Task<List<ImGroupMember>> GroupMembers(long id, CancellationToken ct)
        => Call<List<ImGroupMember>>(HttpMethod.Get, $"/conversations/{id}/group", ct);

    public Task<JsonElement> UpdateGroup(long id, string action, CancellationToken ct, long peer = 0, string? name = null)
        => Call<JsonElement>(HttpMethod.Post, $"/conversations/{id}/group", ct, new { action, peer_id = peer, name });

    public Task<JsonElement> UpdateState(long id, CancellationToken ct, long read = 0, bool? pinned = null, bool? muted = null)
        => Call<JsonElement>(HttpMethod.Put, $"/conversations/{id}/state", ct, new { read_seq = read, pinned, muted });

    public Task<ImMessage> Message(long id, long seq, CancellationToken ct)
        => Call<ImMessage>(HttpMethod.Get, $"/conversations/{id}/messages/{seq}", ct);

    public Task<List<ImMessage>> Assets(long id, long before, CancellationToken ct)
        => Call<List<ImMessage>>(HttpMethod.Get, $"/conversations/{id}/assets?before_seq={before}", ct);

    public Task<JsonElement> Edit(long id, long seq, string body, CancellationToken ct)
        => Call<JsonElement>(HttpMethod.Patch, $"/conversations/{id}/messages/{seq}", ct, new { body });

    public Task<JsonElement> RevokeMessage(long id, long seq, CancellationToken ct)
        => Call<JsonElement>(HttpMethod.Delete, $"/conversations/{id}/messages/{seq}", ct);

    public Task<JsonElement> PinMessage(long id, long seq, CancellationToken ct)
        => Call<JsonElement>(HttpMethod.Put, $"/conversations/{id}/pin", ct, new { seq });

    public Task<ImMessage> Forward(long destination, long source, long seq, string key, CancellationToken ct)
        => Call<ImMessage>(HttpMethod.Post, $"/conversations/{destination}/messages", ct,
            new { client_msg_id = key, forward_conversation_id = source, forward_seq = seq });

    public Task<List<ImInvite>> Invitations(long id, CancellationToken ct)
        => Call<List<ImInvite>>(HttpMethod.Get, $"/conversations/{id}/invitations", ct);

    public Task<JsonElement> Invite(long id, long user, long first, DateTimeOffset expiry, CancellationToken ct)
        => Call<JsonElement>(
            HttpMethod.Put,
            $"/conversations/{id}/invitations/{user}",
            ct,
            new { history_start_seq = first, expires_at = expiry });

    public Task<JsonElement> Revoke(long id, long user, CancellationToken ct)
        => Call<JsonElement>(HttpMethod.Delete, $"/conversations/{id}/invitations/{user}", ct);

    /// <summary>保留本地时区偏移并取当日 23:59:59，避免 DateTimeOffset.Date 丢失偏移导致截止时刻偏移 8 小时。</summary>
    public static DateTimeOffset EndOfDayLocal(DateTimeOffset date)
    {
        var local = date.ToLocalTime();
        return new DateTimeOffset(local.Year, local.Month, local.Day, 23, 59, 59, local.Offset);
    }

    private sealed record Realtime(string Token, string Path);

    public async Task ListenAsync(Action connected, Action changed, CancellationToken ct)
    {
        var link = await Call<Realtime>(HttpMethod.Get, "/realtime", ct).ConfigureAwait(false);
        if (link.Path != "/ws/im") throw new InvalidDataException("消息网关路径无效。");

        using var socket = new ClientWebSocket();
        using (var handshakeTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            handshakeTimeout.CancelAfter(TimeSpan.FromSeconds(15));
            await socket.ConnectAsync(new Uri($"wss://{transport.BaseAddress.Authority}{link.Path}"), handshakeTimeout.Token).ConfigureAwait(false);
            var connect = JsonSerializer.SerializeToUtf8Bytes(new { id = 1, connect = new { token = link.Token } });
            await socket.SendAsync(new ArraySegment<byte>(connect), WebSocketMessageType.Text, true, handshakeTimeout.Token).ConfigureAwait(false);
        }

        var bytes = new byte[4096];
        using var frame = new MemoryStream();
        var confirmed = false;
        while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            WebSocketReceiveResult result;
            using (var receiveTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                // 按单帧/心跳周期检测连接存活（Centrifugo 约每 25s 发一次 ping），健康长连接不会每 48s 自杀重连。
                receiveTimeout.CancelAfter(TimeSpan.FromSeconds(confirmed ? 60 : 15));
                result = await socket.ReceiveAsync(new ArraySegment<byte>(bytes), receiveTimeout.Token).ConfigureAwait(false);
            }

            if (result.MessageType == WebSocketMessageType.Close) return;
            frame.Write(bytes, 0, result.Count);
            if (frame.Length > 65536) throw new InvalidDataException("网关帧超出限制。");
            if (!result.EndOfMessage) continue;

            var payload = Encoding.UTF8.GetString(frame.GetBuffer(), 0, (int)frame.Length);
            frame.SetLength(0);
            foreach (var line in payload.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.TryGetProperty("error", out _)) return;
                if (!confirmed && root.TryGetProperty("id", out var id) && id.TryGetInt32(out var command)
                    && command == 1 && root.TryGetProperty("connect", out var response) && response.ValueKind == JsonValueKind.Object)
                {
                    confirmed = true;
                    connected();
                }
                else if (confirmed && root.TryGetProperty("push", out var push) && push.TryGetProperty("pub", out _))
                {
                    changed();
                }
                else if (!root.EnumerateObject().Any())
                {
                    using var pongTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    pongTimeout.CancelAfter(TimeSpan.FromSeconds(10));
                    await socket.SendAsync(new ArraySegment<byte>("{}"u8.ToArray()), WebSocketMessageType.Text, true, pongTimeout.Token).ConfigureAwait(false);
                }
            }
        }
    }
}
