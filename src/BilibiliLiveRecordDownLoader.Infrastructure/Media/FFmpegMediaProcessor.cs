using MediaToolkit.FFmpeg;
using MediaChapter = MediaToolkit.MediaChapter;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Media;

internal sealed class FFmpegMediaProcessor(IAppConfigManager configManager, ILogger<FFmpegMediaProcessor> logger) : IFFmpegTools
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
}
