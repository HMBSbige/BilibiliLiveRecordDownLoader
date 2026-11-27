namespace BilibiliLiveRecordDownLoader.Infrastructure.Danmaku;

internal sealed class DanmakuFileStore(TimeProvider timeProvider) : IDanmakuFileStore
{
	public async Task<IDanmakuWriter> CreateAsync(string path, DanmakuFileHeader header, CancellationToken cancellationToken)
	{
		return await DanmakuXmlWriter.CreateFileAsync(path, header, DanmakuFlushPolicy.Default, timeProvider, cancellationToken);
	}

	public IRawDanmakuWriter OpenRaw(string path)
	{
		return RawDanmakuWriter.Open(path, DanmakuFlushPolicy.Default, timeProvider);
	}

	public Task<DanmakuFile> ReadAsync(string path, CancellationToken cancellationToken)
	{
		return DanmakuXmlReader.ReadFileAsync(path, cancellationToken);
	}

	public Task<IReadOnlyList<DanmakuRecord>> RewriteOffsetAsync(string path, TimeSpan offset, CancellationToken cancellationToken)
	{
		return DanmakuOffsetRewriter.RewriteAsync(path, offset, cancellationToken);
	}
}
