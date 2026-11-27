namespace BilibiliLiveRecordDownLoader.Domain.Danmaku;

// 写入先攒在内存里，攒够或到期才落盘；释放时写出剩下的
public interface IDanmakuWriter : IAsyncDisposable
{
	// 没有待写内容时为 null；调用方空闲时要在到期后调用 FlushIfDueAsync
	TimeSpan? FlushDueIn { get; }

	// 已经落盘的条数
	long WrittenCount { get; }

	ValueTask WriteAsync(DanmakuRecord record, CancellationToken cancellationToken);

	ValueTask FlushIfDueAsync(CancellationToken cancellationToken);
}
