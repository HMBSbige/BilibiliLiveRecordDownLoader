using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Media;

// 转封装和剪辑没有加入任务队列的原因；任务执行中的失败是 MediaFailure
public closed record MediaToolFailure : ILocalizedFailure
{
	public sealed record InvalidTimeRange : MediaToolFailure;

	public sealed record SourceNotFound(string Path) : MediaToolFailure;

	public sealed record SameInputAndOutput : MediaToolFailure;

	// 路径含有不允许的字符；Message 是系统给出的异常消息原文，抛出时就定下了语言
	public sealed record InvalidPath(string Message) : MediaToolFailure;

	public string DisplayText => this switch
	{
		InvalidTimeRange => AppLanguage.Current.InvalidTimeRange,
		SourceNotFound notFound => AppLanguage.Current.FileNotFound.ToString(notFound.Path),
		SameInputAndOutput => AppLanguage.Current.SameInputAndOutput,
		InvalidPath invalid => invalid.Message
	};
}
