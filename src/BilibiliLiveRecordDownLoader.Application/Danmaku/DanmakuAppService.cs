namespace BilibiliLiveRecordDownLoader.Application.Danmaku;

internal sealed partial class DanmakuAppService(RoomAppService rooms, IDanmakuFileStore files, IDanmakuSubtitleWriter subtitles, IRecordingFileSystem fileSystem, IMediaToolAppService mediaTools, IMediaProcessor mediaProcessor, IBackgroundTaskAppService tasks, IAppConfigManager configManager, ILogger<DanmakuAppService> logger) : IDanmakuAppService
{
	internal const int MaxDensityBins = 2000;

	private const int MinDensityBinSeconds = 5;

	public IDanmakuFeed? TrySubscribe(long roomId)
	{
		return rooms.FindSession(roomId) is { } session ? new Feed(roomId, session.Danmaku.Feed, session.Danmaku.Subscribe()) : null;
	}

	// 解析和 ASS 排版是 CPU 工作，不能让 await 回到调用方的 UI 线程上执行
	public Task<DanmakuFileDto> OpenFileAsync(string path, CancellationToken cancellationToken = default)
	{
		return Task.Run(() => OpenFileCoreAsync(path, cancellationToken), cancellationToken);
	}

	public Task<DanmakuOffsetResult> ChangeOffsetAsync(string path, TimeSpan offset, CancellationToken cancellationToken = default)
	{
		return Task.Run(() => ChangeOffsetCoreAsync(path, offset, cancellationToken), cancellationToken);
	}

	public async Task<string> QueueHighlightExportAsync(string danmakuPath, DanmakuHighlightDto highlight, CancellationToken cancellationToken = default)
	{
		if (FindVideo(danmakuPath) is not { } video)
		{
			throw new UserFriendlyException(AppLanguage.Current.DanmakuVideoNotFound.ToString(Path.GetFileName(danmakuPath)));
		}

		TimeSpan start = highlight.Start - DanmakuConsts.HighlightExportMargin;
		start = start > TimeSpan.Zero ? start : TimeSpan.Zero;
		TimeSpan end = highlight.End + DanmakuConsts.HighlightExportMargin;
		// 排着队的剪辑还没写出文件，也要避开它的输出，否则两段写进同一个文件，后写完的覆盖先写完的
		string[] pending = [.. tasks.GetTasks().Where(static task => task.IsActive).Select(static task => task.TargetPath).OfType<string>()];
		string destination = GetHighlightPath(RecordingFileLayout.GetStem(danmakuPath), video, start, path => fileSystem.FileExists(path) || Array.Exists(pending, target => FileOperations.IsSamePath(target, path)));

		try
		{
			await mediaTools.QueueCutAsync(new CutInput(video, destination, start, end), cancellationToken);
		}
		catch (InvalidOperationException exception)
		{
			// 找不到 FFmpeg；媒体工具页在 FFmpeg 可用时才允许提交，弹幕文件页没有这道检查
			throw new UserFriendlyException(exception.Message, exception);
		}

		return destination;
	}

	// 录制文件的主干不含 .highlight- 后缀，按主干找视频、判断主干是否占用都不会把片段当成录像
	// 主干从弹幕文件取：标题以 _fmp4 结尾时，转封装后的 .mp4 看起来和 fMP4 录制文件一样，从视频路径推不出主干
	internal static string GetHighlightPath(string stem, string video, TimeSpan start, Func<string, bool> isTaken)
	{
		string extension = Path.GetExtension(video);
		string name = string.Create(CultureInfo.InvariantCulture, $@"{stem}.highlight-{(int)start.TotalHours:00}{start.Minutes:00}{start.Seconds:00}");

		for (int sequence = 1; ; ++sequence)
		{
			string path = sequence is 1 ? name + extension : string.Create(CultureInfo.InvariantCulture, $@"{name}-{sequence}{extension}");

			if (!isTaken(path))
			{
				return path;
			}
		}
	}

	private string? FindVideo(string danmakuPath)
	{
		return RecordingFileLayout.GetVideoPaths(RecordingFileLayout.GetStem(danmakuPath)).FirstOrDefault(fileSystem.FileExists);
	}

	private async Task<DanmakuFileDto> OpenFileCoreAsync(string path, CancellationToken cancellationToken)
	{
		DanmakuFile file;

		try
		{
			file = await files.ReadAsync(path, cancellationToken);
		}
		catch (Exception exception) when (IsFileFailure(exception))
		{
			throw DescribeFileFailure(exception, path);
		}

		// 自己的文件录制刚开始、还没有记录时也是弹幕文件
		if (file is { Records.Count: 0, IsComplete: false, Source: DanmakuFileSource.Standard })
		{
			throw new UserFriendlyException(AppLanguage.Current.InvalidDanmakuFile.ToString(path));
		}

		DanmakuFileSourceDto source = file.Source switch
		{
			DanmakuFileSource.Native { Header: var header } => new DanmakuFileSourceDto.Native(header.Streamer, header.Title, header.Offset),
			DanmakuFileSource.Standard => new DanmakuFileSourceDto.Standard()
		};

		DanmakuRecord[] records = [.. file.Records.OrderBy(static record => record.Time)];

		return new DanmakuFileDto
		(
			path,
			source,
			[.. records.Select(DanmakuDtoMapper.ToFileEntry)],
			file.IsComplete,
			ComputeDensity(records),
			[.. DanmakuHighlightDetector.Detect(records).Select(DanmakuDtoMapper.ToDto)],
			FindVideo(path)
		);
	}

