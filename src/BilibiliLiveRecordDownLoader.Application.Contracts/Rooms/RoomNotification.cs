using BilibiliLiveRecordDownLoader.Application.Contracts.Platform;
using BilibiliLiveRecordDownLoader.Domain.Shared;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using System.Globalization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Rooms;

public closed record RoomNotification : IAppNotification
{
	// LiveTitle 开播时可能还没有
	public sealed record LiveStarted(long RoomId, string Streamer, string? LiveTitle) : RoomNotification;

	public sealed record TitleChanged(long RoomId, string Streamer, string LiveTitle) : RoomNotification;

	// 所有线路一直失败，录制仍在重试
	public sealed record RecordingStalled(string Streamer) : RoomNotification;

	public sealed record WriteFailed(string Streamer, RecordingWriteFailure Failure) : RoomNotification;

	public string Title => this switch
	{
		LiveStarted started => AppLanguage.Current.LiveStarted.ToString(started.Streamer),
		TitleChanged changed => AppLanguage.Current.TitleChanged.ToString(changed.Streamer),
		RecordingStalled stalled => AppLanguage.Current.RecordingStalled.ToString(stalled.Streamer),
		WriteFailed failed => AppLanguage.Current.RecordingWriteFailed.ToString(failed.Streamer)
	};

	public string Message => this switch
	{
		LiveStarted started => started.LiveTitle ?? string.Empty,
		TitleChanged changed => changed.LiveTitle,
		RecordingStalled => AppLanguage.Current.RecordingStalledMessage,
		WriteFailed failed => failed.Failure.DisplayText
	};

	public AppNotificationType Type => this switch
	{
		LiveStarted or TitleChanged => AppNotificationType.Information,
		RecordingStalled or WriteFailed => AppNotificationType.Error
	};

	public Uri? Link => this switch
	{
		LiveStarted started => GetLiveRoomUri(started.RoomId),
		TitleChanged changed => GetLiveRoomUri(changed.RoomId),
		RecordingStalled or WriteFailed => null
	};

	private static Uri GetLiveRoomUri(long roomId)
	{
		return new Uri(AppConsts.LiveRoomUrlPrefix + roomId.ToString(CultureInfo.InvariantCulture));
	}
}
