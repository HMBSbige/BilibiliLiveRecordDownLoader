namespace BilibiliLiveRecordDownLoader.Domain.Danmaku;

// 原始消息存档，写入方式与 IDanmakuWriter 相同
public interface IRawDanmakuWriter : IAsyncDisposable
{
	TimeSpan? FlushDueIn { get; }

	ValueTask WriteAsync(DateTimeOffset time, string command, ReadOnlySpan<byte> json, CancellationToken cancellationToken);

	// masked 为 null 表示还不知道是否打码
	ValueTask WriteConnectedAsync(DateTimeOffset time, bool anonymous, bool? masked, CancellationToken cancellationToken);

	ValueTask WriteDisconnectedAsync(DateTimeOffset time, CancellationToken cancellationToken);

	ValueTask FlushIfDueAsync(CancellationToken cancellationToken);
}
