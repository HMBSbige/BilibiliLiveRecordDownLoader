namespace BilibiliLiveRecordDownLoader.Domain.Rooms;

// 平台拒绝请求时抛 LivePlatformException，请求超时抛 TimeoutException，请求没有送达或应答无法解析时抛 LivePlatformUnavailableException
public interface ILiveRoomApi
{
	/// <summary><paramref name="roomId"/> 可以是短号或真实房间号</summary>
	Task<LiveRoomInfo> GetRoomInfoAsync(long roomId, CancellationToken cancellationToken);

	/// <returns>不存在的房间不在结果中</returns>
	Task<IReadOnlyList<LiveRoomInfo>> GetRoomInfosAsync(IReadOnlyCollection<long> roomIds, CancellationToken cancellationToken);

	IAsyncEnumerable<FollowedRoom> GetFollowedRoomsAsync(CancellationToken cancellationToken);
}
