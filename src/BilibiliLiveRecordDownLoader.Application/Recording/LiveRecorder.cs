namespace BilibiliLiveRecordDownLoader.Application.Recording;

internal sealed partial class LiveRecorder(IStreamCandidateApi candidateApi, ILiveStreamOpener opener, IRecordingFileSystem fileSystem, TimeProvider timeProvider, ILogger<LiveRecorder> logger)
{
	public async Task<RecordingOutcome> RecordAsync(long roomId, RecordingProfile profile, bool hasCookie, RecordingSession session, IRecordingObserver observer, SplitControl split, Func<string?> getFileTitle, CancellationToken cancellationToken)
	{
		return await OpenAsync(roomId, profile, hasCookie, session.Pool, cancellationToken) switch
		{
			OpenedStream opened => new RecordingOutcome.Recorded(await RecordAsync(opened, roomId, profile, session, observer, split, getFileTitle, cancellationToken)),
			OpenFailure failure => new RecordingOutcome.NotOpened(failure)
		};
	}

	private async Task<RecordingAttempt> RecordAsync(OpenedStream opened, long roomId, RecordingProfile profile, RecordingSession session, IRecordingObserver observer, SplitControl split, Func<string?> getFileTitle, CancellationToken cancellationToken)
	{
		(ILiveStreamConnection connection, StreamCandidate candidate, CandidateBatch batch) = opened;
		Uri endpoint = connection.Source;

		try
		{
			RecordingStream stream = new(candidate.Format, candidate.Codec, new StreamQuality(candidate.Qn), QualityRestrictions.Evaluate(candidate, batch.Candidates, profile, batch.Request.HasCookie), batch.QualityNames);

			CreateRoomDirectory(RecordingFileLayout.GetRoomDirectory(profile.RecordDirectory, roomId));
			string path = Reserve(timeProvider.GetLocalNow());
			bool isSource = CandidateOrder.IsSource(candidate, batch.Candidates);
			// 查询参数里有用户的 uid 和签名，只记路径
			LogStreamSelected(logger, stream.Format, stream.Codec, stream.Quality.Qn, candidate.Provider, endpoint.Host, endpoint.AbsolutePath, path, isSource);

			if (session.TryUpdateRestriction(stream.Restriction) && stream.Restriction is { } restriction)
			{
				LogQualityRestricted(logger, stream.Quality.Qn, restriction.Highest.Qn, Explain(restriction));
			}

			StreamTransferResult result = await connection.RecordAsync(new RecordingTarget(path, Reserve, profile.StreamIdleTimeout), new TransferObserver(observer, stream), split, cancellationToken);
			return new RecordingAttempt(candidate, endpoint, stream.Restriction, result.ActiveDuration, result.End);
		}
		finally
		{
			await connection.DisposeAsync();
		}

		// 同一秒内重连会得到相同的时间戳，不同格式的文件转封装后又会落到同一个 .mp4
		string Reserve(DateTimeOffset startTime)
		{
			DateTimeOffset localTime = TimeZoneInfo.ConvertTime(startTime, timeProvider.LocalTimeZone);
			string stem = RecordingFileLayout.ReserveStem(profile.RecordDirectory, roomId, localTime, getFileTitle(), next => !(RecordingFileLayout.IsStemAvailable(next, fileSystem.FileExists) && session.TryReserveStem(next)));
			return RecordingFileLayout.GetRecordingPath(stem, candidate.Format);
		}
	}

	private void CreateRoomDirectory(string path)
	{
		try
		{
			fileSystem.CreateDirectory(path);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			throw new RecordingWriteException(exception);
		}
	}

	private async Task<OpenResult> OpenAsync(long roomId, RecordingProfile profile, bool hasCookie, CandidatePool pool, CancellationToken cancellationToken)
	{
		CandidateOpenFailures failures = new();
		CandidateRequest request = CandidateRequest.Create(profile, hasCookie);
		bool isNothingOffered = false;

		await foreach ((CandidateBatch batch, StreamCandidate candidate) in pool.GetCandidatesAsync(request, FetchAsync, cancellationToken))
		{
			failures.OnTrying(batch);

			if (await opener.OpenAsync(candidate, profile.HostSelection, profile.StreamConnectTimeout, (uri, failure) => OnHostFailed(candidate, uri, failure), cancellationToken) is { } connection)
			{
				return new OpenedStream(connection, candidate, batch);
			}
		}

		if (isNothingOffered)
		{
			return new OpenFailure($"Room {roomId} has no usable stream.", new RoomProblem.NoStreamOffered(), IsStreamerSilent: true);
		}

		if (failures.Last is not ({ } failed, { } host, { } error))
		{
			return new OpenFailure("No live stream endpoint is left to try.", new RoomProblem.NoStreamLeft(), IsStreamerSilent: false);
		}

		RoomProblem.EndpointFailed endpointFailed = new(failed.ToDto(), host.Host, RecordingEnd.GetFailure(error));
		return new OpenFailure($"None of the live stream endpoints could be opened, the last one failed with {failed.Name} {host.Host}: {error.Message}", new RoomProblem.StreamsUnavailable(endpointFailed), failures.IsStreamerSilent);

		async Task<CandidateBatch?> FetchAsync(CancellationToken ct)
		{
			CandidateBatch? batch = await RequestCandidatesAsync(roomId, profile, request, ct);
			isNothingOffered = batch is null;
			return batch;
		}

		void OnHostFailed(StreamCandidate candidate, Uri uri, StreamHostFailure failure)
		{
			pool.MarkFailed(candidate, uri, failure.Kind is StreamHostFailureKind.Rejected);

			if (candidate is not StreamCandidate.Listed listed)
			{
				LogVariantUnavailable(logger, candidate.Name, uri.Host, failure.Exception.Message);
				return;
			}

			failures.OnHostFailed(listed, uri, failure);
			LogEndpointFailed(logger, failure.Exception, candidate.Name, uri.Host);
		}
	}

