using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Accounts;

public closed record AccountFailure : ILocalizedFailure
{
	public sealed record LoginRequired : AccountFailure;

	public string DisplayText => this switch
	{
		LoginRequired => AppLanguage.Current.LoginRequired
	};
}
