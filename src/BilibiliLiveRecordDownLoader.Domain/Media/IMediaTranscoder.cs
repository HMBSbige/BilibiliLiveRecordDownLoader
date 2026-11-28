namespace BilibiliLiveRecordDownLoader.Domain.Media;

// 先写到目标旁的工作目录，成功后才改名到目标路径；失败时任务列表按异常附带的 MediaFailure 生成文本，没有附带的显示异常消息
public interface IMediaTranscoder
{
	Task RemuxAsync(MediaRemuxRequest request, ITaskProgress progress, CancellationToken cancellationToken);

	Task CutAsync(string source, string destination, TimeSpan start, TimeSpan end, ITaskProgress progress, CancellationToken cancellationToken);
}
