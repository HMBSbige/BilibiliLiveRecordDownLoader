using BilibiliLiveRecordDownLoader.Infrastructure.Bilibili;
using BiliDanmu = BilibiliLive.Danmu;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Infrastructure;

public sealed class BilibiliMappingTest
{
	private static readonly BiliDanmu.DanmuReceiveTime ReceivedAt = new(1234, new DateTimeOffset(2026, 11, 24, 0, 0, 0, TimeSpan.Zero));

	private static readonly BiliDanmu.DanmuSender Sender = new(42, "观众", BiliDanmu.GuardLevel.Captain, new BiliDanmu.DanmuMedal(21, "牌子", 0x1A544B, true));

	private static readonly DanmakuSender ExpectedSender = new(42, "观众", GuardLevel.Captain, new DanmakuMedal(21, "牌子", 0x1A544B, true));

	private static readonly DanmakuReceiveTime ExpectedReceivedAt = new(ReceivedAt.Timestamp, ReceivedAt.UtcTime);

	[Test]
	[Arguments(BiliDanmu.DanmuCoinType.Gold, 500L)]
	[Arguments(BiliDanmu.DanmuCoinType.Silver, 0L)]
	public async Task GiftsCarryOnlyThePaidPriceAsync(BiliDanmu.DanmuCoinType coinType, long paidPrice)
	{
		await Assert.That(Map(new BiliDanmu.DanmuMessage.Gift(Sender, "小花花", 5, 500, coinType))).IsEqualTo(new DanmakuMessage.Gift(ExpectedSender, "小花花", 5, paidPrice) { ReceivedAt = ExpectedReceivedAt });
	}

	// 原始消息每条都要写盘，映射不能复制包体
	[Test]
	public async Task RawMessagesShareTheBodyAsync()
	{
		ReadOnlyMemory<byte> json = """{"cmd":"DANMU_MSG"}"""u8.ToArray();

		// ReadOnlyMemory 按底层数组和区间比较，内容相同的副本不相等
		await Assert.That(Map(new BiliDanmu.DanmuMessage.Raw("DANMU_MSG", json))).IsEqualTo(new DanmakuMessage.Raw("DANMU_MSG", json) { ReceivedAt = ExpectedReceivedAt });
	}

	private static DanmakuMessage Map(BiliDanmu.DanmuMessage message)
	{
		return (message with { ReceivedAt = ReceivedAt }).ToDomain();
	}
}
