namespace BilibiliLiveRecordDownLoader.Domain.Rooms;

public enum LivePlatformError
{
	Other,
	NotLoggedIn,
	RoomNotFound,

	// 被风控拦截，继续请求只会更容易被拦截
	Blocked,

	RefreshTokenRejected
}
