namespace BilibiliLiveRecordDownLoader.ViewModels.Common;

// 对话框把捕获到的异常都显示在原地；不是 UserFriendlyException 的只有消息原文，抛出时就定下了语言，切换语言后不变
internal sealed record ExceptionFailure(string Message) : ILocalizedFailure
{
	public string DisplayText => Message;

	public static ILocalizedFailure Of(Exception exception)
	{
		return exception is UserFriendlyException friendly ? friendly.Failure : new ExceptionFailure(exception.Message);
	}
}
