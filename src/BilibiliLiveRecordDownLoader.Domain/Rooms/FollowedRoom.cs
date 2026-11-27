namespace BilibiliLiveRecordDownLoader.Domain.Rooms;

public sealed record FollowedRoom(long RoomId, string UserName, string Title, LiveStatus LiveStatus);
