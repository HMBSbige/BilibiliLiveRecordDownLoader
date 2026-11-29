using BilibiliLive;
using System.Net;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Bilibili;

// 平台拒绝请求译成 LivePlatformException，HttpClient 超时译成 TimeoutException，请求没有送达或应答无法解析译成 LivePlatformUnavailableException
// 查询房间时据此区分：平台拒绝的一批可以逐个重查；请求发不出去时继续请求只会更容易被风控拦截，所以不可达不能也用 LivePlatformException
internal static class BilibiliExceptionTranslation
{
	/// <summary><paramref name="isStatusBlocking"/> 表示 HTTP 412 是否算作风控拦截</summary>
	/// <returns>不需要翻译时为 null；调用方取消也不翻译</returns>
	public static Exception? Translate(Exception exception, bool isStatusBlocking)
	{
		return exception switch
		{
			BilibiliApiException apiException => new LivePlatformException(GetError(apiException.Code), apiException.Code, apiException.Message, apiException),
			HttpRequestException { StatusCode: HttpStatusCode.PreconditionFailed } httpException when isStatusBlocking => new LivePlatformException(LivePlatformError.Blocked, 0, httpException.Message, httpException),
			OperationCanceledException canceled when RequestTimeout.IsTimedOut(canceled) => RequestTimeout.Translate(canceled),
			HttpRequestException or IOException or JsonException or FormatException => new LivePlatformUnavailableException(exception.Message, exception),
			_ => null
		};
	}

	private static LivePlatformError GetError(long code)
	{
		return code switch
		{
			BilibiliApiException.NotLoggedInCode => LivePlatformError.NotLoggedIn,
			BilibiliApiException.RoomNotFoundCode => LivePlatformError.RoomNotFound,
			BilibiliApiException.RequestBlockedCode or BilibiliApiException.RiskControlCode => LivePlatformError.Blocked,
			BilibiliApiException.RefreshTokenMismatchCode => LivePlatformError.RefreshTokenRejected,
			_ => LivePlatformError.Other
		};
	}
}
