using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using BilibiliLiveRecordDownLoader.Domain.Shared.Media;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Tasks;

public closed record BackgroundTaskFailure : ILocalizedFailure
{
	public sealed record Media(MediaFailure Failure) : BackgroundTaskFailure;

	// Message 是异常消息原文，抛出时就定下了语言
	public sealed record Other(string Message) : BackgroundTaskFailure;

	public string DisplayText => this switch
	{
		Media media => media.Failure.DisplayText,
		Other other => other.Message
	};
}
