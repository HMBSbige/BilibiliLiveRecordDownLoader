namespace BilibiliLiveRecordDownLoader.Application.Tests.Domain;

public sealed class LiveRoomStateTest
{
	private const long RoomId = 12345;

	private static readonly DateTimeOffset LiveStartTime = new(2024, 5, 6, 7, 8, 9, TimeSpan.FromHours(8));

	[Test]
	public async Task StaleReplyDoesNotOverwriteThePushedLiveStatusAsync()
	{
		LiveRoomState room = new(RoomId);
		room.ApplyInfo(CreateInfo(LiveStatus.Idle) with { LiveId = "previous", LiveStartTime = LiveStartTime }, null);
		_ = room.ChangeLiveStatus(LiveStatus.Idle, null);
		long queried = room.DanmuVersion;

		room.OnLiveStatusPushed(LiveStatus.Live);
		_ = room.ChangeLiveStatus(LiveStatus.Live, null);
		room.ApplyInfo(CreateInfo(LiveStatus.Idle) with { LiveId = "stale", LiveStartTime = LiveStartTime.AddDays(1) }, queried);
		bool isChanged = room.ChangeLiveStatus(LiveStatus.Idle, queried);
		DanmakuFileHeader header = room.CreateDanmakuHeader();

		using (Assert.Multiple())
		{
			await Assert.That(isChanged).IsFalse();
			await Assert.That(room.LiveStatus).IsEqualTo(LiveStatus.Live);
			await Assert.That(header.LiveId).IsEmpty();
			await Assert.That(header.LiveStartTime).IsNull();
		}
	}

	[Test]
	public async Task StaleReplyDoesNotOverwriteThePushedTitleAndAreaAsync()
	{
		LiveRoomState room = new(RoomId);
		room.ApplyInfo(CreateInfo(LiveStatus.Live) with { AreaName = "old area", ParentAreaName = "old parent" }, null);
		_ = room.ChangeTitle("old title", null);
		long queried = room.DanmuVersion;

		room.OnRoomChangedPushed(new DanmakuMessage.RoomChanged("pushed title", "pushed area", "pushed parent"));
		_ = room.ChangeTitle("pushed title", null);
		room.ApplyInfo(CreateInfo(LiveStatus.Live) with { AreaName = "stale area", ParentAreaName = "stale parent" }, queried);
		TitleChange? change = room.ChangeTitle("stale title", queried);
		DanmakuFileHeader header = room.CreateDanmakuHeader();

		using (Assert.Multiple())
		{
			await Assert.That(change).IsNull();
			await Assert.That(room.Title).IsEqualTo("pushed title");
			await Assert.That(header.Area).IsEqualTo("pushed area");
			await Assert.That(header.ParentArea).IsEqualTo("pushed parent");
		}
	}

	[Test]
	public async Task ReplyQueriedAfterThePushIsAppliedAsync()
	{
		LiveRoomState room = new(RoomId);
		room.OnLiveStatusPushed(LiveStatus.Live);
		_ = room.ChangeLiveStatus(LiveStatus.Live, null);
		room.OnRoomChangedPushed(new DanmakuMessage.RoomChanged("pushed title", "pushed area", "pushed parent"));
		_ = room.ChangeTitle("pushed title", null);
		long queried = room.DanmuVersion;

		room.ApplyInfo(CreateInfo(LiveStatus.Idle) with { AreaName = "area", ParentAreaName = "parent", LiveId = "live", LiveStartTime = LiveStartTime }, queried);
		TitleChange? change = room.ChangeTitle("title", queried);
		bool isChanged = room.ChangeLiveStatus(LiveStatus.Idle, queried);

		using (Assert.Multiple())
		{
			await Assert.That(change).IsEqualTo(new TitleChange("pushed title", "title"));
			await Assert.That(isChanged).IsTrue();
			await Assert.That(room.CreateDanmakuHeader()).IsEqualTo(new DanmakuFileHeader { RoomId = RoomId, ShortId = 42, Streamer = "streamer", Title = "title", Area = "area", ParentArea = "parent", LiveId = "live", LiveStartTime = LiveStartTime });
		}
	}

	// 短号和主播名没有推送，应答再旧也照样更新
	[Test]
	public async Task StaleReplyStillUpdatesTheRoomAndStreamerAsync()
	{
		LiveRoomState room = new(RoomId);
		long queried = room.DanmuVersion;
		room.OnRoomChangedPushed(new DanmakuMessage.RoomChanged("pushed title", null, null));
		room.OnLiveStatusPushed(LiveStatus.Live);

		room.ApplyInfo(CreateInfo(LiveStatus.Idle), queried);

		await Assert.That((room.ShortId, room.UserName)).IsEqualTo((42L, "streamer"));
	}

