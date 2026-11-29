using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Rooms;

// 添加或刷新房间失败、又不是单个房间查询失败的原因
public closed record RoomFailure : ILocalizedFailure
{
	public sealed record AlreadyExists(long RoomId) : RoomFailure;

	public sealed record RefreshFailed(IReadOnlyList<RoomLookupFailure> Failures) : RoomFailure;

	public string DisplayText => this switch
	{
		AlreadyExists exists => AppLanguage.Current.RoomAlreadyExists.ToString(exists.RoomId.ToString(AppLanguage.FormatCulture)),
		RefreshFailed refresh => string.Join(Environment.NewLine, refresh.Failures.Select(static failure => failure.DisplayText).Distinct(StringComparer.Ordinal))
	};
}
