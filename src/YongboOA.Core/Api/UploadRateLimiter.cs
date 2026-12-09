using System.Diagnostics;
using System.Net;

namespace YongboOA.Core.Api;

/// <summary>
/// 资产工作台上传接口 429 指数退避与恢复期限速器（精确对齐前端 uploadRateLimit.ts）：
/// - 仅对 HTTP 429 重试（最多 3 次，指数退避 1s / 2s / 4s）；
/// - 命中 429 后进入 15s 恢复期，恢复期内相邻请求强制间隔 250ms，避免瞬间再次打满限流桶；
/// - 非 429 错误绝不盲目重试，防止 POST 产生重复提交。
/// </summary>
public sealed class UploadRateLimiter
{
    private readonly int _maxRetries;
    private readonly long _recoveryWindowMs;
    private readonly long _recoverySpacingMs;
    private readonly long _baseDelayMs;
    private readonly Func<long> _clockMs;
    private readonly object _sync = new();

    private long _blockedUntilMs;
    private long _paceUntilMs;
    private long _nextRequestAtMs;

    public UploadRateLimiter(
        int maxRetries = 3,
        long recoveryWindowMs = 15_000,
        long recoverySpacingMs = 250,
        long baseDelayMs = 1_000,
        Func<long>? clockMs = null)
    {
        _maxRetries = Math.Max(0, maxRetries);
        _recoveryWindowMs = Math.Max(0, recoveryWindowMs);
        _recoverySpacingMs = Math.Max(0, recoverySpacingMs);
        _baseDelayMs = Math.Max(10, baseDelayMs);
        _clockMs = clockMs ?? (() => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency);
    }

    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct = default)
    {
        for (var attempt = 0; ; attempt++)
        {
            await WaitForSlotAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            try
            {
                return await action(ct).ConfigureAwait(false);
            }
            catch (YongboApiException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var expDelay = _baseDelayMs * (1L << Math.Min(attempt, Math.Max(0, _maxRetries - 1)));
                var retryAfterMs = ex.Info.RetryAfter.HasValue
                    ? (long)Math.Clamp(ex.Info.RetryAfter.Value.TotalMilliseconds, _baseDelayMs, 30_000)
                    : expDelay;
                var delay = Math.Max(expDelay, retryAfterMs);

                lock (_sync)
                {
                    var now = _clockMs();
                    _blockedUntilMs = Math.Max(_blockedUntilMs, now + delay);
                    _paceUntilMs = _blockedUntilMs + _recoveryWindowMs;
                }

                if (attempt >= _maxRetries)
                    throw;
            }
        }
    }

    private async Task WaitForSlotAsync(CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            long waitMs;
            lock (_sync)
            {
                var now = _clockMs();
                var readyAt = Math.Max(_blockedUntilMs, _nextRequestAtMs);
                if (now >= readyAt)
                {
                    if (now < _paceUntilMs)
                        _nextRequestAtMs = now + _recoverySpacingMs;
                    return;
                }
                waitMs = readyAt - now;
            }

            if (waitMs > 0)
                await Task.Delay((int)Math.Min(waitMs, int.MaxValue), ct).ConfigureAwait(false);
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _blockedUntilMs = 0;
            _paceUntilMs = 0;
            _nextRequestAtMs = 0;
        }
    }
}
