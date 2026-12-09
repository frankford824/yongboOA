using YongboOA.Core.Services;
using Xunit;

namespace YongboOA.Core.Tests;

public sealed class StickerPackStoreTests
{
    [Fact]
    public void StickerPackLifecycleAndRecentEmojisPersistAcrossReopen()
    {
        var dir = Directory.CreateTempSubdirectory("yongbo-sticker-test-");
        try
        {
            var samplePng = Path.Combine(dir.FullName, "ok.png");
            File.WriteAllBytes(samplePng, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            var storeDir = Path.Combine(dir.FullName, "store");

            string packId;
            string stickerId;
            {
                var store = new StickerPackStore(storeDir);
                store.RecordEmoji("🔥");
                store.RecordEmoji("👍");
                store.RecordEmoji("🔥");
                Assert.Equal(["🔥", "👍"], store.RecentEmojis);

                var pack = store.CreatePack("设计常用");
                packId = pack.Id;
                store.RenamePack(packId, "出图常用");
                var imported = store.ImportStickers(packId, [samplePng]);
                var item = Assert.Single(imported);
                stickerId = item.Id;
                Assert.True(File.Exists(store.GetStickerFilePath(item)));
            }

            {
                var reopened = new StickerPackStore(storeDir);
                Assert.Equal(["🔥", "👍"], reopened.RecentEmojis);
                var pack = Assert.Single(reopened.Packs, p => p.Id == packId);
                Assert.Equal("出图常用", pack.Name);
                var item = Assert.Single(pack.Stickers);
                Assert.Equal(stickerId, item.Id);
                Assert.True(File.Exists(reopened.GetStickerFilePath(item)));

                reopened.RemoveSticker(packId, stickerId);
                Assert.False(File.Exists(reopened.GetStickerFilePath(item)));
                reopened.DeletePack(packId);
                Assert.DoesNotContain(reopened.Packs, p => p.Id == packId);
                Assert.NotEmpty(reopened.Packs);
            }
        }
        finally { dir.Delete(true); }
    }
}
