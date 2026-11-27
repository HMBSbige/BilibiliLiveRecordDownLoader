using BilibiliLive.Streams;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Recording;

internal sealed class BilibiliLiveStreamOpener(IHttpClientFactory httpClientFactory, TimeProvider timeProvider, ILogger<BilibiliLiveStreamOpener> logger) : ILiveStreamOpener
{
	internal Func<string, Stream> CreateFile { get; init; } = BilibiliLiveStreamConnection.CreateRecordingFile;

	internal TimeSpan DrainTimeout { get; init; } = RecordingWriteBuffer.DrainTimeout;

	internal TimeProvider? DrainTimeProvider { get; init; }

	public async Task<ILiveStreamConnection?> OpenAsync(StreamCandidate candidate, StreamHostSelection selection, TimeSpan connectTimeout, Action<Uri, StreamHostFailure> hostFailed, CancellationToken cancellationToken)
	{
		HttpClient httpClient = httpClientFactory.CreateClient(HttpClientNames.BilibiliStream);
		LiveStreamSession session;

		try
		{
			session = await LiveStreamReader.OpenAsync(httpClient, candidate.ToBilibili(), selection.ToBilibili(), connectTimeout, logger, (uri, exception) => hostFailed(uri, exception.ToStreamHostFailure()), timeProvider, cancellationToken);
		}
		catch (AggregateException) when (!cancellationToken.IsCancellationRequested)
		{
			return null;
		}

		return new BilibiliLiveStreamConnection(session, candidate, CreateFile, DrainTimeout, DrainTimeProvider ?? timeProvider, timeProvider, logger);
	}
}
