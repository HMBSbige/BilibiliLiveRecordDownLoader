namespace BilibiliLiveRecordDownLoader.Application.Contracts.Rooms;

public interface IRoomAppService
{
	long Version { get; }

	bool IsRecording { get; }

	IReadOnlyList<RoomSnapshot> GetRooms();

	// 房间不存在、被风控拦截、请求超时或已经添加时抛 UserFriendlyException；房间已经随退出停止时抛 OperationCanceledException
	Task<RoomSnapshot> AddAsync(RoomSettingsDto settings, CancellationToken cancellationToken = default);

	// 房间已经随退出停止时抛 OperationCanceledException，一个都不添加
	Task<IReadOnlyList<RoomAddResult>> AddRangeAsync(IReadOnlyList<RoomSettingsDto> settings, CancellationToken cancellationToken = default);

	// 未登录时抛 LoginRequiredException，被风控拦截或请求超时时抛 UserFriendlyException
	IAsyncEnumerable<FollowedRoomDto> GetFollowedRoomsAsync(CancellationToken cancellationToken = default);

	// 房间不存在时抛 UserFriendlyException
	Task UpdateAsync(RoomSettingsDto settings, CancellationToken cancellationToken = default);

	// 房间保持相对顺序移到 before 之前，before 为 null 时移到末尾
	// before 也在移动时以它之后第一个不移动的房间为准；before 不存在时不移动，未知的房间号忽略
	Task MoveAsync(IReadOnlyCollection<long> roomIds, long? before, CancellationToken cancellationToken = default);

	Task RemoveAsync(IReadOnlyCollection<long> roomIds, CancellationToken cancellationToken = default);

	// 有房间查询失败时照常更新其余房间，之后抛 UserFriendlyException 汇总失败的原因
	Task RefreshAsync(IReadOnlyCollection<long> roomIds, CancellationToken cancellationToken = default);

	// 目录不一定已经创建
	Task<string> GetDirectoryAsync(long roomId, CancellationToken cancellationToken = default);
}
