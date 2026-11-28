namespace BilibiliLiveRecordDownLoader.Application.Rooms;

// 弹幕服务只需要房间的实时弹幕和正在写的弹幕文件，不必知道房间会话
internal interface IRoomDanmakuRegistry
{
	IDanmakuFeed? TrySubscribe(long roomId);

	// 删除后还在收尾的房间也算
	bool IsWritingDanmakuFile(string path);
}
