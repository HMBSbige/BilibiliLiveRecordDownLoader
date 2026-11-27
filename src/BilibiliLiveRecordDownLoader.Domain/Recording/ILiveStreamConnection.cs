namespace BilibiliLiveRecordDownLoader.Domain.Recording;

// 一次连接只录一次
public interface ILiveStreamConnection : IAsyncDisposable
{
	Uri Source { get; }

	// 第一个文件建不了时抛 RecordingWriteException；cancellationToken 取消之后的失败照常抛出，其余失败和空闲超时都放在结果里
	Task<StreamTransferResult> RecordAsync(RecordingTarget target, IRecordingTransferObserver observer, SplitControl split, CancellationToken cancellationToken);
}
