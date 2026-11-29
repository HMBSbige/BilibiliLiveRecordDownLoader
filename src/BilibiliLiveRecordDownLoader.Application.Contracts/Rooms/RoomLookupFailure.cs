using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Rooms;

public closed record RoomLookupFailure : ILocalizedFailure
{
	public sealed record InvalidRoomId : RoomLookupFailure;

	public sealed record RoomNotFound(long RoomId) : RoomLookupFailure;

	// 请求被哔哩哔哩拦截
	public sealed record RateLimited : RoomLookupFailure;

	public sealed record RequestTimedOut : RoomLookupFailure;

	// Message 是异常消息原文，抛出时就定下了语言
	public sealed record Other(string Message) : RoomLookupFailure;

	// 刷新房间失败的提示不在界面线程上生成
	public string DisplayText => this switch
	{
		InvalidRoomId => AppLanguage.Current.InvalidRoomId,
		RoomNotFound notFound => AppLanguage.Current.RoomNotFound.ToString(notFound.RoomId.ToString(AppLanguage.FormatCulture)),
		RateLimited => AppLanguage.Current.RequestRateLimited,
		RequestTimedOut => AppLanguage.Current.RequestTimedOut,
		Other other => other.Message
	};
}
