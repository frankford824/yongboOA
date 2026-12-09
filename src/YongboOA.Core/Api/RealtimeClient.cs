using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace YongboOA.Core.Api;

/// <summary>
/// 实时失效提示客户端（GET /ws/v1）：
/// - 接收 task_pool_count_changed / my_task_updated / notification_arrived
/// - 断线后按手册约定降级为 15 秒轮询触发，并尝试重连
/// </summary>
public sealed class RealtimeClient : IDisposable
{
    private readonly YongboHttpTransport _transport;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;

    public bool IsConnected { get; private set; }
    public event Action<RealtimeEventFrame>? EventReceived;
    public event Action? FallbackPollDue;
    public event Action<bool>? ConnectionStateChanged;

    public RealtimeClient(YongboHttpTransport transport) => _transport = transport;

    public void Start()
    {
        Stop();
        if (_transport.AuthMode == ApiAuthMode.DemoOffline || !_transport.IsAuthenticated)
            return;

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _loopTask = Task.Run(() => RunLoopAsync(token), token);
    }

    public void Stop()
    {
        if (_cts != null)
        {
            try { _cts.Cancel(); } catch { }
            _cts.Dispose();
            _cts = null;
        }
        SetConnected(false);
    }

    private void SetConnected(bool value)
    {
        if (IsConnected == value) return;
        IsConnected = value;
        ConnectionStateChanged?.Invoke(value);
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var ws = new ClientWebSocket();
                var baseUri = _transport.BaseAddress;
                var wsScheme = baseUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws";
                var wsUri = new Uri($"{wsScheme}://{baseUri.Authority}/ws/v1");

                if (_transport.AuthMode == ApiAuthMode.UnifiedOaCookie)
                {
                    ws.Options.Cookies = _transport.CookieContainer;
                    ws.Options.SetRequestHeader("Origin", _transport.OriginHeaderValue);
                }
                else if (_transport.AuthMode == ApiAuthMode.MainBearer && !string.IsNullOrWhiteSpace(_transport.BearerToken))
                {
                    ws.Options.SetRequestHeader("Authorization", $"Bearer {_transport.BearerToken}");
                }

                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                connectCts.CancelAfter(TimeSpan.FromSeconds(10));
                await ws.ConnectAsync(wsUri, connectCts.Token).ConfigureAwait(false);
                SetConnected(true);

                var buffer = new byte[16384];
                using var msgStream = new MemoryStream();
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var res = await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
                    if (res.MessageType == WebSocketMessageType.Close)
                        break;

                    msgStream.Write(buffer, 0, res.Count);
                    if (!res.EndOfMessage) continue;

                    var text = Encoding.UTF8.GetString(msgStream.GetBuffer(), 0, (int)msgStream.Length);
                    msgStream.SetLength(0);

                    try
                    {
                        var frame = JsonSerializer.Deserialize<RealtimeEventFrame>(text, YongboHttpTransport.JsonOptions);
                        if (frame != null && !string.IsNullOrWhiteSpace(frame.Type))
                            EventReceived?.Invoke(frame);
                    }
                    catch
                    {
                        // Ignore malformed non-contract frames
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Fall back to 15s polling as specified in /ws/v1 contract
            }
            finally
            {
                SetConnected(false);
            }

            if (ct.IsCancellationRequested) break;
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
                if (!ct.IsCancellationRequested)
                    FallbackPollDue?.Invoke();
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public void Dispose() => Stop();
}
