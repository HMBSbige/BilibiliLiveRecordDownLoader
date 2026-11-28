namespace BilibiliLiveRecordDownLoader.Domain.Rooms;

/// <summary>
/// 自身不加锁，由调用方在和直播状态、房间设置同一把锁里调用
/// </summary>
public sealed class RoomActivity
{
	public RecordStatus RecordStatus { get; private set; }

	public bool IsLoopActive { get; private set; }

	public bool IsTextOnly { get; private set; }

	public bool IsBusy => RecordStatus is not RecordStatus.Idle || IsTextOnly;

	public static bool ShouldKeepRecording(RoomConfig settings, LiveStatus liveStatus)
	{
		return settings.IsRecordingEnabled && liveStatus is LiveStatus.Live;
	}

	public static bool ShouldNotifyTitleChange(TitleChange change, RoomConfig settings)
	{
		return !change.IsInitial && settings.IsNotificationEnabled;
	}

	public bool TryStartLoop(RoomConfig settings, LiveStatus liveStatus)
	{
		if (IsLoopActive || !ShouldKeepRecording(settings, liveStatus))
		{
			return false;
		}

		IsLoopActive = true;
		return true;
	}

	public void OnConnecting()
	{
		RecordStatus = RecordStatus.Connecting;
	}

	public void OnRecordingStarted()
	{
		RecordStatus = RecordStatus.Recording;
	}

	public void OnLoopEnded()
	{
		IsLoopActive = false;
		RecordStatus = RecordStatus.Idle;
	}

	// 录制循环还在收尾时不开始仅录弹幕，免得两边同时写
	public TextOnlyChange UpdateTextOnly(RoomConfig settings, LiveStatus liveStatus, bool isClosed)
	{
		bool isTextOnly = !isClosed && settings is { IsDanmakuEnabled: true, IsRecordingEnabled: false } && !IsLoopActive && liveStatus is LiveStatus.Live;

		if (isTextOnly == IsTextOnly)
		{
			return TextOnlyChange.None;
		}

		IsTextOnly = isTextOnly;
		return isTextOnly ? TextOnlyChange.Started : TextOnlyChange.Stopped;
	}

	public bool IsRecordingDanmaku(RoomConfig settings, bool isClosed)
	{
		return !isClosed && settings.IsDanmakuEnabled && (IsLoopActive || IsTextOnly);
	}

	public bool ShouldSplitOnTitleChange(TitleChange change)
	{
		return !change.IsInitial && RecordStatus is RecordStatus.Recording;
	}
}
