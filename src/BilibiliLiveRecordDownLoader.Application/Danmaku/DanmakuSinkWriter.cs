using System.Diagnostics;

namespace BilibiliLiveRecordDownLoader.Application.Danmaku;

/// <summary>
/// 把记录写进打开的弹幕文件：跟着视频的文件先压着，等画面追上或段关闭再写；写失败的文件不再写
/// 只由房间的弹幕写入者调用，不加锁
/// </summary>
internal sealed partial class DanmakuSinkWriter(ILogger logger)
{
	// 跟着视频的位置从最后到达的画面往后推，可能推过这一段最后一帧，先压着等画面追上或段关闭
	public async Task WriteAsync(DanmakuSink sink, DanmakuRecord record, CancellationToken cancellationToken)
	{
		if (sink.IsFailed)
		{
			return;
		}

		switch (sink)
		{
			case DanmakuSink.Text:
			{
				await WriteNowAsync(sink, record, cancellationToken);
				break;
			}
			case DanmakuSink.Video video:
			{
				video.Ahead.Add(record);
				await ReleaseAsync(video, null, cancellationToken);
				break;
			}
			default:
			{
				throw new UnreachableException();
			}
		}
	}

	// end 为 null 时按这一段目前的时长，读不到时长时全部写出
	public async Task ReleaseAsync(DanmakuSink.Video sink, TimeSpan? end, CancellationToken cancellationToken)
	{
		// 前一段还没关时它的末尾可能还要接过来，先不写
		if (sink.Ahead.Count is 0 || end is null && sink.Run.HasOpenSinkBefore(sink))
		{
			return;
		}

		TimeSpan? limit = end ?? sink.GetDuration();
		int count = DanmakuSegmentTiming.CountWritable(sink.Ahead, sink.Profile.Offset, limit);

		// 中途抛出时也要移出，否则已交给写入器的记录在关闭这一段时会再写一遍
		try
		{
			for (int i = 0; i < count; ++i)
			{
				await WriteNowAsync(sink, sink.Ahead[i], cancellationToken);
			}
		}
		finally
		{
			sink.Ahead.RemoveRange(0, count);
		}
	}

	public async Task FlushIfDueAsync(DanmakuSink sink, CancellationToken cancellationToken)
	{
		await GuardAsync(sink, sink.Writer.FlushIfDueAsync(cancellationToken));
	}

	// end 为 null 时到这个文件已知的末尾
	public async Task CloseGapAsync(DanmakuSink sink, TimeSpan? end, CancellationToken cancellationToken)
	{
		if (sink.GapStart is not { } start)
		{
			return;
		}

		sink.GapStart = null;
		TimeSpan finish = end ?? sink switch
		{
			DanmakuSink.Video video => DanmakuSegmentTiming.GetGapEnd(video.GetDuration(), video.Profile.Offset, sink.LastTime),
			DanmakuSink.Text => sink.LastTime
		};

		if (finish > start)
		{
			await WriteAsync(sink, new DanmakuRecord.Gap(start, finish), cancellationToken);
		}
	}

	// 写不进或关不上时返回 false
	public async Task<bool> CloseAsync(DanmakuSink sink, TimeSpan? duration)
	{
		try
		{
			if (sink is DanmakuSink.Video video)
			{
				// 读不到时长时全部写出，剩下的都在这一段末尾之后，换算成下一段的时间
				TimeSpan end = duration ?? TimeSpan.MaxValue;
				await ReleaseAsync(video, end, CancellationToken.None);
				video.Run.Spill.AddRange(video.Ahead.Select(record => DanmakuSegmentTiming.ToNextSegment(record, end)));
				video.Ahead.Clear();
			}

			if (sink.GapStart is not null && !sink.IsFailed)
			{
				await CloseGapAsync(sink, duration is { } end ? sink.FromFileTime(end) : null, CancellationToken.None);

				if (sink is DanmakuSink.Video gapped)
				{
					await ReleaseAsync(gapped, TimeSpan.MaxValue, CancellationToken.None);
				}
			}

			await sink.Writer.DisposeAsync();
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			if (!sink.IsFailed)
			{
				LogWriteFailed(logger, exception, sink.Path);
			}

			return false;
		}

		return true;
	}

	private async Task WriteNowAsync(DanmakuSink sink, DanmakuRecord record, CancellationToken cancellationToken)
	{
		if (sink.IsFailed)
		{
			return;
		}

		sink.LastTime = record.Time > sink.LastTime ? record.Time : sink.LastTime;
		await GuardAsync(sink, sink.Writer.WriteAsync(record, cancellationToken));
	}

	// 失败后不再写这个文件，但待写内容留着，关闭时从原位置重写，让文件尽量以 </i> 结尾
	private async Task GuardAsync(DanmakuSink sink, ValueTask write)
	{
		try
		{
			await write;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			sink.IsFailed = true;
			LogWriteFailed(logger, exception, sink.Path);
		}
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to write {Path}, danmaku are no longer recorded to it")]
	private static partial void LogWriteFailed(ILogger logger, Exception exception, string path);
}
