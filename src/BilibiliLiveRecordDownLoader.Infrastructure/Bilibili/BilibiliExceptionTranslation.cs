using BilibiliLive;
using System.Net;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Bilibili;

// 只翻译平台拒绝请求和 HttpClient 超时；网络错误和应答格式错误原样抛出
// 查询房间时据此区分：平台拒绝的一批可以逐个重查，请求发不出去时继续请求只会更容易被风控拦截
internal static class BilibiliExceptionTranslation
{
	/// <param name="isStatusBlocking">HTTP 412 是否算作风控拦截</param>
	/// <returns>不需要翻译时为 null；调用方取消也不翻译</returns>
	public static Exception? Translate(Exception exception, bool isStatusBlocking)
	{
		return exception switch
		{
			BilibiliApiException apiException => new LivePlatformException(GetError(apiException.Code), apiException.Code, apiException.Message, apiException),
			HttpRequestException { StatusCode: HttpStatusCode.PreconditionFailed } httpException when isStatusBlocking => new LivePlatformException(LivePlatformError.Blocked, 0, httpException.Message, httpException),
			OperationCanceledException canceled when RequestTimeout.IsTimedOut(canceled) => RequestTimeout.Translate(canceled),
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
