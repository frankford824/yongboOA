using YongboOA.Core.Api;
using YongboOA.Core.Services;
using Xunit;

namespace YongboOA.Core.Tests;

public sealed class ImCacheTests
{
    [Fact]
    public void ReplyAndAttachmentSurviveRestartAndRetractionReplacesCachedContent()
    {
        using var dir = new TemporaryImDirectory();
        var path = Path.Combine(dir.Info.FullName, "account.sqlite");
        using (var cache = new ImCache(path))
            cache.Queue(18, "asset", "交稿", 4, new ImAttachment(72, "定稿.png"));
        using var restored = new ImCache(path);
        var pending = Assert.Single(restored.Pending());
        Assert.Equal(4, pending.ReplyTo);
        Assert.Equal(new ImAttachment(72, "定稿.png"), pending.Attachment);

        var delivered = new ImMessage(5, 2, "设计", "asset", "交稿", DateTimeOffset.UtcNow, 4, Asset: 72, AssetName: "定稿.png");
        restored.Apply(18, new([delivered], 1, 5, 5, false));
        Assert.Empty(restored.Pending());
        Assert.Equal(72, restored.Message(18, 5)?.Asset);
        Assert.Equal(4, restored.Message(18, 5)?.ReplyTo);

        var revoked = delivered with { Body = "", Asset = 0, AssetName = null, ReplyTo = 0, Revoked = true };
        restored.Apply(18, new([revoked], 1, 6, 6, false));
        restored.Apply(18, new([delivered], 1, 5, 5, false));
        Assert.Equal(6, restored.Cursor(18));
        Assert.True(restored.Message(18, 5)?.Revoked);
        Assert.Empty(restored.LocalSearch(18, "交稿"));
    }

    private sealed class TemporaryImDirectory : IDisposable
    {
        public DirectoryInfo Info { get; } = Directory.CreateTempSubdirectory("yongbo-im-message-");
        public void Dispose() => Info.Delete(true);
    }

    [Fact]
    public void OfflineQueueSurvivesRestartAndCompletesOnlyWhenMessageIsCached()
    {
        var dir = Directory.CreateTempSubdirectory("yongbo-im-test-");
        try
        {
            var path = Path.Combine(dir.FullName, "account.sqlite");
            using (var first = new ImCache(path))
            {
                first.Queue(8, "sent", "保留");
                first.Queue(8, "cancelled", "撤销");
                first.Drop("cancelled");
            }
            using (var next = new ImCache(path))
            {
                Assert.Equal("sent", Assert.Single(next.Pending()).Key);
                var record = new ImMessage(1, 2, "测试", "sent", "保留", DateTimeOffset.UtcNow);
                next.Apply(8, new([record], 1, 1, 1, false));
                next.Apply(8, new([record], 1, 1, 1, false));
                Assert.Empty(next.Pending());
                Assert.Equal(1, next.Cursor(8));
                Assert.Single(next.Messages(8));
                next.PurgeUnauthorized([]);
                Assert.Empty(next.Messages(8));
                Assert.Equal(0, next.Cursor(8));
            }
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void NarrowerAuthorizationRemovesPreviouslyVisibleHistory()
    {
        var dir = Directory.CreateTempSubdirectory("yongbo-im-scope-");
        try
        {
            using var cache = new ImCache(Path.Combine(dir.FullName, "account.sqlite"));
            var now = DateTimeOffset.UtcNow;
            cache.Apply(1, new([new(1, 1, "A", "a", "早期", now), new(2, 1, "A", "b", "可见", now)], 1, 2, 2, false));
            cache.PurgeUnauthorized([new(1, "team", "频道", 2, 2, false, false)]);
            Assert.Equal(2, Assert.Single(cache.Messages(1)).Seq);
            cache.PurgeUnauthorized([new(1, "team", "频道", 1, 2, false, false)]);
            Assert.Equal(0, cache.Cursor(1));
            Assert.Equal(2, Assert.Single(cache.Messages(1)).Seq);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void ConversationsSurviveOfflineRestartAndRevocationCleansAllTables()
    {
        var dir = Directory.CreateTempSubdirectory("yongbo-im-offline-conv-");
        try
        {
            var path = Path.Combine(dir.FullName, "account.sqlite");
            var team = new ImConversation(10, "department", "设计一部", 1, 5, false, true);
            var dm = new ImConversation(20, "direct", "张小美", 1, 2, true, false);
            using (var first = new ImCache(path))
            {
                first.PurgeUnauthorized([team, dm]);
                first.MarkRead(10, 4);
                first.Queue(10, "k-1", "断网草稿");
            }

            using (var reopened = new ImCache(path))
            {
                var convs = reopened.Conversations();
                Assert.Equal(2, convs.Count);
                Assert.Contains(convs, c => c.Id == 10 && c.CanInvite);
                Assert.Contains(convs, c => c.Id == 20 && c.ReadOnly);
                Assert.Equal(4, reopened.ReadSeq(10));
                Assert.Equal(1, reopened.PendingCounts()[10]);

                // 撤权后所有表（含 conversation 与 read_state）应立即清空
                reopened.PurgeUnauthorized([dm]);
                var remaining = Assert.Single(reopened.Conversations());
                Assert.Equal(20, remaining.Id);
                Assert.Equal(0, reopened.ReadSeq(10));
                Assert.Empty(reopened.Pending());
            }
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void TwoYearRetentionNormalizesUtcAndRetryPreservesClientMsgId()
    {
        var dir = Directory.CreateTempSubdirectory("yongbo-im-utc-retry-");
        try
        {
            using var cache = new ImCache(Path.Combine(dir.FullName, "account.sqlite"));
            var expired = new DateTimeOffset(DateTimeOffset.UtcNow.AddYears(-2).AddMinutes(-5).DateTime, TimeSpan.FromHours(8));
            var fresh = new DateTimeOffset(DateTimeOffset.UtcNow.AddMinutes(-2).DateTime, TimeSpan.FromHours(8));
            cache.Apply(3, new(
                [
                    new(1, 1, "张三", "old", "已超两年", expired),
                    new(2, 1, "张三", "new", "保留期内", fresh)
                ], 1, 2, 2, false));

            var visible = cache.Messages(3);
            Assert.Equal("new", Assert.Single(visible).Key);
            Assert.Equal("保留期内", Assert.Single(cache.LocalSearch(3, "保留")).Body);
            Assert.Equal(2, cache.LastMessages()[3].Seq);

            cache.Queue(3, "retry-key-1", "补发消息");
            cache.Fail("retry-key-1", "暂时无权限");
            Assert.Equal("暂时无权限", Assert.Single(cache.Pending()).Error);

            cache.Retry("retry-key-1");
            var pending = Assert.Single(cache.Pending());
            Assert.Equal("retry-key-1", pending.Key);
            Assert.Null(pending.Error);
        }
        finally { dir.Delete(true); }
    }
}