	private async Task<CandidateBatch?> RequestCandidatesAsync(long roomId, RecordingProfile profile, CandidateRequest request, CancellationToken cancellationToken)
	{
		StreamListing listing = await candidateApi.GetStreamCandidatesAsync(roomId, profile.Quality.Qn, cancellationToken);

		if (listing.Candidates is [])
		{
			return null;
		}

		IReadOnlyList<StreamCandidate.Variant> variants = MasterPlaylistCandidates.ShouldFetch(profile, listing.Candidates)
			? await GetVariantsAsync(roomId, profile, listing.Candidates, cancellationToken)
			: [];

		return CandidateBatch.Create(listing, variants, profile, request);
	}

	private async Task<IReadOnlyList<StreamCandidate.Variant>> GetVariantsAsync(long roomId, RecordingProfile profile, IReadOnlyList<StreamCandidate.Listed> listed, CancellationToken cancellationToken)
	{
		IReadOnlyList<StreamCandidate.Variant> fetched = await MasterPlaylistCandidates.FetchAsync(TryFetchAsync, profile.Quality, cancellationToken);
		IReadOnlyList<StreamCandidate.Variant> variants = MasterPlaylistCandidates.Select(fetched, listed, profile);

		// 请求失败时已经记过原因
		if (variants is [] && fetched is not [])
		{
			long lowest = listed.Min(static candidate => candidate.Qn);
			LogMasterPlaylistAddsNothing(logger, lowest, profile.Quality.Qn);
		}

		return variants;

		async Task<IReadOnlyList<StreamCandidate.Variant>> TryFetchAsync(long qn, CancellationToken ct)
		{
			try
			{
				return await candidateApi.GetMasterPlaylistVariantsAsync(roomId, qn, ct);
			}
			catch (Exception exception) when (!ct.IsCancellationRequested)
			{
				if (IsRemoteFailure(exception))
				{
					LogMasterPlaylistUnavailable(logger, qn, exception.Message);
				}
				else
				{
					LogMasterPlaylistFailed(logger, exception, qn);
				}

				return [];
			}
		}

		static bool IsRemoteFailure(Exception exception)
		{
			return exception is LivePlatformException or LivePlatformUnavailableException or TimeoutException;
		}
	}

	private static string Explain(QualityRestriction restriction)
	{
		return restriction switch
		{
			QualityRestriction.OtherCodecUnavailable other => string.Create(CultureInfo.InvariantCulture, $"the {other.Codec} stream offers quality {other.Quality.Qn} but could not be opened"),
			QualityRestriction.NotLoggedIn => "not logged in",
			QualityRestriction.LoginMayHaveExpired => "the login may have expired"
		};
	}

	private sealed record OpenedStream(ILiveStreamConnection Connection, StreamCandidate Candidate, CandidateBatch Batch);

	private readonly union OpenResult(OpenedStream, OpenFailure);

	// 连接只管字节，房间还要知道录的是哪路流
	private sealed class TransferObserver(IRecordingObserver observer, RecordingStream stream) : IRecordingTransferObserver
	{
		public void OnStarted(string path, IRecordingTimeline timeline, Task closed)
		{
			observer.OnRecordingStarted(path, stream, timeline, closed);
		}

		public void OnSegmentCompleted(string path)
		{
			observer.OnSegmentCompleted(path);
		}

		public void OnSegmentStarted(string path)
		{
			observer.OnSegmentStarted(path);
		}

		public void OnSpeedChanged(double bytesPerSecond)
		{
			observer.OnSpeedChanged(bytesPerSecond);
		}
	}

	[LoggerMessage(Level = LogLevel.Information, Message = "Recording {Format}/{Codec} at quality {Quality} offered by {Provider} from {Host}{StreamPath} to {Path} (identified as the source stream: {IsSource})")]
	private static partial void LogStreamSelected(ILogger logger, StreamFormat format, StreamCodec codec, long quality, string provider, string host, string streamPath, string path, bool isSource);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Recording at quality {Quality} while {Highest} is available: {Reason}")]
	private static partial void LogQualityRestricted(ILogger logger, long quality, long highest, string reason);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to open {Stream} stream from {Host}")]
	private static partial void LogEndpointFailed(ILogger logger, Exception exception, string stream, string host);

	[LoggerMessage(Level = LogLevel.Information, Message = "The master playlist requested at quality {Quality} is unavailable: {Error}")]
	private static partial void LogMasterPlaylistUnavailable(ILogger logger, long quality, string error);

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read the master playlist requested at quality {Quality}")]
	private static partial void LogMasterPlaylistFailed(ILogger logger, Exception exception, long quality);

	[LoggerMessage(Level = LogLevel.Information, Message = "The master playlist offers no stream from quality {Lowest} to {Quality} besides those from getRoomPlayInfo")]
	private static partial void LogMasterPlaylistAddsNothing(ILogger logger, long lowest, long quality);

	[LoggerMessage(Level = LogLevel.Information, Message = "{Stream} is not available from {Host}: {Error}")]
	private static partial void LogVariantUnavailable(ILogger logger, string stream, string host, string error);
}
