namespace BilibiliLiveRecordDownLoader.Domain.Rooms;

/// <summary>直播平台拒绝了请求；网络错误、超时和应答格式错误不用它表示</summary>
/// <param name="code">平台自己的错误码，只用于日志；不是平台错误码时为 0</param>
public sealed class LivePlatformException(LivePlatformError error, long code, string message, Exception? innerException = null) : Exception(message, innerException)
{
	public LivePlatformError Error { get; } = error;

	public long Code { get; } = code;
}
