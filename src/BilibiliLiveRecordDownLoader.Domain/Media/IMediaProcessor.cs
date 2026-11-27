namespace BilibiliLiveRecordDownLoader.Domain.Media;

public interface IMediaProcessor
{
	// 找不到 FFmpeg 或它不能运行时为 null
	Task<string?> GetFFmpegVersionAsync(CancellationToken cancellationToken);

	// 找不到 FFmpeg 时抛 InvalidOperationException；返回的实例一直用此刻找到的 FFmpeg，排队期间改了设置也不影响已经接受的任务
	Task<IMediaTranscoder> GetTranscoderAsync(CancellationToken cancellationToken);

	// 不需要 FFmpeg；文件被别的程序占着写不了时抛 IOException
	Task<Mp4ConversionResult> ConvertToMp4InPlaceAsync(string path, IReadOnlyList<RecordingChapter> chapters);

	// 读不出尺寸时为 null
	Task<VideoResolution?> ReadResolutionAsync(string path, CancellationToken cancellationToken);
}
