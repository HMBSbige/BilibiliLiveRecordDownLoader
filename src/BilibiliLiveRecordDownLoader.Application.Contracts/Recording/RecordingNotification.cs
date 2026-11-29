using BilibiliLiveRecordDownLoader.Application.Contracts.Platform;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Recording;

public closed record RecordingNotification : IAppNotification
{
	// FileName 不带目录
	public sealed record PostProcessFailed(string Streamer, string FileName, PostProcessFailure Failure) : RecordingNotification;

	public string Title => this switch
	{
		PostProcessFailed failed => AppLanguage.Current.PostProcessFailed.ToString(failed.Streamer)
	};

	public string Message => this switch
	{
		PostProcessFailed failed => AppLanguage.Current.PostProcessFailedMessage.ToString(failed.FileName, failed.Failure.DisplayText)
	};

	public AppNotificationType Type => this switch
	{
		PostProcessFailed => AppNotificationType.Error
	};

	public Uri? Link => this switch
	{
		PostProcessFailed => null
	};
}
