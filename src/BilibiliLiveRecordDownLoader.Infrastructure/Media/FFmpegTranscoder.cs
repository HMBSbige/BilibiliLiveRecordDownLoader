using BilibiliLiveRecordDownLoader.Domain.Shared.Media;
using MediaToolkit.FFmpeg;
using MediaToolkit.Flv;
using MediaChapter = MediaToolkit.MediaChapter;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Media;

internal sealed partial class FFmpegTranscoder(FFmpegRunner runner, Func<string, IReadOnlyList<MediaChapter>, CancellationToken, Task> writeChaptersFile, ILogger logger) : IMediaTranscoder
{
	private const string WorkDirectoryPrefix = ".remux-";

	// 目录的修改时间只在增删条目时更新，阈值要远长于一次转封装
	private static readonly TimeSpan StaleWorkDirectoryAge = TimeSpan.FromDays(1);

	public Task RemuxAsync(MediaRemuxRequest request, ITaskProgress progress, CancellationToken cancellationToken)
	{
		return WriteDestinationAsync
		(
			request.Destination,
			output => request switch
			{
				{ RepairFlv: true } => RepairAndRemuxAsync(request.Source, output, progress, cancellationToken),
				{ Chapters: { } chapters } => RemuxWithChaptersAsync(request.Source, chapters, output, progress, cancellationToken),
				{ Chapters: null } => runner.RunAsync(FFmpegArguments.Remux(request.Source, output), progress.CreateFFmpegProgress(), cancellationToken)
			}
		);
	}

	public Task CutAsync(string source, string destination, TimeSpan start, TimeSpan end, ITaskProgress progress, CancellationToken cancellationToken)
	{
		return WriteDestinationAsync(destination, output => runner.RunAsync(FFmpegArguments.Cut(source, output, start, end), progress.CreateFFmpegProgress(end - start), cancellationToken));
	}

	// 拆出的裸流放在输出旁的子目录，文件名才不会和输出撞上；output 在工作目录里，子目录随它一起删除
	private async Task RepairAndRemuxAsync(string source, string output, ITaskProgress progress, CancellationToken cancellationToken)
	{
		FlvExtractResult extracted = await ExtractFlvAsync(source, output + ".streams", progress.CreateProgress(weight: 0.5), cancellationToken);

		IReadOnlyList<string> arguments = extracted switch
		{
			{ VideoPath: { } video, AudioPath: { } audio } => FFmpegArguments.Merge(video, audio, output, extracted.VideoFrameRate),
			{ VideoPath: { } video } => FFmpegArguments.Remux(video, output, extracted.VideoFrameRate),
			{ AudioPath: { } audio } => FFmpegArguments.Remux(audio, output),
			{ VideoPath: null, AudioPath: null } => throw Fail(new MediaFailure.FlvNoSupportedTracks(Path.GetFileName(source)), static message => new InvalidDataException(message))
		};

		await runner.RunAsync(arguments, progress.CreateFFmpegProgress(start: 0.5, weight: 0.5), cancellationToken);
	}

	// MediaToolkit 的异常文案是英文，任务列表显示的是这里换上的原因
	private static async Task<FlvExtractResult> ExtractFlvAsync(string source, string outputDirectory, IProgress<double> progress, CancellationToken cancellationToken)
	{
		try
		{
			return await FlvExtractor.ExtractAsync(source, outputDirectory, progress, cancellationToken);
		}
		catch (InvalidDataException exception)
		{
			throw Fail(new MediaFailure.NotFlvFile(Path.GetFileName(source)), message => new InvalidDataException(message, exception));
		}
		catch (NotSupportedException exception)
		{
			throw Fail(new MediaFailure.FlvRepairUnsupportedCodec(Path.GetFileName(source)), message => new NotSupportedException(message, exception));
		}
	}

