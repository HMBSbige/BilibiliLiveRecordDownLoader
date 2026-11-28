namespace BilibiliLiveRecordDownLoader.Application.Common;

// 流的读取失败归在 EndpointFailure，到这里的超时都是平台接口的请求超时，消息就是 RequestTimedOut
internal static class LivePlatformErrors
{
	public static RoomLookupFailure ToLookupFailure(Exception exception)
	{
		return exception switch
		{
			LivePlatformException { Error: LivePlatformError.Blocked } => new RoomLookupFailure.RateLimited(),
			TimeoutException => new RoomLookupFailure.RequestTimedOut(),
			_ => new RoomLookupFailure.Other(exception.Message)
		};
	}

	public static RoomLookupFailure ToLookupFailure(Exception exception, long roomId)
	{
		return exception is LivePlatformException { Error: LivePlatformError.RoomNotFound } ? new RoomLookupFailure.RoomNotFound(roomId) : ToLookupFailure(exception);
	}

	public static RoomProblem ToProblem(Exception exception)
	{
		return exception switch
		{
			LivePlatformException { Error: LivePlatformError.Blocked } => new RoomProblem.RateLimited(),
			TimeoutException => new RoomProblem.RequestTimedOut(),
			_ => new RoomProblem.Other(exception.Message)
		};
	}
}
