using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Rooms;

public static class RoomLookupFailureText
{
	extension(RoomLookupFailure failure)
	{
		// 刷新房间失败的提示不在界面线程上生成，房间号要按 AppLanguage.FormatCulture 格式化
		public string DisplayText => failure switch
		{
			RoomLookupFailure.InvalidRoomId => AppLanguage.Current.InvalidRoomId,
			RoomLookupFailure.RoomNotFound notFound => AppLanguage.Current.RoomNotFound.ToString(notFound.RoomId.ToString(AppLanguage.FormatCulture)),
			RoomLookupFailure.RateLimited => AppLanguage.Current.RequestRateLimited,
			RoomLookupFailure.RequestTimedOut => AppLanguage.Current.RequestTimedOut,
			RoomLookupFailure.Other other => other.Message
		};
	}
}
