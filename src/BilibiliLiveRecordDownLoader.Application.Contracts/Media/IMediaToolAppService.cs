namespace BilibiliLiveRecordDownLoader.Application.Contracts.Media;

public interface IMediaToolAppService
{
	Task<string?> GetFFmpegVersionAsync(CancellationToken cancellationToken = default);

	// 加入任务队列后就完成，转封装的结果由任务列表给出
	Task QueueRemuxAsync(RemuxInput input, CancellationToken cancellationToken = default);

	Task QueueCutAsync(CutInput input, CancellationToken cancellationToken = default);

	// source 不能转封装时为 null
	string? SuggestRemuxDestination(string source);

	string? SuggestCutDestination(string source);
}
