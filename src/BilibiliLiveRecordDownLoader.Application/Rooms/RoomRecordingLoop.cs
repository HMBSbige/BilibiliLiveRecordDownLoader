using System.Diagnostics;

namespace BilibiliLiveRecordDownLoader.Application.Rooms;

// 用房间的记录器写日志，日志的类别和房间号都跟房间的其他日志一样
internal sealed partial class RoomRecordingLoop(IRecordingLoopHost room, RoomSessionServices services, RoomDanmaku danmaku, RoomNotifier notifier, ILogger logger)
{
	public async Task RunAsync(CancellationToken cancellationToken)
	{
		await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
		using IDisposable? scope = logger.BeginRoomScope(room.RoomId);
		using IDisposable diskSpaceWatch = services.DiskSpaceMonitor.Watch();
		RecordingSession recordingSession = new(services.TimeProvider, () => LogVerifiedBatchFailed(logger));
		room.SetLastError(null);

		try
		{
			while (room.ShouldKeepRecording(cancellationToken))
			{
				room.SetConnecting();
				AppConfig config = await services.ConfigManager.GetAsync(cancellationToken);
				RecordingProfile profile = RecordingProfile.Create(config, room.Settings);

				AttemptEnd end;

				try
				{
					RecordingOutcome outcome = await RecordAttemptAsync(config, profile, recordingSession, cancellationToken);

					// 录到了数据时，收尾抛出的异常也当成这次录制的失败处理
					if (outcome is RecordingOutcome.Recorded)
					{
						await HandleAttemptEndAsync(outcome, recordingSession, config, profile, cancellationToken);
						continue;
					}

					end = outcome;
				}
				catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
				{
					throw;
				}
				catch (Exception exception)
				{
					end = exception;
				}

				// 处理打不开流或录制失败时又抛出的意外异常不当成又一次录制失败，交给外层结束这次循环
				await HandleAttemptEndAsync(end, recordingSession, config, profile, cancellationToken);
			}
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			LogRecordingStopped(logger);
		}
		catch (Exception exception)
		{
			LogRecordingLoopFailed(logger, exception);
		}
		finally
		{
			room.OnRecordingLoopEnded();
		}
	}

	private async Task<RecordingOutcome> RecordAttemptAsync(AppConfig config, RecordingProfile profile, RecordingSession recordingSession, CancellationToken cancellationToken)
	{
		SplitControl split = new(() => RecordingSplitPolicy.Create(GetLatestConfig(config), room.Settings), () => GetLatestConfig(config).RemoveFillerData);
		room.SetSplitControl(split);

		try
		{
			return await services.Recorder.RecordAsync(room.RoomId, profile, GetLatestConfig(config).Cookie is not null, recordingSession, room, split, () => GetLatestConfig(config).IncludeTitleInFileName ? room.Title : null, cancellationToken);
		}
		finally
		{
			// 之后的刷新和重连等待都不算在录制，最后一段的后处理和弹幕收尾也不等它们
			room.SetConnecting();

			if (room.TakeRecording() is (var path, var closed))
			{
				services.PostProcessor.TrackSegment(path, closed, danmaku.CompleteSegment(path), room.GetSegmentContextAsync, logger);
			}

			danmaku.OnVideoEnded();
		}
	}

	private async Task HandleAttemptEndAsync(AttemptEnd end, RecordingSession recordingSession, AppConfig config, RecordingProfile profile, CancellationToken cancellationToken)
	{
		// 停止时磁盘卡住，收尾会抛出写盘失败；正好在停止时打不开流也一样。这是要求的停止，不留错误提示
		if (end is not RecordingOutcome.Recorded && cancellationToken.IsCancellationRequested)
		{
			LogStoppedWithError(logger, end is Exception exception ? exception : null);
			throw new OperationCanceledException(cancellationToken);
		}

		// 尽快确认是否已下播：下播造成的断流不算线路故障，拉不到流也可能是已经下播
		bool isRefreshed = await room.TryRefreshAsync(cancellationToken);
		RecordingFaultTracker faults = recordingSession.Faults;

		if (end is RecordingOutcome.Recorded { Attempt: var recorded })
		{
			TrackRecorded(recorded, faults);
		}

		if (!room.ShouldKeepRecording(cancellationToken))
		{
			string reason = end switch
			{
				RecordingOutcome.Recorded { Attempt: var attempt } => attempt.End.Description,
				RecordingOutcome.NotOpened { Failure: var failure } => failure.Description,
				Exception exception => exception.Message
			};
			LogRecordingEnded(logger, reason);
			return;
		}

		TimeSpan delay = profile.StreamReconnectDelay;

		switch (end)
		{
			case RecordingOutcome.Recorded { Attempt: { End: RecordingEnd.WriteFailed { Exception: var writeFailure } } attempt }:
				recordingSession.Pool.OnAttemptEnded(attempt);
				ReportWriteFailure(faults, config, writeFailure);
				LogRecordingFailed(logger, writeFailure, delay);
				await WaitAfterFailureAsync(new RoomProblem.WriteFailed(writeFailure.Failure), delay, cancellationToken);
				break;
			case RecordingOutcome.Recorded { Attempt: { IsQuickFailure: true } attempt }:
				LogAttemptFailed(attempt);
				room.SetLastError(new RoomProblem.EndpointFailed(attempt.Candidate.ToDto(), attempt.Endpoint.Host, attempt.End.Failure));

				// 连上之后等不到数据，而接口照常访问得到、仍是直播中：主播端停了推流
				if (isRefreshed && attempt.End is RecordingEnd.Idle)
				{
					faults.OnStreamerSilent();
				}

				if (recordingSession.Pool.OnAttemptEnded(attempt) is AttemptVerdict.WaitBeforeReconnect)
				{
					LogAllEndpointsFailed(logger, delay);
					ReportStall(faults, config);
					await Task.Delay(delay, services.TimeProvider, cancellationToken);
				}

				break;
			case RecordingOutcome.Recorded { Attempt: var attempt }:
				recordingSession.Pool.OnAttemptEnded(attempt);
				LogRecordingEnded(logger, attempt.End.Description);
				break;
			case RecordingOutcome.NotOpened { Failure: var failure }:
				if (failure.IsStreamerSilent)
				{
					faults.OnStreamerSilent();
				}
				else
				{
					ReportStall(faults, config);
				}

				// 打不开流是预期内的结果，日志只写原因，不附带异常
				LogStreamNotOpened(logger, delay, failure.Description);
				await WaitAfterFailureAsync(failure.Problem, delay, cancellationToken);
				break;
			case RecordingWriteException writeFailure:
				ReportWriteFailure(faults, config, writeFailure);
				LogRecordingFailed(logger, writeFailure, delay);
				await WaitAfterFailureAsync(new RoomProblem.WriteFailed(writeFailure.Failure), delay, cancellationToken);
				break;
			case Exception exception:
				ReportStall(faults, config);
				LogRecordingFailed(logger, exception, delay);
				await WaitAfterFailureAsync(LivePlatformErrors.ToProblem(exception), delay, cancellationToken);
				break;
			default:
				throw new UnreachableException();
		}
	}

