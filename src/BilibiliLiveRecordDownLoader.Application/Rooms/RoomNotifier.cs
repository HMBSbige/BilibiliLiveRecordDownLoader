namespace BilibiliLiveRecordDownLoader.Application.Rooms;

// 只管发送，文案由 RoomNotification 生成；该不该提醒由调用方按各自的开关和时机判断
internal sealed class RoomNotifier(long roomId, INotificationService notifications)
{
	public void ShowLiveStarted(string streamer, string? title)
	{
		notifications.Show(new RoomNotification.LiveStarted(roomId, streamer, title));
	}

	public void ShowTitleChanged(string streamer, string title)
	{
		notifications.Show(new RoomNotification.TitleChanged(roomId, streamer, title));
	}

	public void ShowRecordingStalled(string streamer)
	{
		notifications.Show(new RoomNotification.RecordingStalled(streamer));
	}

	public void ShowWriteFailed(string streamer, RecordingWriteException exception)
	{
		notifications.Show(new RoomNotification.WriteFailed(streamer, exception.Failure));
	}
}
