namespace BilibiliLiveRecordDownLoader.Application.Tests.Domain;

public sealed class DanmakuRecordPolicyTest
{
	private static readonly TimeSpan Time = TimeSpan.FromSeconds(12.5);
	private static readonly DanmakuSender Sender = new(42, "观众", GuardLevel.Captain, new DanmakuMedal(21, "粉丝团", 0x1A2B3C, true));
	private static readonly DanmakuProfile Everything = new(true, true, DanmakuGiftMode.All, true, TimeSpan.Zero, false, false, false, false);
	private static readonly DanmakuProfile Nothing = new(true, false, DanmakuGiftMode.None, false, TimeSpan.Zero, false, false, false, false);

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task CommentsAreAlwaysRecordedWithTheGivenTimeAsync(bool isStorm)
	{
		DateTimeOffset sentAt = new(2024, 5, 6, 7, 8, 9, TimeSpan.FromHours(8));
		DanmakuMessage.Comment comment = new(Sender, "你好", 4, 25, 0xFFEE00, sentAt, "abcdef01", isStorm);

		DanmakuRecord? record = DanmakuRecordPolicy.ToRecord(comment, Time, Nothing);

		await Assert.That(record).IsEqualTo(new DanmakuRecord.Comment(Time, 4, 25, 0xFFEE00, sentAt, 42, "观众", "你好", 0, "abcdef01") { IsStorm = isStorm });
	}

	[Test]
	public async Task SuperChatsFollowTheProfileAsync()
	{
		DanmakuMessage.SuperChat superChat = new(7, Sender, "留言", 30000, TimeSpan.FromSeconds(60));

		using (Assert.Multiple())
		{
			await Assert.That(DanmakuRecordPolicy.ToRecord(superChat, Time, Everything)).IsEqualTo(new DanmakuRecord.SuperChat(Time, 42, "观众", 30000, TimeSpan.FromSeconds(60), "留言") { Id = 7 });
			await Assert.That(DanmakuRecordPolicy.ToRecord(superChat, Time, Everything with { RecordSuperChats = false })).IsNull();
		}
	}

	[Test]
	public async Task SuperChatDeletionsFollowTheSuperChatSettingAsync()
	{
		DanmakuMessage.SuperChatDeleted deleted = new([7, 8]);

		using (Assert.Multiple())
		{
			await Assert.That(DanmakuRecordPolicy.ToRecord(deleted, Time, Everything)).IsEqualTo(new DanmakuRecord.SuperChatDeletion(Time, [7, 8]));
			await Assert.That(DanmakuRecordPolicy.ToRecord(deleted, Time, Everything with { RecordSuperChats = false })).IsNull();
		}
	}

	[Test]
	[Arguments(DanmakuGiftMode.None, 1000L, false)]
	[Arguments(DanmakuGiftMode.Paid, 0L, false)]
	[Arguments(DanmakuGiftMode.Paid, 1L, true)]
	[Arguments(DanmakuGiftMode.All, 0L, true)]
	public async Task GiftsAreRecordedByModeAndPaidPriceAsync(DanmakuGiftMode mode, long paidPrice, bool isRecorded)
	{
		DanmakuMessage.Gift gift = new(Sender, "小心心", 3, paidPrice);

		DanmakuRecord? record = DanmakuRecordPolicy.ToRecord(gift, Time, Everything with { GiftMode = mode });

		await Assert.That(record).IsEqualTo(isRecorded ? new DanmakuRecord.Gift(Time, 42, "观众", "小心心", 3, paidPrice) : null);
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task GuardsFollowTheProfileAsync(bool isRenewal)
	{
		DanmakuMessage.GuardBought guard = new(Sender, GuardLevel.Admiral, 3, 5994000, isRenewal);

		using (Assert.Multiple())
		{
			await Assert.That(DanmakuRecordPolicy.ToRecord(guard, Time, Everything)).IsEqualTo(new DanmakuRecord.Guard(Time, 42, "观众", GuardLevel.Admiral, 3, 5994000) { IsRenewal = isRenewal });
			await Assert.That(DanmakuRecordPolicy.ToRecord(guard, Time, Everything with { RecordGuards = false })).IsNull();
		}
	}

	public static IEnumerable<Func<DanmakuMessage>> UnrecordedMessages()
	{
		yield return static () => new DanmakuMessage.RoomChanged("标题", "分区", "大分区");
		yield return static () => new DanmakuMessage.Connected(42);
	}

	// 标题变化和连接状态由录制方按自己的时序写，不经过这里
	[Test]
	[MethodDataSource(nameof(UnrecordedMessages))]
	public async Task StateAndRawMessagesAreNotRecordedAsync(DanmakuMessage message)
	{
		await Assert.That(DanmakuRecordPolicy.ToRecord(message, Time, Everything)).IsNull();
	}
}