	private void TrackRecorded(RecordingAttempt attempt, RecordingFaultTracker faults)
	{
		if (attempt.IsQuickFailure)
		{
			faults.OnQuickFailure(attempt.ActiveDuration);
			return;
		}

		if (attempt.HasDiskWorked)
		{
			faults.OnRecorded();
		}

		room.SetLastError(null);
	}

	private void LogAttemptFailed(RecordingAttempt attempt)
	{
		if (attempt.End is RecordingEnd.Faulted { Exception: var exception })
		{
			LogAttemptFaulted(logger, exception, attempt.Candidate.Name, attempt.Endpoint.Host, attempt.ActiveDuration);
		}
		else
		{
			LogAttemptEnded(logger, attempt.Candidate.Name, attempt.Endpoint.Host, attempt.ActiveDuration, attempt.End.Description);
		}
	}

	private void ReportStall(RecordingFaultTracker faults, AppConfig config)
	{
		if (faults.TryReportStall() && GetLatestConfig(config).NotifyOnRecordingError)
		{
			notifier.ShowRecordingStalled(room.StreamerName);
		}
	}

	private void ReportWriteFailure(RecordingFaultTracker faults, AppConfig config, RecordingWriteException exception)
	{
		if (faults.TryReportWriteFailure() && GetLatestConfig(config).NotifyOnRecordingError)
		{
			notifier.ShowWriteFailed(room.StreamerName, exception);
		}
	}

	// 一次录制可能持续几个小时，期间改的设置要立即生效，不能一直用这一次开始时取到的快照
	private AppConfig GetLatestConfig(AppConfig fallback)
	{
		return services.ConfigManager.LoadedConfig ?? fallback;
	}

	// 调用前先记下失败的日志，错误提示在日志之后才出现
	private async Task WaitAfterFailureAsync(RoomProblem problem, TimeSpan delay, CancellationToken cancellationToken)
	{
		room.SetLastError(problem);
		await Task.Delay(delay, services.TimeProvider, cancellationToken);
	}

	private readonly union AttemptEnd(RecordingOutcome, Exception);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Every stream failed, retrying in {Delay}")]
	private static partial void LogAllEndpointsFailed(ILogger logger, TimeSpan delay);

	[LoggerMessage(Level = LogLevel.Information, Message = "The stream URLs that recorded before stopped working, requesting new ones")]
	private static partial void LogVerifiedBatchFailed(ILogger logger);

	[LoggerMessage(Level = LogLevel.Information, Message = "Recording ended: {Reason}")]
	private static partial void LogRecordingEnded(ILogger logger, string reason);

	[LoggerMessage(Level = LogLevel.Warning, Message = "{Stream} stream from {Host} failed after {Duration} of data")]
	private static partial void LogAttemptFaulted(ILogger logger, Exception exception, string stream, string host, TimeSpan duration);

	[LoggerMessage(Level = LogLevel.Warning, Message = "{Stream} stream from {Host} ended after {Duration} of data ({Reason})")]
	private static partial void LogAttemptEnded(ILogger logger, string stream, string host, TimeSpan duration, string reason);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Recording stopped before the file was finished")]
	private static partial void LogStoppedWithError(ILogger logger, Exception? exception);

	[LoggerMessage(Level = LogLevel.Information, Message = "Recording stopped")]
	private static partial void LogRecordingStopped(ILogger logger);

	[LoggerMessage(Level = LogLevel.Error, Message = "Recording failed, retrying in {Delay}")]
	private static partial void LogRecordingFailed(ILogger logger, Exception exception, TimeSpan delay);

	[LoggerMessage(Level = LogLevel.Error, Message = "Recording failed, retrying in {Delay}: {Reason}")]
	private static partial void LogStreamNotOpened(ILogger logger, TimeSpan delay, string reason);

	// 仍在直播且开着录制时，循环结束后会立即重新开始
	[LoggerMessage(Level = LogLevel.Error, Message = "The recording loop failed unexpectedly")]
	private static partial void LogRecordingLoopFailed(ILogger logger, Exception exception);
}
