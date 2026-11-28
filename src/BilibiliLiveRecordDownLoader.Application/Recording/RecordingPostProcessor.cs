using System.Diagnostics;

namespace BilibiliLiveRecordDownLoader.Application.Recording;

internal sealed partial class RecordingPostProcessor(IDanmakuFileStore danmakuFiles, IDanmakuSubtitleWriter subtitles, IRecordingFileSystem fileSystem, IMp4Converter mp4Converter, IRecordingRemuxQueue remuxQueue, IAppConfigManager configManager, INotificationService notifications, TimeProvider timeProvider, ILogger<RecordingPostProcessor> logger)
{
	private static readonly TimeSpan DanmakuCloseTimeout = TimeSpan.FromMinutes(2);

	// 网络盘断开时卡住的写入常常等到会话超时才以 IO 错误结束；退出时也在等后处理，不能一直等下去
	private static readonly TimeSpan RecordingCloseTimeout = TimeSpan.FromMinutes(2);

	private readonly Lock _lock = new();
	private readonly HashSet<Task> _pending = [];

	// 先取 getContext 再等写盘端关闭和弹幕收尾：按这一段结束时的设置处理
	internal void TrackSegment(string path, Task closed, Task<DanmakuSegment?> danmaku, Func<ValueTask<SegmentContext>> getContext, ILogger roomLogger)
	{
		Track(ProcessSegmentAsync(path, closed, danmaku, getContext, roomLogger));
	}

