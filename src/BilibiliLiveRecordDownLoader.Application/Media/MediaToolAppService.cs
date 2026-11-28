namespace BilibiliLiveRecordDownLoader.Application.Media;

internal sealed class MediaToolAppService(IMediaProcessor mediaProcessor, IRecordingFileSystem fileSystem, BackgroundTaskAppService backgroundTasks, ILogger<MediaToolAppService> logger) : IMediaToolAppService, IRecordingRemuxQueue
{
	// .mp4 只有本程序录的 fMP4 需要转换，由 GetMp4ConversionPath 识别
	private static readonly HashSet<string> RemuxableExtensions = [with(StringComparer.OrdinalIgnoreCase), ".flv", ".ts", ".mkv", ".m4s", ".mp4"];

	public Task<string?> GetFFmpegVersionAsync(CancellationToken cancellationToken = default)
	{
		return mediaProcessor.GetFFmpegVersionAsync(cancellationToken);
	}

	public Task QueueRemuxAsync(RemuxInput input, CancellationToken cancellationToken = default)
	{
		return EnqueueRemuxAsync(input, cancellationToken);
	}

	internal Task<Task<BackgroundTaskSnapshot>> EnqueueRemuxAsync(RemuxInput input, CancellationToken cancellationToken)
	{
		bool repair = input.Mode is RemuxMode.RepairFlv && Path.GetExtension(input.Source).Equals(".flv", StringComparison.OrdinalIgnoreCase);
		return EnqueueRemuxAsync(new MediaRemuxRequest(input.Source, input.Destination, repair, null), input.DeleteSource, cancellationToken);
	}

	public Task<Task<BackgroundTaskSnapshot>> QueueRemuxAsync(string source, string destination, bool deleteSource, IReadOnlyList<RecordingChapter>? chapters)
	{
		return EnqueueRemuxAsync(new MediaRemuxRequest(source, destination, false, chapters), deleteSource, CancellationToken.None);
	}

	public async Task QueueCutAsync(CutInput input, CancellationToken cancellationToken = default)
	{
		if (input.Start < TimeSpan.Zero || input.End <= input.Start)
		{
			throw new UserFriendlyException(AppLanguage.Current.InvalidTimeRange);
		}

		IMediaTranscoder transcoder = await mediaProcessor.GetTranscoderAsync(cancellationToken);
		EnsureValidPaths(input.Source, input.Destination);

		_ = backgroundTasks.Enqueue
		(
			AppLanguage.Current.TaskCut.ToString(Path.GetFileName(input.Source)),
			FileOperations.GetQueueKey(input.Destination),
			(context, token) => transcoder.CutAsync(input.Source, input.Destination, input.Start, input.End, context, token),
			input.Source,
			input.Destination
		);
	}

	public string? SuggestRemuxDestination(string source)
	{
		if (!RemuxableExtensions.Contains(Path.GetExtension(source)) || RecordingFileLayout.GetMp4ConversionPath(source) is not { } destination)
		{
			return null;
		}

		return FirstAvailable(Numbered(destination).Prepend(destination));
	}

	public string? SuggestCutDestination(string source)
	{
		return string.IsNullOrWhiteSpace(source) ? null : FirstAvailable(Numbered(source));
	}

	private async Task<Task<BackgroundTaskSnapshot>> EnqueueRemuxAsync(MediaRemuxRequest request, bool deleteSource, CancellationToken cancellationToken)
	{
		IMediaTranscoder transcoder = await mediaProcessor.GetTranscoderAsync(cancellationToken);
		EnsureValidPaths(request.Source, request.Destination);

		string fileName = Path.GetFileName(request.Source);
		string title = request.RepairFlv ? AppLanguage.Current.TaskRepairRemux.ToString(fileName) : AppLanguage.Current.TaskRemux.ToString(fileName);

		return backgroundTasks.Enqueue
		(
			title,
			FileOperations.GetQueueKey(request.Destination),
			async (context, token) =>
			{
				await transcoder.RemuxAsync(request, context, token);

				if (deleteSource)
				{
					fileSystem.TryDeleteFile(request.Source, logger);
				}
			},
			request.Source,
			request.Destination
		);
	}

	private string FirstAvailable(IEnumerable<string> candidates)
	{
		IEnumerable<string> pending = backgroundTasks.GetTasks().Where(static task => task.IsActive).Select(static task => task.TargetPath).OfType<string>();
		HashSet<string> reserved = [with(StringComparer.FromComparison(FileOperations.PathComparison)), .. pending.Select(Path.GetFullPath)];

		return candidates.First(candidate => !fileSystem.FileExists(candidate) && !reserved.Contains(Path.GetFullPath(candidate)));
	}

	private static IEnumerable<string> Numbered(string path)
	{
		string withoutExtension = Path.ChangeExtension(path, null);
		string extension = Path.GetExtension(path);

		return Enumerable.InfiniteSequence(1, 1).Select(index => string.Create(CultureInfo.InvariantCulture, $"{withoutExtension}_{index}{extension}"));
	}

	private void EnsureValidPaths(string source, string destination)
	{
		if (!fileSystem.FileExists(source))
		{
			throw new UserFriendlyException(AppLanguage.Current.FileNotFound.ToString(source));
		}

		bool isSamePath;

		try
		{
			isSamePath = FileOperations.IsSamePath(source, destination);
		}
		catch (ArgumentException exception)
		{
			// 输出路径是用户填的，可能含有路径不允许的字符
			throw new UserFriendlyException(exception.Message, exception);
		}

		if (isSamePath)
		{
			throw new UserFriendlyException(AppLanguage.Current.SameInputAndOutput);
		}
	}
}
