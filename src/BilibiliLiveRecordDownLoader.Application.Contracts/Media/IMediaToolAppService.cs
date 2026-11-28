namespace BilibiliLiveRecordDownLoader.Application.Contracts.Media;

public interface IMediaToolAppService
{
	Task<string?> GetFFmpegVersionAsync(CancellationToken cancellationToken = default);

	// 加入任务队列后就完成，转封装的结果由任务列表给出
	// 源文件不存在、输入输出是同一个文件或路径不合法时抛 UserFriendlyException；找不到 FFmpeg 时抛 InvalidOperationException
	Task QueueRemuxAsync(RemuxInput input, CancellationToken cancellationToken = default);

	// 失败同 QueueRemuxAsync，时间范围无效时也抛 UserFriendlyException
	Task QueueCutAsync(CutInput input, CancellationToken cancellationToken = default);

	// source 不能转封装时为 null
	string? SuggestRemuxDestination(string source);

	string? SuggestCutDestination(string source);
}