	// 章节文件写之前就记下路径，写到一半失败也要删
	private async Task RemuxWithChaptersAsync(string source, IReadOnlyList<RecordingChapter> chapters, string output, ITaskProgress progress, CancellationToken cancellationToken)
	{
		string chaptersFile = Path.Combine(Path.GetTempPath(), $"{Guid.CreateVersion7():N}.ffmetadata");

		try
		{
			IReadOnlyList<string> arguments = await TryWriteChaptersAsync(chaptersFile, chapters, cancellationToken)
				? FFmpegArguments.RemuxWithChapters(source, chaptersFile, output)
				: FFmpegArguments.Remux(source, output);

			await runner.RunAsync(arguments, progress.CreateFFmpegProgress(), cancellationToken);
		}
		finally
		{
			TryDeleteFile(chaptersFile);
		}
	}

	private async Task<bool> TryWriteChaptersAsync(string path, IReadOnlyList<RecordingChapter> chapters, CancellationToken cancellationToken)
	{
		try
		{
			await writeChaptersFile(path, [.. chapters.Select(static chapter => chapter.ToMedia())], cancellationToken);
			return true;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogChaptersFailed(logger, exception, path);
			return false;
		}
	}

	// 写完再改名：别处只按目标路径是否存在来判断，强杀时目标路径上不能留下没写完文件尾的视频
	// 工作目录里沿用目标的文件名，FFmpeg 按扩展名选封装格式
	// FFmpeg 的最后几行输出是界面上唯一的诊断信息，换成本地化文案时要保留
	private async Task WriteDestinationAsync(string destination, Func<string, Task> write)
	{
		string workDirectory = CreateWorkDirectory(destination);

		try
		{
			string output = Path.Combine(workDirectory, Path.GetFileName(destination));
			await write(output);
			File.Move(output, destination, true);
		}
		catch (FFmpegException exception)
		{
			throw Fail(new MediaFailure.FFmpegFailed(exception.ExitCode, exception.LastMessage ?? string.Empty), message => new InvalidOperationException(message, exception));
		}
		finally
		{
			TryDeleteDirectory(workDirectory);
		}
	}

	// 异常的类型和消息照旧；任务列表按附带的原因在显示时生成文本
	private static TException Fail<TException>(MediaFailure failure, Func<string, TException> create) where TException : Exception
	{
		return create(failure.DisplayText).WithMediaFailure(failure);
	}

	// 放在目标所在目录，改名不跨卷；名字带点只在 Unix 上算隐藏，Windows 上要另设属性
	private string CreateWorkDirectory(string destination)
	{
		string parent = Path.GetDirectoryName(Path.GetFullPath(destination)) ?? Path.GetTempPath();
		DeleteStaleWorkDirectories(parent);

		DirectoryInfo directory = Directory.CreateDirectory(Path.Combine(parent, $"{WorkDirectoryPrefix}{Guid.NewGuid():N}"));

		if (OperatingSystem.IsWindows())
		{
			directory.Attributes |= FileAttributes.Hidden;
		}

		return directory.FullName;
	}

	// 强杀或断电时 finally 不会执行；比较的是文件系统记下的时间，所以用系统时钟
	private void DeleteStaleWorkDirectories(string parent)
	{
		DateTime threshold = DateTime.UtcNow - StaleWorkDirectoryAge;

		try
		{
			foreach (DirectoryInfo stale in new DirectoryInfo(parent).EnumerateDirectories($"{WorkDirectoryPrefix}*").Where(directory => directory.LastWriteTimeUtc < threshold))
			{
				TryDeleteDirectory(stale.FullName);
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogStaleWorkDirectoriesUnavailable(logger, exception, parent);
		}
	}

	private void TryDeleteFile(string path)
	{
		try
		{
			File.Delete(path);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogDeleteFailed(logger, exception, path);
		}
	}

	private void TryDeleteDirectory(string path)
	{
		try
		{
			Directory.Delete(path, true);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogDeleteFailed(logger, exception, path);
		}
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to delete {Path}")]
	private static partial void LogDeleteFailed(ILogger logger, Exception exception, string path);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to write {Path}, converting without chapters")]
	private static partial void LogChaptersFailed(ILogger logger, Exception exception, string path);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to look for stale remux work directories in {Path}")]
	private static partial void LogStaleWorkDirectoriesUnavailable(ILogger logger, Exception exception, string path);
}
