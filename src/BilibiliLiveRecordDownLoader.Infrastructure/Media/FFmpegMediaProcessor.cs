using MediaToolkit.FFmpeg;
using MediaToolkit.Hybrid;
using MediaChapter = MediaToolkit.MediaChapter;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Media;

internal sealed class FFmpegMediaProcessor(IAppConfigManager configManager, ILogger<FFmpegMediaProcessor> logger) : IMediaProcessor
{
	private readonly FFmpegProvider _ffmpegProvider = new(configManager);

	internal Func<string, IReadOnlyList<MediaChapter>, CancellationToken, Task> WriteChaptersFile { get; init; } = FFmpegMetadata.WriteChaptersFileAsync;

	public async Task<string?> GetFFmpegVersionAsync(CancellationToken cancellationToken)
	{
		FFmpegRunner? runner = await _ffmpegProvider.GetRunnerAsync(cancellationToken);

		return runner is null ? null : await runner.GetVersionAsync(cancellationToken);
	}

	public async Task<IMediaTranscoder> GetTranscoderAsync(CancellationToken cancellationToken)
	{
		return new FFmpegTranscoder(await _ffmpegProvider.GetRequiredRunnerAsync(cancellationToken), WriteChaptersFile, logger);
	}

	// 要读遍所有 moof，长录像在机械硬盘上要一会儿，不占用调用方的线程
	public async Task<Mp4ConversionResult> ConvertToMp4InPlaceAsync(string path, IReadOnlyList<RecordingChapter> chapters)
	{
		MediaChapter[] mediaChapters = [.. chapters.Select(static chapter => chapter.ToMedia())];
		HybridConversionResult result = await Task.Run(() => HybridMp4Converter.Convert(path, mediaChapters));
		return result.ToDomain();
	}

	public async Task<VideoResolution?> ReadResolutionAsync(string path, CancellationToken cancellationToken)
	{
		return await MediaToolkit.VideoResolutionProbe.ReadAsync(path, cancellationToken) is { } resolution ? resolution.ToDomain() : null;
	}
}
