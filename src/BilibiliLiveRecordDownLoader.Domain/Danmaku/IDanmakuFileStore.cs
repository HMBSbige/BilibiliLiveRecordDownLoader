namespace BilibiliLiveRecordDownLoader.Domain.Danmaku;

public interface IDanmakuFileStore
{
	// 文件已存在时失败；写不出文件头时不留下文件
	Task<IDanmakuWriter> CreateAsync(string path, DanmakuFileHeader header, CancellationToken cancellationToken);

	// 文件已存在时接着写
	IRawDanmakuWriter OpenRaw(string path);

	// 文件被截断或中途出错时不抛异常，返回出错前读到的部分
	Task<DanmakuFile> ReadAsync(string path, CancellationToken cancellationToken);

	// 只能改写本程序写的文件，否则抛 InvalidDataException；返回写进文件的记录，和改写后读回的相同
	Task<IReadOnlyList<DanmakuRecord>> RewriteOffsetAsync(string path, TimeSpan offset, CancellationToken cancellationToken);
}