	[Test]
	public async Task PushedRoomChangeWithoutAreaKeepsTheKnownAreaAsync()
	{
		LiveRoomState room = new(RoomId);
		room.ApplyInfo(CreateInfo(LiveStatus.Live) with { AreaName = "area", ParentAreaName = "parent" }, null);

		room.OnRoomChangedPushed(new DanmakuMessage.RoomChanged("title", null, null));
		DanmakuFileHeader header = room.CreateDanmakuHeader();

		await Assert.That((header.Area, header.ParentArea)).IsEqualTo(("area", "parent"));
	}

	[Test]
	[Arguments(LiveStatus.Round, LiveStatus.Live, true)]
	[Arguments(LiveStatus.Live, LiveStatus.Live, false)]
	[Arguments(LiveStatus.Live, LiveStatus.Idle, false)]
	public async Task PushedStatusClearsTheLiveIdOnlyWhenGoingLiveAsync(LiveStatus current, LiveStatus pushed, bool isCleared)
	{
		LiveRoomState room = new(RoomId);
		room.ApplyInfo(CreateInfo(current) with { LiveId = "live", LiveStartTime = LiveStartTime }, null);
		_ = room.ChangeLiveStatus(current, null);

		room.OnLiveStatusPushed(pushed);
		DanmakuFileHeader header = room.CreateDanmakuHeader();

		(string, DateTimeOffset?) expected = isCleared ? (string.Empty, null) : ("live", LiveStartTime);
		await Assert.That((header.LiveId, header.LiveStartTime)).IsEqualTo(expected);
	}

	[Test]
	public async Task FirstTitleIsNotARenameAsync()
	{
		LiveRoomState room = new(RoomId);

		TitleChange? first = room.ChangeTitle("title", null);
		TitleChange? same = room.ChangeTitle("title", null);
		TitleChange? renamed = room.ChangeTitle("new title", null);

		using (Assert.Multiple())
		{
			await Assert.That(first).IsEqualTo(new TitleChange(null, "title"));
			await Assert.That(same).IsNull();
			await Assert.That(renamed).IsEqualTo(new TitleChange("title", "new title"));
			await Assert.That((first?.IsInitial, renamed?.IsInitial)).IsEqualTo((true, false));
			await Assert.That(room.Title).IsEqualTo("new title");
		}
	}

	[Test]
	public async Task UnchangedLiveStatusIsNotAChangeAsync()
	{
		LiveRoomState room = new(RoomId);

		bool first = room.ChangeLiveStatus(LiveStatus.Live, null);
		bool same = room.ChangeLiveStatus(LiveStatus.Live, null);
		bool stopped = room.ChangeLiveStatus(LiveStatus.Idle, null);

		await Assert.That((first, same, stopped, room.LiveStatus)).IsEqualTo((true, false, true, LiveStatus.Idle));
	}

	[Test]
	[Arguments(null, "12345")]
	[Arguments("", "12345")]
	[Arguments("streamer", "streamer")]
	public async Task StreamerNameFallsBackToTheRoomIdAsync(string? userName, string expected)
	{
		LiveRoomState room = new(RoomId);

		if (userName is not null)
		{
			room.ApplyInfo(CreateInfo(LiveStatus.Idle) with { UserName = userName }, null);
		}

		await Assert.That(room.StreamerName).IsEqualTo(expected);
	}

	public static IEnumerable<Func<(DanmakuMessage Message, LiveStatus? Expected)>> PushedStatuses()
	{
		yield return static () => (new DanmakuMessage.LiveStarted(), LiveStatus.Live);
		yield return static () => (new DanmakuMessage.LiveStopped(true), LiveStatus.Round);
		yield return static () => (new DanmakuMessage.LiveStopped(false), LiveStatus.Idle);
		yield return static () => (new DanmakuMessage.RoomChanged("title", "area", "parent"), null);
	}

	[Test]
	[MethodDataSource(nameof(PushedStatuses))]
	public async Task PushedStatusFollowsTheMessageAsync(DanmakuMessage message, LiveStatus? expected)
	{
		await Assert.That(LiveRoomState.PushedStatusOf(message)).IsEqualTo(expected);
	}

	private static LiveRoomInfo CreateInfo(LiveStatus status)
	{
		return new LiveRoomInfo(RoomId, 42, 7, "streamer", "title", status);
	}
}
