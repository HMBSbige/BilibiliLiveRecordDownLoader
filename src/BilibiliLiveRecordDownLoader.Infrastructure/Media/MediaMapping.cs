using MediaToolkit.FFmpeg;
using MediaToolkit.Hybrid;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Media;

internal static class MediaMapping
{
	extension(MediaToolkit.VideoResolution resolution)
	{
		public VideoResolution ToDomain()
		{
			return new VideoResolution(resolution.Width, resolution.Height);
		}
	}

	extension(RecordingChapter chapter)
	{
		public MediaToolkit.MediaChapter ToMedia()
		{
			return new MediaToolkit.MediaChapter(chapter.Start, chapter.End, chapter.Title);
		}
	}

	extension(HybridConversionResult result)
	{
		public Mp4ConversionResult ToDomain()
		{
			return result switch
			{
				HybridConversionResult.Converted converted => new Mp4ConversionResult.Converted(converted.WrittenBytes, converted.DroppedSamples, converted.RetimedSamples),
				HybridConversionResult.AlreadyPlain => new Mp4ConversionResult.AlreadyPlain(),
				HybridConversionResult.Rejected rejected => new Mp4ConversionResult.Rejected(rejected.Reason)
			};
		}
	}

	extension(ITaskProgress progress)
	{
		public IProgress<FFmpegProgress> CreateFFmpegProgress(TimeSpan? expectedDuration = null, double start = 0, double weight = 1)
		{
			return new FFmpegProgressAdapter(progress.CreateMediaProgress(expectedDuration, start, weight));
		}
	}

	private sealed class FFmpegProgressAdapter(IProgress<MediaProgress> target) : IProgress<FFmpegProgress>
	{
		public void Report(FFmpegProgress value)
		{
			target.Report(new MediaProgress(value.Duration, value.Position));
		}
	}
}
