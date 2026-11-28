using System.Diagnostics;

namespace BilibiliLiveRecordDownLoader.Application.Danmaku;

/// <summary>
/// 建出和关上房间的弹幕文件：建之前就登记成正在写，关上之后才撤销；新文件开头按连接状态写连接记录或缺口，并打开这次会话的原始消息文件
/// 只由房间的弹幕写入者调用，不加锁；<see cref="IsWriting"/> 可以在其他线程上调用
/// </summary>
internal sealed partial class DanmakuSinkFiles(long roomId, IDanmakuFileStore files, IRecordingFileSystem fileSystem, TimeProvider timeProvider, DanmakuFileConnection fileConnection, RawDanmakuArchive raw, DanmakuSinkWriter sinkWriter, ILogger logger)
{
	private readonly DanmakuOpenFiles _openFiles = new();

	public bool IsWriting(string path)
	{
		return _openFiles.Contains(path);
	}

	public async Task<DanmakuSink.Video?> OpenVideoAsync(DanmakuVideoRun video, string videoPath, DateTimeOffset start, CancellationToken cancellationToken)
	{
		string stem = RecordingFileLayout.GetStem(videoPath);
		DanmakuRunSettings settings = video.Settings;
		DanmakuFileHeader header = video.Run.CreateHeader() with { RecordStartTime = start, Offset = settings.Profile.Offset };
		return await OpenAsync(stem, header, settings, (path, writer) => new DanmakuSink.Video(path, writer, settings.Profile, video, videoPath), cancellationToken);
	}

	// start 是房间决定开始或换文件的时刻，处理到时可能已经过了一会儿；title 是换文件时的新标题
	public async Task<DanmakuSink.Text?> OpenTextAsync(DanmakuRun run, DanmakuRunSettings settings, long start, string? title, CancellationToken cancellationToken)
	{
		DateTimeOffset startTime = timeProvider.GetLocalNow() - timeProvider.GetElapsedTime(start);
		DanmakuFileHeader header = run.CreateHeader();
		header = header with { Title = title ?? header.Title, RecordStartTime = startTime, Offset = TimeSpan.Zero };
		string stem;

		try
		{
			fileSystem.CreateDirectory(RecordingFileLayout.GetRoomDirectory(settings.RecordDirectory, roomId));
			stem = RecordingFileLayout.ReserveStem(settings.RecordDirectory, roomId, startTime, settings.IncludeTitleInFileName ? header.Title : null, next => !RecordingFileLayout.IsStemAvailable(next, fileSystem.FileExists));
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			LogOpenFailed(logger, exception, RecordingFileLayout.GetRoomDirectory(settings.RecordDirectory, roomId));
			return null;
		}

		return await OpenAsync(stem, header, settings, (path, writer) => new DanmakuSink.Text(path, writer, settings.Profile, start), cancellationToken);
	}

	public async Task<DanmakuSegment?> CloseAsync(DanmakuSink sink, TimeSpan? duration, VideoResolution? resolution)
	{
		try
		{
			if (!await sinkWriter.CloseAsync(sink, duration))
			{
				return null;
			}
		}
		finally
		{
			// 最后几条写完、文件关上之后才能改写偏移
			_openFiles.Remove(sink.Path);
		}

		LogFileFinished(logger, sink.Path, sink.Writer.WrittenCount);
		return new DanmakuSegment(sink.Path, resolution, duration);
	}

	private async Task<TSink?> OpenAsync<TSink>(string stem, DanmakuFileHeader header, DanmakuRunSettings settings, Func<string, IDanmakuWriter, TSink> create, CancellationToken cancellationToken) where TSink : DanmakuSink
	{
		string path = stem + RecordingFileLayout.DanmakuExtension;
		header = header with { Version = AppVersion.Current };
		IDanmakuWriter writer;

		// 文件一建出来就可能被改写偏移，先登记再建
		bool isRegistered = _openFiles.TryAdd(path);

		try
		{
			writer = await files.CreateAsync(path, header, cancellationToken);
		}
		catch (Exception exception)
		{
			if (isRegistered)
			{
				_openFiles.Remove(path);
			}

			if (exception is not (IOException or UnauthorizedAccessException))
			{
				throw;
			}

			LogOpenFailed(logger, exception, path);
			return null;
		}

		LogFileStarted(logger, path);
		TSink sink = create(path, writer);
		sink.Title = header.Title;

		switch (fileConnection.StartOfNewFile())
		{
			case DanmakuFileConnection.FileStart.AwaitingConnection:
			{
				sink.AwaitsConnection = true;
				break;
			}
			case DanmakuFileConnection.FileStart.Connected(var anonymous, var masked):
			{
				await sinkWriter.WriteAsync(sink, new DanmakuRecord.Connection(sink.FromFileTime(TimeSpan.Zero), anonymous, masked), cancellationToken);
				break;
			}
			case DanmakuFileConnection.FileStart.Disconnected:
			{
				sink.GapStart = sink.FromFileTime(TimeSpan.Zero);
				break;
			}
			default:
			{
				throw new UnreachableException();
			}
		}

		await raw.OpenAsync(stem, settings.Profile.SaveRaw, fileConnection);
		return sink;
	}

	[LoggerMessage(Level = LogLevel.Information, Message = "Recording danmaku to {Path}")]
	private static partial void LogFileStarted(ILogger logger, string path);

	[LoggerMessage(Level = LogLevel.Information, Message = "Finished {Path} with {Count} records")]
	private static partial void LogFileFinished(ILogger logger, string path, long count);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to create {Path}")]
	private static partial void LogOpenFailed(ILogger logger, Exception exception, string path);
}
