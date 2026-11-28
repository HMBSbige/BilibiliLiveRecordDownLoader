using BilibiliLiveRecordDownLoader.Domain.Shared.Media;

namespace BilibiliLiveRecordDownLoader.Domain.Media;

// 原因放在 Exception.Data 里：异常的类型和消息不变，记录异常的日志也就不变
public static class MediaFailureData
{
	private const string Key = "BilibiliLiveRecordDownLoader.MediaFailure";

	extension(Exception exception)
	{
		public MediaFailure? GetMediaFailure()
		{
			return exception.Data[Key] as MediaFailure;
		}
	}

	extension<TException>(TException exception) where TException : Exception
	{
		public TException WithMediaFailure(MediaFailure failure)
		{
			exception.Data[Key] = failure;
			return exception;
		}
	}
}
