namespace BilibiliLiveRecordDownLoader.Application.Tests.Domain;

public sealed class RoomCatalogTest
{
	private static RoomCatalog Create(params long[] roomIds)
	{
		return RoomCatalog.Create(roomIds.Select(static roomId => new RoomConfig { RoomId = roomId }));
	}

	private static string Order(RoomCatalog catalog)
	{
		return string.Join(' ', catalog.Rooms.Select(static room => room.RoomId));
	}

	[Test]
	public async Task CatalogKeepsTheGivenOrderAsync()
	{
		await Assert.That(Order(Create(3, 1, 2))).IsEqualTo("3 1 2");
	}

	[Test]
	public async Task DuplicateRoomIsRejectedAsync()
	{
		await Assert.That(() => Create(1, 2, 1)).ThrowsExactly<ArgumentException>();
	}

	[Test]
	[Arguments(0L)]
	[Arguments(-1L)]
	public async Task RoomIdThatIsNotPositiveIsRejectedAsync(long roomId)
	{
		using (Assert.Multiple())
		{
			await Assert.That(() => Create(1, roomId)).ThrowsExactly<ArgumentOutOfRangeException>();
			await Assert.That(() => Create(1).Add(new RoomConfig { RoomId = roomId })).ThrowsExactly<ArgumentOutOfRangeException>();
		}
	}

	[Test]
	public async Task AddedRoomGoesLastWithoutChangingTheOriginalAsync()
	{
		RoomCatalog catalog = Create(1, 2);

		RoomCatalog added = catalog.Add(new RoomConfig { RoomId = 3 });

		using (Assert.Multiple())
		{
			await Assert.That(Order(added)).IsEqualTo("1 2 3");
			await Assert.That(Order(catalog)).IsEqualTo("1 2");
		}
	}

	[Test]
	public async Task AddingAListedRoomIsRejectedAsync()
	{
		await Assert.That(() => Create(1, 2).Add(new RoomConfig { RoomId = 2 })).ThrowsExactly<ArgumentException>();
	}

	[Test]
	public async Task ReplacedRoomKeepsItsPlaceAsync()
	{
		RoomCatalog catalog = Create(1, 2, 3);
		RoomConfig room = new() { RoomId = 2, IsRecordingEnabled = false };

		RoomCatalog replaced = catalog.Replace(room);

		using (Assert.Multiple())
		{
			await Assert.That(Order(replaced)).IsEqualTo("1 2 3");
			await Assert.That(replaced.Rooms[1]).IsSameReferenceAs(room);
			await Assert.That(catalog.Rooms[1].IsRecordingEnabled).IsTrue();
		}
	}

	[Test]
	public async Task ReplacingARoomThatIsNotListedIsRejectedAsync()
	{
		await Assert.That(() => Create(1, 2).Replace(new RoomConfig { RoomId = 3 })).ThrowsExactly<ArgumentException>();
	}

	[Test]
	public async Task MovedRoomsGoBeforeTheAnchorAsync()
	{
		RoomCatalog catalog = Create(1, 2, 3, 4, 5);

		RoomCatalog moved = catalog.Move(new HashSet<long> { 4, 2 }, 1);

		using (Assert.Multiple())
		{
			await Assert.That(Order(moved)).IsEqualTo("2 4 1 3 5");
			await Assert.That(Order(catalog)).IsEqualTo("1 2 3 4 5");
		}
	}

	[Test]
	public async Task RemovedRoomsLeaveTheOthersInOrderAsync()
	{
		RoomCatalog catalog = Create(1, 2, 3, 4);

		RoomCatalog removed = catalog.Remove(new HashSet<long> { 3, 1, 9 });

		using (Assert.Multiple())
		{
			await Assert.That(Order(removed)).IsEqualTo("2 4");
			await Assert.That(Order(catalog)).IsEqualTo("1 2 3 4");
		}
	}

	[Test]
	public async Task RemovingRoomsThatAreNotListedReturnsTheSameCatalogAsync()
	{
		RoomCatalog catalog = Create(1, 2);

		await Assert.That(catalog.Remove(new HashSet<long> { 9 })).IsSameReferenceAs(catalog);
	}
}
