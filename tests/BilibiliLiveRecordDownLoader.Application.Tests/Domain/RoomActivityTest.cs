namespace BilibiliLiveRecordDownLoader.Application.Tests.Domain;

public sealed class RoomActivityTest
{
	private static readonly RoomConfig Recording = new() { RoomId = 1, IsRecordingEnabled = true, IsDanmakuEnabled = true };
	private static readonly RoomConfig TextOnly = Recording with { IsRecordingEnabled = false };

	[Test]
	[Arguments(true, LiveStatus.Live, true)]
	[Arguments(false, LiveStatus.Live, false)]
	[Arguments(true, LiveStatus.Round, false)]
	public async Task RecordingNeedsTheSwitchAndALiveRoomAsync(bool isRecordingEnabled, LiveStatus liveStatus, bool expected)
	{
		RoomActivity activity = new();
		RoomConfig settings = Recording with { IsRecordingEnabled = isRecordingEnabled };

		bool keeps = RoomActivity.ShouldKeepRecording(settings, liveStatus);
		bool starts = activity.TryStartLoop(settings, liveStatus);

		await Assert.That((keeps, starts, activity.IsLoopActive)).IsEqualTo((expected, expected, expected));
	}

	[Test]
	public async Task LoopStartsAgainOnlyAfterItEndsAsync()
	{
		RoomActivity activity = new();

		bool first = activity.TryStartLoop(Recording, LiveStatus.Live);
		bool whileActive = activity.TryStartLoop(Recording, LiveStatus.Live);
		activity.OnLoopEnded();
		bool afterEnded = activity.TryStartLoop(Recording, LiveStatus.Live);

		await Assert.That((first, whileActive, afterEnded)).IsEqualTo((true, false, true));
	}

	[Test]
	public async Task BusyWhileTheLoopIsConnectingOrRecordingAsync()
	{
		RoomActivity activity = new();
		bool initial = activity.IsBusy;
		_ = activity.TryStartLoop(Recording, LiveStatus.Live);
		bool started = activity.IsBusy;

		activity.OnConnecting();
		bool connecting = activity.IsBusy;
		activity.OnRecordingStarted();
		bool recording = activity.IsBusy;
		activity.OnLoopEnded();

		await Assert.That((initial, started, connecting, recording, activity.IsBusy)).IsEqualTo((false, false, true, true, false));
	}

	[Test]
	public async Task BusyWhileRecordingTextOnlyAsync()
	{
		RoomActivity activity = new();

		_ = activity.UpdateTextOnly(TextOnly, LiveStatus.Live, false);
		bool recording = activity.IsBusy;
		_ = activity.UpdateTextOnly(TextOnly, LiveStatus.Idle, false);

		await Assert.That((recording, activity.IsBusy)).IsEqualTo((true, false));
	}

	[Test]
	public async Task TextOnlyStartsAndStopsWithTheLiveStatusAsync()
	{
		RoomActivity activity = new();

		TextOnlyChange started = activity.UpdateTextOnly(TextOnly, LiveStatus.Live, false);
		TextOnlyChange unchanged = activity.UpdateTextOnly(TextOnly, LiveStatus.Live, false);
		bool isTextOnly = activity.IsTextOnly;
		TextOnlyChange stopped = activity.UpdateTextOnly(TextOnly, LiveStatus.Round, false);
		TextOnlyChange stillStopped = activity.UpdateTextOnly(TextOnly, LiveStatus.Idle, false);

		await Assert.That((started, unchanged, isTextOnly, stopped, stillStopped, activity.IsTextOnly)).IsEqualTo((TextOnlyChange.Started, TextOnlyChange.None, true, TextOnlyChange.Stopped, TextOnlyChange.None, false));
	}

	public static IEnumerable<Func<(RoomConfig Settings, LiveStatus LiveStatus, bool IsClosed)>> TextOnlyStoppers()
	{
		yield return static () => (TextOnly with { IsDanmakuEnabled = false }, LiveStatus.Live, false);
		yield return static () => (Recording, LiveStatus.Live, false);
		yield return static () => (TextOnly, LiveStatus.Idle, false);
		yield return static () => (TextOnly, LiveStatus.Live, true);
	}

