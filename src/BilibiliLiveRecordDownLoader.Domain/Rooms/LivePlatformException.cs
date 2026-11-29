namespace BilibiliLiveRecordDownLoader.Domain.Rooms;

/// <summary>
/// 直播平台拒绝了请求；请求没有送达、应答无法解析时用 <see cref="LivePlatformUnavailableException"/>，超时用 <see cref="TimeoutException"/>。
/// <paramref name="code"/> 是平台自己的错误码，只用于日志；不是平台错误码时为 0
/// </summary>
public sealed class LivePlatformException(LivePlatformError error, long code, string message, Exception? innerException = null) : Exception(message, innerException)
{
	public LivePlatformError Error { get; } = error;

	public long Code { get; } = code;
}