	internal async Task WhenIdleAsync()
	{
		Task[] pending;

		lock (_lock)
		{
			pending = [.. _pending];
		}

		await Task.WhenAll(pending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
	}

	public async Task ProcessAsync(string path, RecordingProfile profile, string streamer, DanmakuSegment? danmaku, DanmakuProfile danmakuProfile)
	{
		if (await ProcessCoreAsync(path, profile, danmaku, danmakuProfile) is not { } failure)
		{
			return;
		}

		if ((await configManager.GetAsync()).NotifyOnRecordingError)
		{
			notifications.Show(AppLanguage.Current.PostProcessFailed.ToString(streamer), AppLanguage.Current.PostProcessFailedMessage.ToString(Path.GetFileName(path), failure), AppNotificationType.Error);
		}
	}

	private void Track(Task task)
	{
		if (task.IsCompleted)
		{
			return;
		}

		lock (_lock)
		{
			_pending.Add(task);
		}

		_ = task.ContinueWith(completed =>
		{
			lock (_lock)
			{
				_pending.Remove(completed);
			}
		}, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
	}

	private async Task ProcessSegmentAsync(string path, Task closed, Task<DanmakuSegment?> danmaku, Func<ValueTask<SegmentContext>> getContext, ILogger roomLogger)
	{
		try
		{
			SegmentContext context = await getContext();
			DanmakuSegment? segment;

			// 写盘端还开着它时，转封装读不到还没写出的末尾，按大小判断要不要删也不准
			try
			{
				await closed.WaitAsync(RecordingCloseTimeout, timeProvider);
			}
			catch (TimeoutException)
			{
				RoomLog.LogRecordingCloseTimedOut(roomLogger, path);
				return;
			}

			try
			{
				segment = await danmaku.WaitAsync(DanmakuCloseTimeout, timeProvider);
			}
			catch (TimeoutException)
			{
				RoomLog.LogDanmakuCloseTimedOut(roomLogger, path);
				segment = null;
			}

			await ProcessAsync(path, context.Recording, context.GetStreamer(), segment, context.Danmaku);
		}
		catch (Exception exception)
		{
			// 这个任务只被登记等待，没有人读它的结果
			RoomLog.LogSegmentPostProcessFailed(roomLogger, exception, path);
		}
	}

	// 返回失败原因；转封装任务自身的失败已由任务队列记录
	// fMP4 总是原地转成普通 MP4，不需要 FFmpeg，转换和删除原文件的设置只管 FLV 和 TS
	private async Task<string?> ProcessCoreAsync(string path, RecordingProfile profile, DanmakuSegment? danmaku, DanmakuProfile danmakuProfile)
	{
		try
		{
			if (fileSystem.GetFileLength(path) is not { } length)
			{
				return null;
			}

			string stem = RecordingFileLayout.GetStem(path);

			if (!RecordingRetention.IsWorthKeeping(length))
			{
				if (fileSystem.TryDeleteFile(path, logger))
				{
					fileSystem.TryDeleteFile(stem + RecordingFileLayout.DanmakuExtension, logger);
					fileSystem.TryDeleteFile(stem + RecordingFileLayout.SubtitleExtension, logger);
				}

				return null;
			}

			bool isFmp4 = RecordingFileLayout.IsFmp4Recording(path);
			string? destination = isFmp4 || profile.ConvertToMp4 ? RecordingFileLayout.GetMp4ConversionPath(path) : null;
			bool writeChapters = danmakuProfile.WriteChapters && destination is not null;
			IReadOnlyList<RecordingChapter>? chapters = null;

			if (danmaku is { } segment && (danmakuProfile.GenerateSubtitle || writeChapters) && await ReadDanmakuAsync(segment.Path) is { } records)
			{
				if (danmakuProfile.GenerateSubtitle)
				{
					await WriteSubtitleAsync(stem + RecordingFileLayout.SubtitleExtension, records, segment.Resolution, danmakuProfile.ShowPaidMessagesInSubtitle);
				}

				if (writeChapters)
				{
					string liveTitle = records.Source is DanmakuFileSource.Native { Header.Title: { Length: > 0 } title } ? title : Path.GetFileNameWithoutExtension(stem);
					chapters = BuildChapters(liveTitle, records, segment.Duration);
				}
			}

			if (isFmp4 && destination is not null)
			{
				return await ConvertInPlaceAsync(path, destination, chapters ?? []);
			}

			if (destination is null)
			{
				return null;
			}

			Task<BackgroundTaskSnapshot> remux = await remuxQueue.QueueRemuxAsync(path, destination, profile.DeleteAfterConvert, chapters);
			return await remux is { Status: BackgroundTaskStatus.Failed } failed ? failed.Failure?.DisplayText ?? string.Empty : null;
		}
		catch (Exception exception)
		{
			LogPostProcessFailed(logger, exception, path);
			return exception.Message;
		}
	}

	private async Task<DanmakuFile?> ReadDanmakuAsync(string path)
	{
		try
		{
			return await danmakuFiles.ReadAsync(path, CancellationToken.None);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
		{
			LogDanmakuUnreadable(logger, exception, path);
			return null;
		}
	}

	private async Task WriteSubtitleAsync(string path, DanmakuFile danmaku, VideoResolution? resolution, bool showPaidMessages)
	{
		try
		{
			await subtitles.WriteAsync(path, danmaku.Records, resolution, showPaidMessages ? DanmakuTexts.SubtitleLabels : null);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogSubtitleFailed(logger, exception, path);
		}
	}

	// 转换后的文件已经能正常播放，改不了名也不算失败
	private async Task<string?> ConvertInPlaceAsync(string path, string destination, IReadOnlyList<RecordingChapter> chapters)
	{
		Mp4ConversionResult result = await mp4Converter.ConvertToMp4InPlaceAsync(path, chapters);

		switch (result)
		{
			case Mp4ConversionResult.Rejected { Reason: var reason }:
				LogInPlaceConversionRejected(logger, path, reason);
				return AppLanguage.Current.InPlaceConversionRejected.ToString(reason);
			case Mp4ConversionResult.AlreadyPlain:
				return null;
			case Mp4ConversionResult.Converted { WrittenBytes: var written, DroppedSamples: var dropped, RetimedSamples: var retimed }:
				LogInPlaceConversionDone(logger, path, written, dropped, retimed);
				break;
			default:
				throw new UnreachableException();
		}

		try
		{
			fileSystem.MoveFile(path, destination);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogRenameFailed(logger, exception, path, destination);
		}

		return null;
	}

	// duration 来自时间轴，不按最后一条弹幕推，免得最后一章结束在视频结束之前
	private static IReadOnlyList<RecordingChapter> BuildChapters(string liveTitle, DanmakuFile danmaku, TimeSpan? duration)
	{
		IReadOnlyList<DanmakuHighlight> highlights = DanmakuHighlightDetector.Detect(danmaku.Records, duration);
		return DanmakuChapterBuilder.Build(liveTitle, danmaku.Records, highlights, duration, DanmakuTexts.ChapterNames);
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to post-process {Path}")]
	private static partial void LogPostProcessFailed(ILogger logger, Exception exception, string path);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read {Path}, converting without subtitles or chapters")]
	private static partial void LogDanmakuUnreadable(ILogger logger, Exception exception, string path);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to write {Path}")]
	private static partial void LogSubtitleFailed(ILogger logger, Exception exception, string path);

	[LoggerMessage(Level = LogLevel.Information, Message = "Converted {Path} into a regular MP4 in place, writing {Bytes} bytes, dropping {Dropped} samples and retiming {Retimed} samples that went back in time")]
	private static partial void LogInPlaceConversionDone(ILogger logger, string path, long bytes, long dropped, long retimed);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Left {Path} as fragmented MP4: {Reason}")]
	private static partial void LogInPlaceConversionRejected(ILogger logger, string path, string reason);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to rename {Path} to {Destination}, keeping the recorded name")]
	private static partial void LogRenameFailed(ILogger logger, Exception exception, string path, string destination);

	// 写到传进来的房间 logger：日志归在房间名下并带着房间号
	private static partial class RoomLog
	{
		[LoggerMessage(Level = LogLevel.Error, Message = "Failed to post-process {Path}")]
		public static partial void LogSegmentPostProcessFailed(ILogger logger, Exception exception, string path);

		[LoggerMessage(Level = LogLevel.Warning, Message = "{Path} is still being written, leaving it without post-processing")]
		public static partial void LogRecordingCloseTimedOut(ILogger logger, string path);

		[LoggerMessage(Level = LogLevel.Warning, Message = "The danmaku file of {Path} is still being written, post-processing it without danmaku")]
		public static partial void LogDanmakuCloseTimedOut(ILogger logger, string path);
	}
}
