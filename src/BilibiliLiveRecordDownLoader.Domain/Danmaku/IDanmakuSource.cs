namespace BilibiliLiveRecordDownLoader.Domain.Danmaku;

public interface IDanmakuSource
{
	/// <summary>连接一次弹幕服务器，断开时结束</summary>
	IAsyncEnumerable<DanmakuMessage> ReceiveAsync(long roomId, DanmakuReceiveOptions options, CancellationToken cancellationToken);
}
