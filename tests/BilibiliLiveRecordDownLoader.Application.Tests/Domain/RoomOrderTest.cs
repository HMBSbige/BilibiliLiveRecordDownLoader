namespace BilibiliLiveRecordDownLoader.Application.Tests.Domain;

public sealed class RoomOrderTest
{
	private sealed record Room(long RoomId);

	private static (bool IsMoved, string Order) Move(long[] moving, long? before)
	{
		List<Room> rooms = [new(1), new(2), new(3), new(4), new(5)];
		bool isMoved = RoomOrder.MoveBefore(rooms, static room => room.RoomId, moving.ToHashSet(), before);
		return (isMoved, string.Join(' ', rooms.Select(static room => room.RoomId)));
	}

	[Test]
	[Arguments(new long[] { 2 }, 5L, "1 3 4 2 5", DisplayName = "往后移到锚点之前")]
	[Arguments(new long[] { 4 }, 2L, "1 4 2 3 5", DisplayName = "往前移到锚点之前")]
	[Arguments(new long[] { 4, 2 }, 1L, "2 4 1 3 5", DisplayName = "多个房间保持原来的相对顺序")]
	[Arguments(new long[] { 1, 3 }, null, "2 4 5 1 3", DisplayName = "没有锚点时移到末尾")]
	public async Task RoomsAreMovedBeforeTheAnchorAsync(long[] moving, long? before, string expected)
	{
		await Assert.That(Move(moving, before)).IsEqualTo((true, expected));
	}

	[Test]
	[Arguments(new long[] { 2, 4 }, 2L, "1 2 4 3 5", DisplayName = "锚点在移动之列时放到它后面第一个不移动的房间之前")]
	[Arguments(new long[] { 1, 5 }, 5L, "2 3 4 1 5", DisplayName = "锚点后面都在移动之列时放到末尾")]
	public async Task AnchorAmongTheMovingRoomsIsResolvedToTheNextRoomThatStaysAsync(long[] moving, long before, string expected)
	{
		await Assert.That(Move(moving, before)).IsEqualTo((true, expected));
	}

	[Test]
	[Arguments(new long[] { 2 }, 3L, DisplayName = "已经在锚点之前")]
	[Arguments(new long[] { 5 }, null, DisplayName = "已经在末尾")]
	[Arguments(new long[] { 2, 3 }, 3L, DisplayName = "锚点在移动之列且顺序不变")]
	[Arguments(new long[] { 4, 5 }, 5L, DisplayName = "锚点后面都在移动之列且已经在末尾")]
	public async Task UnchangedOrderIsNotAMoveAsync(long[] moving, long? before)
	{
		await Assert.That(Move(moving, before)).IsEqualTo((false, "1 2 3 4 5"));
	}

	[Test]
	[Arguments(new long[] { 9 }, 2L, DisplayName = "要移动的房间不在列表里")]
	[Arguments(new long[] { 2 }, 9L, DisplayName = "锚点不在列表里")]
	public async Task MissingRoomsOrAnchorLeaveTheListUntouchedAsync(long[] moving, long? before)
	{
		await Assert.That(Move(moving, before)).IsEqualTo((false, "1 2 3 4 5"));
	}

	[Test]
	public async Task OnlyTheRoomsInTheListAreMovedAsync()
	{
		await Assert.That(Move([9, 4], 2)).IsEqualTo((true, "1 4 2 3 5"));
	}
}
