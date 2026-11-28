namespace BilibiliLiveRecordDownLoader.Application.Contracts.Rooms;

// 查不到房间信息的原因；文本由 DisplayText 按当前语言生成，切换语言后跟着变
public closed record RoomLookupFailure
{
	public sealed record InvalidRoomId : RoomLookupFailure;

	public sealed record RoomNotFound(long RoomId) : RoomLookupFailure;

	// 请求被哔哩哔哩拦截
	public sealed record RateLimited : RoomLookupFailure;

	public sealed record RequestTimedOut : RoomLookupFailure;

	// Message 是异常消息原文，抛出时就定下了语言
	public sealed record Other(string Message) : RoomLookupFailure;
}
