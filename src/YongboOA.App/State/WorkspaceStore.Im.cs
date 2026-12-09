using Microsoft.Data.Sqlite;
using YongboOA.Core;
using YongboOA.Core.Api;
using YongboOA.Core.Models;
using YongboOA.Core.Services;

namespace YongboOA.App.State;

public sealed partial class WorkspaceStore
{
    private CancellationTokenSource? imBackground;

    private void StartImBackground(SessionBootstrapSnapshot identity)
    {
        StopImBackground();
        if (Api.Transport.AuthMode != ApiAuthMode.UnifiedOaCookie || Api.Transport.BaseAddress.Host != "oa.yongbo.cloud")
            return;
        imBackground = new();
        _ = SyncImInBackgroundAsync(identity.User.Id, imBackground.Token);
    }

    private void StopImBackground()
    {
        var previous = Interlocked.Exchange(ref imBackground, null);
        if (previous == null) return;
        previous.Cancel();
        previous.Dispose();
    }

    private async Task SyncImInBackgroundAsync(long userId, CancellationToken ct)
    {
        var path = Path.Combine(AppPaths.DataDirectory, $"im-oa-{userId}.sqlite");
        var client = new ImClient(Api.Transport);
        var imTab = OaModuleCatalog.Get(OaModule.Im).Key;
        bool IsImOpen() => ActiveTabKey == imTab;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                if (!File.Exists(path) || IsImOpen()) continue;
                try
                {
                    var conversations = await client.List(ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    if (IsImOpen()) continue;

                    using var cache = new ImCache(path);
                    cache.PurgeUnauthorized(conversations);
                    var sent = new HashSet<long>();
                    foreach (var pending in cache.Pending().Where(item => item.Error == null))
                    {
                        if (IsImOpen()) break;
                        try
                        {
                            await client.Send(pending.Conversation, pending.Key, pending.Body, ct, pending.ReplyTo, pending.Attachment)
                                .ConfigureAwait(false);
                            sent.Add(pending.Conversation);
                        }
                        catch (YongboApiException error) when (error.IsForbidden || error.IsConflict || (int)error.StatusCode == 400)
                        {
                            ct.ThrowIfCancellationRequested();
                            if (!IsImOpen()) cache.Fail(pending.Key, error.UserFriendlyMessage);
                        }
                    }

                    var remainingPages = 12;
                    foreach (var conversation in conversations.OrderByDescending(item => sent.Contains(item.Id)))
                    {
                        if (remainingPages == 0 || IsImOpen()) break;
                        if (!sent.Contains(conversation.Id) && cache.Cursor(conversation.Id) >= conversation.Last)
                            continue;

                        while (remainingPages > 0 && !IsImOpen())
                        {
                            ImPage page;
                            try
                            {
                                page = await client.History(conversation.Id, cache.Cursor(conversation.Id), ct).ConfigureAwait(false);
                            }
                            catch (YongboApiException error) when (error.IsForbidden)
                            {
                                ct.ThrowIfCancellationRequested();
                                if (!IsImOpen()) cache.RemoveConversation(conversation.Id);
                                break;
                            }
                            ct.ThrowIfCancellationRequested();
                            if (IsImOpen()) break;
                            cache.Apply(conversation.Id, page);
                            remainingPages--;
                            if (!page.More) break;
                        }
                    }
                }
                catch (YongboApiException error) when (error.IsUnauthorized || error.IsForbidden)
                {
                    if (!ct.IsCancellationRequested && !IsImOpen())
                    {
                        using var cache = new ImCache(path);
                        cache.Clear();
                    }
                    return;
                }
                catch (Exception error) when (error is HttpRequestException or OperationCanceledException or SqliteException or YongboApiException)
                {
                    if (ct.IsCancellationRequested) return;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
}
