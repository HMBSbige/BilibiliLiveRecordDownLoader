namespace BilibiliLiveRecordDownLoader.Application.Rooms;

// 只管文案和发送，该不该提醒由调用方按各自的开关和时机判断
internal sealed class RoomNotifier(long roomId, INotificationService notifications)
{
	private readonly Uri _liveRoomUri = new(AppConsts.LiveRoomUrlPrefix + roomId.ToString(CultureInfo.InvariantCulture));

	public void ShowLiveStarted(string streamer, string? title)
	{
		notifications.Show(AppLanguage.Current.LiveStarted.ToString(streamer), title ?? string.Empty, link: _liveRoomUri);
	}

	public void ShowTitleChanged(string streamer, string title)
	{
		notifications.Show(AppLanguage.Current.TitleChanged.ToString(streamer), title, link: _liveRoomUri);
	}

	public void ShowRecordingStalled(string streamer)
	{
		notifications.Show(AppLanguage.Current.RecordingStalled.ToString(streamer), AppLanguage.Current.RecordingStalledMessage, AppNotificationType.Error);
	}

	public void ShowWriteFailed(string streamer, RecordingWriteException exception)
	{
		notifications.Show(AppLanguage.Current.RecordingWriteFailed.ToString(streamer), exception.Failure.DisplayText, AppNotificationType.Error);
	}
}
