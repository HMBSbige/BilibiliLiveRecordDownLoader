using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Domain.Shared;

// 超时的异常仍是 TimeoutException，消息在超时的那一刻按它生成
public closed record RequestFailure : ILocalizedFailure
{
	public sealed record TimedOut : RequestFailure;

	public string DisplayText => this switch
	{
		TimedOut => AppLanguage.Current.RequestTimedOut
	};
}
