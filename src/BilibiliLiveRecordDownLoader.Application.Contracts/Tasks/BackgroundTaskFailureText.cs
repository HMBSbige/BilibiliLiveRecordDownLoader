using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Tasks;

public static class BackgroundTaskFailureText
{
	extension(BackgroundTaskFailure failure)
	{
		public string DisplayText => failure switch
		{
			BackgroundTaskFailure.Media media => media.Failure.DisplayText,
			BackgroundTaskFailure.Other other => other.Message
		};
	}
}
