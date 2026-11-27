using System.Text.Json;

namespace BilibiliLiveRecordDownLoader.Application.Recording;

internal sealed partial class LiveRecorder(IStreamCandidateApi candidateApi, ILiveStreamOpener opener, IRecordingFileSystem fileSystem, IAppConfigManager configManager, TimeProvider timeProvider, ILogger<LiveRecorder> logger)
{
	public async Task<RecordingAttempt> RecordAsync(long roomId, RecordingProfile profile, LiveRecordingSession liveSession, IRecordingObserver observer, SplitControl split, Func<string?> getFileTitle, CancellationToken cancellationToken)
	{
		AppConfig config = await configManager.GetAsync(cancellationToken);
		(ILiveStreamConnection connection, StreamCandidate candidate, CandidateBatch batch) = await OpenAsync(roomId, profile, config.Cookie is not null, liveSession.CandidatePool, cancellationToken);
		Uri endpoint = connection.Source;

		try
		{
			RecordingStream stream = new(candidate.Format, candidate.Codec, new StreamQuality(candidate.Qn), QualityRestrictions.Evaluate(candidate, batch.Candidates, profile, batch.Request.HasCookie), batch.QualityNames);

			CreateRoomDirectory(RecordingFileLayout.GetRoomDirectory(profile.RecordDirectory, roomId));
			string path = Reserve(timeProvider.GetLocalNow());
			bool isSource = CandidateOrder.IsSource(candidate, batch.Candidates);
			// 查询参数里有用户的 uid 和签名，只记路径
			LogStreamSelected(logger, stream.Format, stream.Codec, stream.Quality.Qn, candidate.Provider, endpoint.Host, endpoint.AbsolutePath, path, isSource);

			if (liveSession.TryUpdateRestriction(stream.Restriction) && stream.Restriction is { } restriction)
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
			string? title = getFileTitle();

			for (int sequence = 0; ; ++sequence)
			{
				string stem = RecordingFileLayout.GetRecordingStem(profile.RecordDirectory, roomId, localTime, title, sequence);

				if (RecordingFileLayout.IsStemAvailable(stem, fileSystem.FileExists) && liveSession.TryReserveStem(stem))
				{
					return RecordingFileLayout.GetRecordingPath(stem, candidate.Format);
				}
			}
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

	private async Task<(ILiveStreamConnection Connection, StreamCandidate Candidate, CandidateBatch Batch)> OpenAsync(long roomId, RecordingProfile profile, bool hasCookie, CandidatePool pool, CancellationToken cancellationToken)
	{
		// FastestResponse 同时打开各个主机，失败回调可能并发
		Lock failureLock = new();
		(StreamCandidate Candidate, Uri Uri, Exception Exception)? lastFailure = null;

		// 主播没在推流时 CDN 返回 404
		bool isEveryFailureNotFound = true;
		CandidateBatch? lastBatch = null;
		CandidateRequest request = CandidateRequest.Create(profile, hasCookie);

		await foreach ((CandidateBatch batch, StreamCandidate candidate) in pool.GetCandidatesAsync(request, ct => RequestCandidatesAsync(roomId, profile, request, ct), cancellationToken))
		{
			// 换了一批说明旧签名地址全部打不开，结果只看新的一批：旧地址 403、新地址 404 是主播没在推流
			if (!ReferenceEquals(batch, lastBatch))
			{
				lastBatch = batch;
				lastFailure = null;
				isEveryFailureNotFound = true;
			}

			if (await opener.OpenAsync(candidate, profile.HostSelection, profile.StreamConnectTimeout, (uri, failure) => OnHostFailed(candidate, uri, failure), cancellationToken) is { } connection)
			{
				return (connection, candidate, batch);
			}
		}

		if (lastFailure is not ({ } failed, { } host, { } error))
		{
			throw new StreamUnavailableException("No live stream endpoint is left to try.", AppLanguage.Current.RecordingNoStreamLeft, isStreamerSilent: false);
		}

		string endpointFailed = AppLanguage.Current.RecordingEndpointFailed.ToString(failed.DisplayName, host.Host, RecordingEnd.GetDisplayText(error));
		throw new StreamUnavailableException($"None of the live stream endpoints could be opened, the last one failed with {failed.Name} {host.Host}: {error.Message}", AppLanguage.Current.RecordingStreamsUnavailable.ToString(endpointFailed), isEveryFailureNotFound);

		void OnHostFailed(StreamCandidate candidate, Uri uri, StreamHostFailure failure)
		{
			pool.MarkFailed(candidate, uri, failure.Kind is StreamHostFailureKind.Rejected);

			if (candidate is StreamCandidate.Variant)
			{
				LogVariantUnavailable(logger, candidate.Name, uri.Host, failure.Exception.Message);
				return;
			}

			lock (failureLock)
			{
				lastFailure = (candidate, uri, failure.Exception);
				isEveryFailureNotFound &= failure.Kind is StreamHostFailureKind.NotFound;
			}

			LogEndpointFailed(logger, failure.Exception, candidate.Name, uri.Host);
		}
	}

	private async Task<CandidateBatch> RequestCandidatesAsync(long roomId, RecordingProfile profile, CandidateRequest request, CancellationToken cancellationToken)
	{
		StreamListing listing = await candidateApi.GetStreamCandidatesAsync(roomId, profile.Quality.Qn, cancellationToken);
		IReadOnlyList<StreamCandidate.Listed> listed = CandidateOrder.Sort(listing.Candidates, profile);

		if (listed is [])
		{
			throw new StreamUnavailableException($"Room {roomId} has no usable stream.", AppLanguage.Current.RecordingNoStreamOffered, isStreamerSilent: true);
		}

		// 接口有低于所选画质的流就去主播放列表找：accept_qn 不一定列出高于原画的档位，不能凭它判断是否受限
		// 匿名时所选画质可能只有一种编码，它打不开时还能试其他编码的同一档；配了 Cookie 也可能已经失效，所以不看是否登录
		IReadOnlyList<StreamCandidate.Variant> variants = profile.Quality != StreamQuality.Default && listed.Any(candidate => candidate.Qn < profile.Quality.Qn)
			? await GetVariantsAsync(roomId, profile, listed, cancellationToken)
			: [];

		if (variants is [])
		{
			return new CandidateBatch(listed, listing.QualityNames, request);
		}

		Dictionary<long, string> qualityNames = new(listing.QualityNames);

		foreach (StreamCandidate.Variant variant in variants)
		{
			if (variant.QualityName is { } name)
			{
				qualityNames.TryAdd(variant.Qn, name);
			}
		}

		// 直播间列表按合并后的名称显示画质，变体的错误提示也用它，两边叫法才一致
		// 选出的变体可能比接口给的流高、低或同一画质，要合起来一起排
		StreamCandidate[] candidates = [.. listed, .. variants.Select(variant => variant with { QualityName = qualityNames.GetValueOrDefault(variant.Qn) })];
		return new CandidateBatch(CandidateOrder.Sort(candidates, profile), qualityNames, request);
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
			return exception is LivePlatformException or TimeoutException or HttpRequestException or IOException or FormatException or JsonException;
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
