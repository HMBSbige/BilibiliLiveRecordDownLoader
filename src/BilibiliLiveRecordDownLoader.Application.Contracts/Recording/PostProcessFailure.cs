using BilibiliLiveRecordDownLoader.Application.Contracts.Tasks;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Recording;

public closed record PostProcessFailure : ILocalizedFailure
{
	public sealed record RemuxFailed(BackgroundTaskFailure? Failure) : PostProcessFailure;

	// 分片 MP4 不能原地转成普通 MP4，文件保持录下的样子；Reason 是转换器给出的原文
	public sealed record InPlaceConversionRejected(string Reason) : PostProcessFailure;

	// Message 是异常消息原文，抛出时就定下了语言
	public sealed record Other(string Message) : PostProcessFailure;

	public string DisplayText => this switch
	{
		RemuxFailed failed => failed.Failure?.DisplayText ?? string.Empty,
		InPlaceConversionRejected rejected => AppLanguage.Current.InPlaceConversionRejected.ToString(rejected.Reason),
		Other other => other.Message
	};
}