	private async Task<DanmakuOffsetResult> ChangeOffsetCoreAsync(string path, TimeSpan offset, CancellationToken cancellationToken)
	{
		// Linux 上替换正在写的文件不会失败，写入者会接着写进已经删除的旧文件
		if (rooms.IsRecordingDanmakuFile(path))
		{
			throw new UserFriendlyException(AppLanguage.Current.DanmakuFileInUse.ToString(path));
		}

		IReadOnlyList<DanmakuRecord> records;

		try
		{
			records = await files.RewriteOffsetAsync(path, ConfigValues.ClampDanmakuOffset(offset), cancellationToken);
		}
		catch (InvalidDataException exception)
		{
			throw new UserFriendlyException(AppLanguage.Current.DanmakuFileNotRewritable, exception);
		}
		catch (Exception exception) when (IsFileFailure(exception))
		{
			throw DescribeFileFailure(exception, path);
		}

		if (FindVideo(path) is null)
		{
			return new DanmakuOffsetResult.Updated(null);
		}

		// 弹幕文件已经替换，中途取消会留下偏移和弹幕文件对不上的字幕
		string subtitle = RecordingFileLayout.GetStem(path) + RecordingFileLayout.SubtitleExtension;
		VideoResolution? resolution = await ReadResolutionAsync(path, CancellationToken.None);
		DanmakuSubtitleLabels? labels = (await configManager.GetAsync(CancellationToken.None)).ShowPaidMessagesInSubtitle ? DanmakuTexts.SubtitleLabels : null;

		try
		{
			await subtitles.WriteAsync(subtitle, records, resolution, labels);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogSubtitleNotWritten(logger, exception, subtitle);
			return new DanmakuOffsetResult.SubtitleNotWritten(subtitle, exception.Message);
		}

		return new DanmakuOffsetResult.Updated(subtitle);
	}

	// 文件可能已被删除、被其他程序独占或没有权限，路径也可能不合法
	private static bool IsFileFailure(Exception exception)
	{
		return exception is IOException or UnauthorizedAccessException or ArgumentException;
	}

	// 系统给的找不到文件的原因没有本地化
	private static UserFriendlyException DescribeFileFailure(Exception exception, string path)
	{
		return new UserFriendlyException(exception is FileNotFoundException ? AppLanguage.Current.FileNotFound.ToString(path) : exception.Message, exception);
	}

	internal static DanmakuDensityDto ComputeDensity(IReadOnlyList<DanmakuRecord> records)
	{
		DanmakuRecord.Comment[] comments = [.. records.OfType<DanmakuRecord.Comment>()];

		if (comments.Length is 0)
		{
			return new DanmakuDensityDto(TimeSpan.FromSeconds(MinDensityBinSeconds), []);
		}

		long last = comments.Max(static comment => comment.Time.Ticks);

		TimeSpan width = TimeSpan.FromSeconds(Math.Max(MinDensityBinSeconds, last / (TimeSpan.TicksPerSecond * MaxDensityBins) + 1));

		int[] counts = new int[(int)(last / width.Ticks) + 1];

		foreach (DanmakuRecord.Comment comment in comments)
		{
			++counts[(int)(comment.Time.Ticks / width.Ticks)];
		}

		return new DanmakuDensityDto(width, counts);
	}

	// 有的视频读不出尺寸，比如缺 moov 的 .mp4，这时同主干的源录像可能还在，接着试下一个
	private async Task<VideoResolution?> ReadResolutionAsync(string danmakuPath, CancellationToken cancellationToken)
	{
		foreach (string video in RecordingFileLayout.GetVideoPaths(RecordingFileLayout.GetStem(danmakuPath)).Where(fileSystem.FileExists))
		{
			try
			{
				if (await mediaProcessor.ReadResolutionAsync(video, cancellationToken) is { } resolution)
				{
					return resolution;
				}
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				LogResolutionUnreadable(logger, exception, video);
			}
		}

		return null;
	}

	private sealed class Feed(long roomId, DanmakuLiveFeed feed, IDisposable subscription) : IDanmakuFeed
	{
		public long RoomId { get; } = roomId;

		public long Version => feed.Version;

		public DanmakuFeedStatus Status => feed.Status;

		public IReadOnlyList<LiveDanmakuEntryDto> GetEntries(long afterSequence)
		{
			return feed.GetEntries(afterSequence);
		}

		public void Dispose()
		{
			subscription.Dispose();
		}
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to write {Path}")]
	private static partial void LogSubtitleNotWritten(ILogger logger, Exception exception, string path);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read the video size of {Path}")]
	private static partial void LogResolutionUnreadable(ILogger logger, Exception exception, string path);
}
