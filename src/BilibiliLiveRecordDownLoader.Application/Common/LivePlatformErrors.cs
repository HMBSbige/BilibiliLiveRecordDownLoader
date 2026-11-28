namespace BilibiliLiveRecordDownLoader.Application.Common;

internal static class LivePlatformErrors
{
	public static string Describe(Exception exception)
	{
		return IsBlocked(exception) ? AppLanguage.Current.RequestRateLimited : exception.Message;
	}

	public static string Describe(Exception exception, long roomId)
	{
		return exception is LivePlatformException { Error: LivePlatformError.RoomNotFound } ? AppLanguage.Current.RoomNotFound.ToString(roomId.ToString(AppLanguage.FormatCulture)) : Describe(exception);
	}

	public static RoomProblem ToProblem(Exception exception)
	{
		return IsBlocked(exception) ? new RoomProblem.RateLimited() : new RoomProblem.Other(exception.Message);
	}

	private static bool IsBlocked(Exception exception)
	{
		return exception is LivePlatformException { Error: LivePlatformError.Blocked };
	}
}