	[Test]
	[MethodDataSource(nameof(TextOnlyStoppers))]
	public async Task TextOnlyNeedsDanmakuWithoutRecordingInALiveOpenRoomAsync(RoomConfig settings, LiveStatus liveStatus, bool isClosed)
	{
		RoomActivity idle = new();
		RoomActivity running = new();
		_ = running.UpdateTextOnly(TextOnly, LiveStatus.Live, false);

		TextOnlyChange fromIdle = idle.UpdateTextOnly(settings, liveStatus, isClosed);
		TextOnlyChange fromRunning = running.UpdateTextOnly(settings, liveStatus, isClosed);

		await Assert.That((fromIdle, fromRunning)).IsEqualTo((TextOnlyChange.None, TextOnlyChange.Stopped));
	}

	// 录制循环收尾时还在写弹幕文件
	[Test]
	public async Task TextOnlyWaitsForTheRecordingLoopToEndAsync()
	{
		RoomActivity activity = new();
		_ = activity.TryStartLoop(Recording, LiveStatus.Live);

		TextOnlyChange whileActive = activity.UpdateTextOnly(TextOnly, LiveStatus.Live, false);
		activity.OnLoopEnded();
		TextOnlyChange afterEnded = activity.UpdateTextOnly(TextOnly, LiveStatus.Live, false);

		await Assert.That((whileActive, afterEnded)).IsEqualTo((TextOnlyChange.None, TextOnlyChange.Started));
	}

	[Test]
	public async Task DanmakuIsRecordedWhileTheLoopOrTextOnlyRunsAsync()
	{
		RoomActivity activity = new();
		bool initial = activity.IsRecordingDanmaku(Recording, false);
		_ = activity.TryStartLoop(Recording, LiveStatus.Live);
		bool looping = activity.IsRecordingDanmaku(Recording, false);
		activity.OnLoopEnded();
		bool ended = activity.IsRecordingDanmaku(Recording, false);
		_ = activity.UpdateTextOnly(TextOnly, LiveStatus.Live, false);

		await Assert.That((initial, looping, ended, activity.IsRecordingDanmaku(TextOnly, false))).IsEqualTo((false, true, false, true));
	}

	[Test]
	[Arguments(false, false)]
	[Arguments(true, true)]
	public async Task DanmakuIsNotRecordedWhenTurnedOffOrClosedAsync(bool isDanmakuEnabled, bool isClosed)
	{
		RoomActivity activity = new();
		_ = activity.TryStartLoop(Recording, LiveStatus.Live);

		await Assert.That(activity.IsRecordingDanmaku(Recording with { IsDanmakuEnabled = isDanmakuEnabled }, isClosed)).IsFalse();
	}

	[Test]
	[Arguments(null, true, false)]
	[Arguments("old", false, false)]
	[Arguments("old", true, true)]
	public async Task TitleChangeIsNotifiedOnlyForARenameWithNotificationsOnAsync(string? previous, bool isNotificationEnabled, bool expected)
	{
		TitleChange change = new(previous, "new");

		await Assert.That(RoomActivity.ShouldNotifyTitleChange(change, Recording with { IsNotificationEnabled = isNotificationEnabled })).IsEqualTo(expected);
	}

	[Test]
	public async Task TitleChangeSplitsOnlyARecordingInProgressAsync()
	{
		RoomActivity activity = new();
		TitleChange renamed = new("old", "new");
		_ = activity.TryStartLoop(Recording, LiveStatus.Live);
		bool started = activity.ShouldSplitOnTitleChange(renamed);
		activity.OnConnecting();
		bool connecting = activity.ShouldSplitOnTitleChange(renamed);
		activity.OnRecordingStarted();
		bool recording = activity.ShouldSplitOnTitleChange(renamed);
		bool initial = activity.ShouldSplitOnTitleChange(new TitleChange(null, "new"));

		await Assert.That((started, connecting, recording, initial)).IsEqualTo((false, false, true, false));
	}
}
