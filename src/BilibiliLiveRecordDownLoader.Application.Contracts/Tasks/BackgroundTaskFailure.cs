using BilibiliLiveRecordDownLoader.Domain.Shared.Media;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Tasks;

// 任务失败的原因；文本由 DisplayText 按当前语言生成，切换语言后跟着变
public closed record BackgroundTaskFailure
{
	public sealed record Media(MediaFailure Failure) : BackgroundTaskFailure;

	// Message 是异常消息原文，抛出时就定下了语言
	public sealed record Other(string Message) : BackgroundTaskFailure;
}
