namespace BilibiliLiveRecordDownLoader.Domain.Danmaku;

public closed record DanmakuMessage
{
	/// <summary>所在 WebSocket 帧收完的时间，同一帧的消息相同</summary>
	public DanmakuReceiveTime ReceivedAt { get; init; }

	public sealed record LiveStarted : DanmakuMessage;

	public sealed record LiveStopped(bool IsRound) : DanmakuMessage;

	public sealed record RoomChanged(string Title, string? AreaName, string? ParentAreaName) : DanmakuMessage;

	/// <summary>服务器接受了认证，先于这条连接的其他所有消息</summary>
	public sealed record Connected(long UserId) : DanmakuMessage
	{
		public bool IsAnonymous => UserId is 0;
	}

	/// <summary>服务器通知匿名连接收到的昵称打码、uid 为 0</summary>
	public sealed record LoginNotice : DanmakuMessage;

	/// <summary>
	/// <paramref name="Mode"/> 为 1–3 是滚动，4 是底部，5 是顶部，和 B 站弹幕 XML 一致。
	/// <paramref name="Color"/> 是十进制 RGB。
	/// <paramref name="UserHash"/> 是发送者十进制 uid 的 CRC32，小写十六进制；uid 打码时也会发，缺失时为空。
	/// 表情弹幕的 <paramref name="Text"/> 是表情的名称
	/// </summary>
	public sealed record Comment(DanmakuSender Sender, string Text, int Mode, int FontSize, int Color, DateTimeOffset SentAt, string UserHash, bool IsStorm) : DanmakuMessage;

	/// <summary><paramref name="Price"/> 的单位是千分之一元</summary>
	public sealed record SuperChat(long Id, DanmakuSender Sender, string Message, long Price, TimeSpan Duration) : DanmakuMessage;

	/// <summary>
	/// 一种礼物；列出多种礼物的礼物消息会拆成每种一条。
	/// <paramref name="PaidPrice"/> 是全部 <paramref name="Count"/> 个礼物实际花的钱，单位是千分之一元；免费礼物为 0
	/// </summary>
	public sealed record Gift(DanmakuSender Sender, string GiftName, int Count, long PaidPrice) : DanmakuMessage;

	public sealed record SuperChatDeleted(IReadOnlyList<long> Ids) : DanmakuMessage;

	/// <summary><paramref name="Count"/> 是月数，<paramref name="Price"/> 是所有月份的实付价格，计入了折扣，单位是千分之一元</summary>
	public sealed record GuardBought(DanmakuSender Sender, GuardLevel Level, int Count, long Price, bool IsRenewal) : DanmakuMessage;

	/// <summary>收到的任意命令的原文，在从它解析出的消息之前产出</summary>
	/// <param name="Command">去掉了部分命令带的 <c>:</c> 后缀的 <c>cmd</c></param>
	/// <param name="Json">整个包体的 UTF-8 JSON</param>
	public sealed record Raw(string Command, ReadOnlyMemory<byte> Json) : DanmakuMessage;
}

/// <summary><paramref name="Timestamp"/> 来自弹幕源所用时间提供程序的 <see cref="TimeProvider.GetTimestamp"/></summary>
public readonly record struct DanmakuReceiveTime(long Timestamp, DateTimeOffset UtcTime);

/// <summary>匿名连接收到打码的消息时 <paramref name="UserId"/> 为 0</summary>
public sealed record DanmakuSender(long UserId, string Name, GuardLevel GuardLevel, DanmakuMedal? Medal);

/// <summary><paramref name="Color"/> 是十进制 RGB</summary>
public sealed record DanmakuMedal(int Level, string Name, int Color, bool IsLit);
