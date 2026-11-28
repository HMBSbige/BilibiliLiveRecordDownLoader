namespace BilibiliLiveRecordDownLoader.Domain.Rooms;

/// <summary>
/// 监控的房间及其顺序：房间号唯一且为正，顺序就是列表和配置里的顺序
/// 不可变，修改返回新的目录；没有变化时返回自身，调用方据此判断要不要写回
/// </summary>
public sealed class RoomCatalog
{
	private RoomCatalog(IReadOnlyList<RoomConfig> rooms)
	{
		Rooms = rooms;
	}

	public static RoomCatalog Empty { get; } = new([]);

	public IReadOnlyList<RoomConfig> Rooms { get; }

	public static RoomCatalog Create(IEnumerable<RoomConfig> rooms)
	{
		IReadOnlyList<RoomConfig> list = [.. rooms];
		HashSet<long> roomIds = [];

		foreach (RoomConfig room in list)
		{
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(room.RoomId);

			if (!roomIds.Add(room.RoomId))
			{
				throw new ArgumentException($"Room {room.RoomId} is listed more than once.", nameof(rooms));
			}
		}

		return new RoomCatalog(list);
	}

	public RoomConfig? Find(long roomId)
	{
		return Rooms.FirstOrDefault(room => room.RoomId == roomId);
	}

	public RoomCatalog Add(RoomConfig room)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(room.RoomId);

		if (Find(room.RoomId) is not null)
		{
			throw new ArgumentException($"Room {room.RoomId} is already listed.", nameof(room));
		}

		return new RoomCatalog([.. Rooms, room]);
	}

	public RoomCatalog Replace(RoomConfig room)
	{
		if (Find(room.RoomId) is null)
		{
			throw new ArgumentException($"Room {room.RoomId} is not listed.", nameof(room));
		}

		return new RoomCatalog([.. Rooms.Select(existing => existing.RoomId == room.RoomId ? room : existing)]);
	}

	public RoomCatalog Move(IReadOnlySet<long> roomIds, long? before)
	{
		List<RoomConfig> rooms = [.. Rooms];
		return RoomOrder.MoveBefore(rooms, static room => room.RoomId, roomIds, before) ? new RoomCatalog([.. rooms]) : this;
	}

	public RoomCatalog Remove(IReadOnlySet<long> roomIds)
	{
		return Rooms.Any(room => roomIds.Contains(room.RoomId)) ? new RoomCatalog([.. Rooms.Where(room => !roomIds.Contains(room.RoomId))]) : this;
	}
}
