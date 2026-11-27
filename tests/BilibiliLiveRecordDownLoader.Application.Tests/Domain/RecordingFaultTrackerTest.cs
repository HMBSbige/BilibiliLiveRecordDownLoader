namespace BilibiliLiveRecordDownLoader.Application.Tests.Domain;

public sealed class RecordingFaultTrackerTest
{
	private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

	[Test]
	public async Task StallIsReportedOnceTheStreamHasNotWorkedForTheThresholdAsync()
	{
		FakeTimeProvider time = new();
		RecordingFaultTracker faults = new(time);

		time.Advance(RecordingFaultTracker.StallThreshold - Tick);
		bool early = faults.TryReportStall();
		time.Advance(Tick);
		bool atThreshold = faults.TryReportStall();

		await Assert.That((early, atThreshold)).IsEqualTo((false, true));
	}

	[Test]
	public async Task StallIsReportedOnlyOnceUntilTheNextRecordingAsync()
	{
		FakeTimeProvider time = new();
		RecordingFaultTracker faults = new(time);
		time.Advance(RecordingFaultTracker.StallThreshold);
		_ = faults.TryReportStall();

		time.Advance(RecordingFaultTracker.StallThreshold);
		bool repeated = faults.TryReportStall();
		faults.OnRecorded();
		time.Advance(RecordingFaultTracker.StallThreshold);
		bool afterRecording = faults.TryReportStall();

		await Assert.That((repeated, afterRecording)).IsEqualTo((false, true));
	}

	[Test]
	public async Task RecordingRestartsTheStallTimerAsync()
	{
		FakeTimeProvider time = new();
		RecordingFaultTracker faults = new(time);
		time.Advance(TimeSpan.FromSeconds(50));

		faults.OnRecorded();
		time.Advance(RecordingFaultTracker.StallThreshold - Tick);
		bool early = faults.TryReportStall();
		time.Advance(Tick);
		bool atThreshold = faults.TryReportStall();

		await Assert.That((early, atThreshold)).IsEqualTo((false, true));
	}

	[Test]
	[Arguments(29, true, DisplayName = "累计不到 30 秒时不算线路通过")]
	[Arguments(30, false, DisplayName = "累计满 30 秒时重新计时")]
	public async Task QuickFailuresRestartTheStallTimerOnceTheyAddUpToTheThresholdAsync(int secondOfTwoFailures, bool isStalled)
	{
		FakeTimeProvider time = new();
		RecordingFaultTracker faults = new(time);
		time.Advance(TimeSpan.FromSeconds(40));

		faults.OnQuickFailure(TimeSpan.FromSeconds(20));
		faults.OnQuickFailure(TimeSpan.FromSeconds(secondOfTwoFailures - 20));
		time.Advance(TimeSpan.FromSeconds(20));

		await Assert.That(faults.TryReportStall()).IsEqualTo(isStalled);
	}

	[Test]
	public async Task QuickFailureDurationStartsOverAfterReachingTheThresholdAsync()
	{
		FakeTimeProvider time = new();
		RecordingFaultTracker faults = new(time);

		faults.OnQuickFailure(RecordingAttempt.QuickFailureThreshold + TimeSpan.FromSeconds(10));
		time.Advance(TimeSpan.FromSeconds(50));
		faults.OnQuickFailure(RecordingAttempt.QuickFailureThreshold - Tick);
		time.Advance(TimeSpan.FromSeconds(10));

		await Assert.That(faults.TryReportStall()).IsTrue();
	}

	[Test]
	public async Task RecordingDiscardsTheAccumulatedQuickFailuresAsync()
	{
		FakeTimeProvider time = new();
		RecordingFaultTracker faults = new(time);

		faults.OnQuickFailure(TimeSpan.FromSeconds(20));
		faults.OnRecorded();
		time.Advance(TimeSpan.FromSeconds(30));
		faults.OnQuickFailure(TimeSpan.FromSeconds(20));
		time.Advance(TimeSpan.FromSeconds(30));

		await Assert.That(faults.TryReportStall()).IsTrue();
	}

	[Test]
	public async Task QuickFailuresDoNotAllowAnotherStallReportAsync()
	{
		FakeTimeProvider time = new();
		RecordingFaultTracker faults = new(time);
		time.Advance(RecordingFaultTracker.StallThreshold);
		_ = faults.TryReportStall();

		faults.OnQuickFailure(RecordingAttempt.QuickFailureThreshold);
		time.Advance(RecordingFaultTracker.StallThreshold);

		await Assert.That(faults.TryReportStall()).IsFalse();
	}

	[Test]
	public async Task SilentStreamerRestartsTheStallTimerWithoutAllowingAnotherReportAsync()
	{
		FakeTimeProvider time = new();
		RecordingFaultTracker faults = new(time);
		time.Advance(TimeSpan.FromSeconds(50));

		faults.OnStreamerSilent();
		time.Advance(RecordingFaultTracker.StallThreshold - Tick);
		bool early = faults.TryReportStall();
		time.Advance(Tick);
		bool atThreshold = faults.TryReportStall();
		faults.OnStreamerSilent();
		time.Advance(RecordingFaultTracker.StallThreshold);
		bool repeated = faults.TryReportStall();

		await Assert.That((early, atThreshold, repeated)).IsEqualTo((false, true, false));
	}

	[Test]
	public async Task WriteFailureIsReportedOnlyOnceUntilTheNextRecordingAsync()
	{
		RecordingFaultTracker faults = new(new FakeTimeProvider());

		bool first = faults.TryReportWriteFailure();
		bool repeated = faults.TryReportWriteFailure();
		faults.OnRecorded();
		bool afterRecording = faults.TryReportWriteFailure();

		await Assert.That((first, repeated, afterRecording)).IsEqualTo((true, false, true));
	}

	[Test]
	[Arguments(1, DisplayName = "第一次写盘失败")]
	[Arguments(2, DisplayName = "已经提醒过的写盘失败")]
	public async Task WriteFailureCountsAsAWorkingStreamAndAllowsAnotherStallReportAsync(int writeFailures)
	{
		FakeTimeProvider time = new();
		RecordingFaultTracker faults = new(time);
		time.Advance(RecordingFaultTracker.StallThreshold);
		_ = faults.TryReportStall();

		for (int i = 0; i < writeFailures; ++i)
		{
			_ = faults.TryReportWriteFailure();
		}

		time.Advance(RecordingFaultTracker.StallThreshold - Tick);
		bool early = faults.TryReportStall();
		time.Advance(Tick);
		bool atThreshold = faults.TryReportStall();

		await Assert.That((early, atThreshold)).IsEqualTo((false, true));
	}
}
