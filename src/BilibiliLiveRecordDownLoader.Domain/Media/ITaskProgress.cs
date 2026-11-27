namespace BilibiliLiveRecordDownLoader.Domain.Media;

// start 和 weight 把一个阶段的 0 到 1 映射到整个任务的进度上
public interface ITaskProgress
{
	IProgress<double> CreateProgress(double start = 0, double weight = 1);

	// 没给 expectedDuration 时用 MediaProgress 报出的 Duration
	IProgress<MediaProgress> CreateMediaProgress(TimeSpan? expectedDuration = null, double start = 0, double weight = 1);
}
