namespace BilibiliLiveRecordDownLoader.Application.Common;

internal static class LivePlatformErrors
{
	public static string Describe(Exception exception)
	{
		return exception is LivePlatformException { Error: LivePlatformError.Blocked } ? AppLanguage.Current.RequestRateLimited : exception.Message;
	}

	public static string Describe(Exception exception, long roomId)
	{
		return exception is LivePlatformException { Error: LivePlatformError.RoomNotFound } ? AppLanguage.Current.RoomNotFound.ToString(roomId) : Describe(exception);
	}
}
