namespace BilibiliLiveRecordDownLoader.Domain.Media;

// 先写到目标旁的工作目录，成功后才改名到目标路径；失败时抛出的异常消息直接显示在任务列表里
public interface IMediaTranscoder
{
	Task RemuxAsync(MediaRemuxRequest request, ITaskProgress progress, CancellationToken cancellationToken);

	Task CutAsync(string source, string destination, TimeSpan start, TimeSpan end, ITaskProgress progress, CancellationToken cancellationToken);
}
