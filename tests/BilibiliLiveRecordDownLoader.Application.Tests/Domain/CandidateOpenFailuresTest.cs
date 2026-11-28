namespace BilibiliLiveRecordDownLoader.Application.Tests.Domain;

public sealed class CandidateOpenFailuresTest
{
	private static readonly StreamCandidate.Listed Candidate = new(StreamProtocol.HttpHls, StreamFormat.Fmp4, StreamCodec.Avc, 10000, [], [new Uri("https://a.test/live/index.m3u8"), new Uri("https://b.test/live/index.m3u8")]);

	private static CandidateBatch Batch()
	{
		return new CandidateBatch([Candidate], new Dictionary<long, string>(), new CandidateRequest(false, default, [], []));
	}

	private static void Fail(CandidateOpenFailures failures, string host, StreamHostFailureKind kind)
	{
		failures.OnHostFailed(Candidate, new Uri($"https://{host}/live/index.m3u8"), new StreamHostFailure(new HttpRequestException(host), kind));
	}

	[Test]
	public async Task NothingFailedIsNotTheStreamerBeingSilentAsync()
	{
		CandidateOpenFailures failures = new();
		failures.OnTrying(Batch());

		using (Assert.Multiple())
		{
			await Assert.That(failures.Last).IsNull();
			await Assert.That(failures.IsStreamerSilent).IsFalse();
		}
	}

	[Test]
	[Arguments(StreamHostFailureKind.NotFound, StreamHostFailureKind.NotFound, true)]
	[Arguments(StreamHostFailureKind.NotFound, StreamHostFailureKind.Rejected, false)]
	[Arguments(StreamHostFailureKind.Other, StreamHostFailureKind.NotFound, false)]
	public async Task StreamerIsSilentOnlyWhenEveryHostOfTheBatchWasNotFoundAsync(StreamHostFailureKind first, StreamHostFailureKind second, bool isSilent)
	{
		CandidateOpenFailures failures = new();
		CandidateBatch batch = Batch();

		failures.OnTrying(batch);
		Fail(failures, "a.test", first);
		failures.OnTrying(batch);
		Fail(failures, "b.test", second);

		using (Assert.Multiple())
		{
			await Assert.That(failures.IsStreamerSilent).IsEqualTo(isSilent);
			await Assert.That(failures.Last?.Endpoint.Host).IsEqualTo("b.test");
			await Assert.That(failures.Last?.Exception.Message).IsEqualTo("b.test");
		}
	}

	[Test]
	public async Task NewBatchOnlyCountsItsOwnFailuresAsync()
	{
		CandidateOpenFailures failures = new();

		failures.OnTrying(Batch());
		Fail(failures, "a.test", StreamHostFailureKind.Rejected);
		failures.OnTrying(Batch());
		bool isClearedByTheNewBatch = failures.Last is null;
		Fail(failures, "b.test", StreamHostFailureKind.NotFound);

		using (Assert.Multiple())
		{
			await Assert.That(isClearedByTheNewBatch).IsTrue();
			await Assert.That(failures.IsStreamerSilent).IsTrue();
		}
	}
}
