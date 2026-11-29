using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Domain.Shared.Media;

// 放在 Domain.Shared，基础设施层和领域层才引用得到
public closed record FFmpegFailure : ILocalizedFailure
{
	public sealed record NotFound : FFmpegFailure;

	public string DisplayText => this switch
	{
		NotFound => AppLanguage.Current.FFmpegNotFound
	};
}
