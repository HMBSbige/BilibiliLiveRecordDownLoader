using BilibiliLiveRecordDownLoader.Application.Contracts.Platform;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Storage;

public closed record StorageNotification : IAppNotification
{
	public sealed record LowDiskSpace(string Directory) : StorageNotification;

	public string Title => this switch
	{
		LowDiskSpace => AppLanguage.Current.LowDiskSpace
	};

	public string Message => this switch
	{
		LowDiskSpace low => AppLanguage.Current.LowDiskSpaceMessage.ToString(low.Directory)
	};

	public AppNotificationType Type => this switch
	{
		LowDiskSpace => AppNotificationType.Warning
	};

	public Uri? Link => this switch
	{
		LowDiskSpace => null
	};
}
