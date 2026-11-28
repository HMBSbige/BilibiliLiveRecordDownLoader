using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using BilibiliLiveRecordDownLoader.Domain.Shared.Media;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Application;

public sealed class BackgroundTaskAppServiceTest
{
	private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(10);

	[Test]
	public async Task TasksInSameQueueRunOneAtATimeInOrderAsync()
	{
		BackgroundTaskAppService service = CreateService();
		TaskCompletionSource firstStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
		TaskCompletionSource releaseFirst = new(TaskCreationOptions.RunContinuationsAsynchronously);
		List<string> started = [];

		_ = service.Enqueue(BackgroundTaskKind.Remux, "first", "C:", async (_, cancellationToken) =>
		{
			lock (started)
			{
				started.Add("first");
			}

			firstStarted.SetResult();
			await releaseFirst.Task.WaitAsync(cancellationToken);
		});
		(Guid secondId, Task<BackgroundTaskSnapshot> second) = Start(service, "second", "c:", (_, _) =>
		{
			lock (started)
			{
				started.Add("second");
			}

			return Task.CompletedTask;
		});

		await firstStarted.Task.WaitAsync(WaitTimeout);
		await Assert.That(Status(service, secondId)).IsEqualTo(BackgroundTaskStatus.Queued);

		releaseFirst.SetResult();
		await second.WaitAsync(WaitTimeout);

		await Assert.That(started).IsEquivalentTo(["first", "second"], CollectionOrdering.Matching);
		await Assert.That(service.HasActiveTasks).IsFalse();
	}

	[Test]
	public async Task TasksInDifferentQueuesRunConcurrentlyAsync()
	{
		BackgroundTaskAppService service = CreateService();
		TaskCompletionSource onC = new(TaskCreationOptions.RunContinuationsAsynchronously);
		TaskCompletionSource onD = new(TaskCreationOptions.RunContinuationsAsynchronously);

		BackgroundTaskSnapshot[] finished = await Task.WhenAll(service.Enqueue(BackgroundTaskKind.Remux, "c", "C:", Meet(onC, onD)), service.Enqueue(BackgroundTaskKind.Remux, "d", "D:", Meet(onD, onC))).WaitAsync(WaitTimeout);

		await Assert.That(finished.Select(static snapshot => snapshot.Status)).All(static status => status is BackgroundTaskStatus.Completed);

		static Func<BackgroundTaskContext, CancellationToken, Task> Meet(TaskCompletionSource arrived, TaskCompletionSource other)
		{
			return (_, cancellationToken) =>
			{
				arrived.SetResult();
				return other.Task.WaitAsync(cancellationToken);
			};
		}
	}

	[Test]
	public async Task CancelStopsRunningAndQueuedTasksAsync()
	{
		BackgroundTaskAppService service = CreateService();
		TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);

		(Guid runningId, Task<BackgroundTaskSnapshot> running) = Start(service, "running", "q", async (_, cancellationToken) =>
		{
			started.SetResult();
			await Task.Delay(Timeout.Infinite, cancellationToken);
		});
		(Guid queuedId, Task<BackgroundTaskSnapshot> queued) = Start(service, "queued", "q", static (_, _) => Task.CompletedTask);

		await started.Task.WaitAsync(WaitTimeout);
		service.Cancel(queuedId);
		BackgroundTaskSnapshot canceled = await queued.WaitAsync(WaitTimeout);
		BackgroundTaskStatus stillRunning = Status(service, runningId);
		await service.StopAsync();

		await Assert.That((canceled.Status, stillRunning, (await running).Status)).IsEqualTo((BackgroundTaskStatus.Canceled, BackgroundTaskStatus.Running, BackgroundTaskStatus.Canceled));
	}

	[Test]
	public async Task TasksQueuedAfterStopAreCanceledWithoutRunningAsync()
	{
		BackgroundTaskAppService service = CreateService();
		bool ran = false;

		await service.StopAsync();
		BackgroundTaskSnapshot late = await service.Enqueue(BackgroundTaskKind.Remux, "late", "q", (_, _) =>
		{
			ran = true;
			return Task.CompletedTask;
		}).WaitAsync(WaitTimeout);

		await Assert.That((late.Status, ran, service.HasActiveTasks)).IsEqualTo((BackgroundTaskStatus.Canceled, false, false));
	}

	[Test]
	public async Task ProgressIsClampedAndCompletionReportsFullProgressAsync()
	{
		BackgroundTaskAppService service = CreateService();
		TaskCompletionSource reported = new(TaskCreationOptions.RunContinuationsAsynchronously);
		TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

		(Guid id, Task<BackgroundTaskSnapshot> completion) = Start(service, "task", "q", async (context, cancellationToken) =>
		{
			context.CreateProgress().Report(1.5);
			reported.SetResult();
			await release.Task.WaitAsync(cancellationToken);
		});

		await reported.Task.WaitAsync(WaitTimeout);
		double? running = Snapshot(service, id).Progress;
		release.SetResult();

		await Assert.That((running, (await completion.WaitAsync(WaitTimeout)).Progress)).IsEqualTo((1d, 1d));
	}

	[Test]
	public async Task RemoveFinishedKeepsActiveTasksAsync()
	{
		BackgroundTaskAppService service = CreateService();
		TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
		TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

		await service.Enqueue(BackgroundTaskKind.Remux, "done", "a", static (_, _) => Task.CompletedTask).WaitAsync(WaitTimeout);
		(Guid active, Task<BackgroundTaskSnapshot> completion) = Start(service, "active", "b", async (_, cancellationToken) =>
		{
			started.SetResult();
			await release.Task.WaitAsync(cancellationToken);
		});

		await started.Task.WaitAsync(WaitTimeout);
		long version = service.Version;

		service.RemoveFinished();

		await Assert.That(service.GetTasks().Select(static task => task.Id)).IsEquivalentTo([active], CollectionOrdering.Matching);
		await Assert.That(service.Version).IsGreaterThan(version);

		release.SetResult();
		await completion.WaitAsync(WaitTimeout);
	}

	[Test]
	public async Task StopWaitsForTasksEnqueuedConcurrentlyAsync()
	{
		for (int round = 0; round < 200; round++)
		{
			BackgroundTaskAppService service = CreateService();
			using Barrier barrier = new(2);

			Task enqueue = Task.Run(() =>
			{
				barrier.SignalAndWait();
				_ = service.Enqueue(BackgroundTaskKind.Remux, "task", "q", static (_, cancellationToken) => Task.Delay(Timeout.Infinite, cancellationToken));
			});
			Task stop = Task.Run(async () =>
			{
				barrier.SignalAndWait();
				await service.StopAsync();
			});

			await Task.WhenAll(enqueue, stop).WaitAsync(WaitTimeout);

			await Assert.That(service.HasActiveTasks).IsFalse();
		}
	}

	[Test]
	public async Task FinishedTasksAreCappedAndFailuresAreKeptLongestAsync()
	{
		BackgroundTaskAppService service = CreateService();

		BackgroundTaskSnapshot failed = await service.Enqueue(BackgroundTaskKind.Remux, "failing", "q", static (_, _) => throw new InvalidOperationException("boom")).WaitAsync(WaitTimeout);
		List<Guid> completed = [];

		for (int i = 0; i < BackgroundTaskAppService.MaxFinishedEntries + 5; i++)
		{
			completed.Add((await service.Enqueue(BackgroundTaskKind.Remux, "done", "q", static (_, _) => Task.CompletedTask).WaitAsync(WaitTimeout)).Id);
		}

		await Assert.That(service.GetTasks().Select(static task => task.Id)).IsEquivalentTo([failed.Id, .. completed.Skip(5)], CollectionOrdering.Matching).Because("加入最后一个任务时它还在排队，结束后要等下次加入才裁剪");
	}

	[Test]
	public async Task FailedTaskIsLoggedWithItsTitleAsync()
	{
		ListLogger logger = new();
		BackgroundTaskAppService service = new(TimeProvider.System, logger);
		InvalidOperationException failure = new("boom");

		await service.Enqueue(BackgroundTaskKind.Cut, "live.flv", "q", (_, _) => Task.FromException(failure)).WaitAsync(WaitTimeout);

		await Assert.That(logger.Entries).IsEquivalentTo([(LogLevel.Error, $"Task {AppLanguage.Current.TaskCut.ToString("live.flv")} failed", (Exception?)failure)], CollectionOrdering.Matching);
	}

	// 异常带着媒体失败的原因时保留原因，任务列表才能在切换语言后重新生成文本
	public static IEnumerable<Func<(Exception Failure, BackgroundTaskFailure Expected)>> FailureCases()
	{
		yield return static () => (new IOException("disk full"), new BackgroundTaskFailure.Other("disk full"));
		yield return static () => (new InvalidDataException("not flv").WithMediaFailure(new MediaFailure.NotFlvFile("live.flv")), new BackgroundTaskFailure.Media(new MediaFailure.NotFlvFile("live.flv")));
	}

	[Test]
	[MethodDataSource(nameof(FailureCases))]
	public async Task FailedTaskKeepsTheReasonOfItsExceptionAsync(Exception failure, BackgroundTaskFailure expected)
	{
		BackgroundTaskAppService service = CreateService();

		BackgroundTaskSnapshot snapshot = await service.Enqueue(BackgroundTaskKind.Remux, "live.flv", "q", (_, _) => Task.FromException(failure)).WaitAsync(WaitTimeout);

		await Assert.That((snapshot.Status, snapshot.Failure)).IsEqualTo((BackgroundTaskStatus.Failed, expected));
	}

	[Test]
	public async Task CallersQueueingFollowUpsWhileTasksAreCanceledDoNotBreakCancelAllAsync()
	{
		BackgroundTaskAppService service = CreateService();
		TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);

		Task<BackgroundTaskSnapshot> running = service.Enqueue(BackgroundTaskKind.Remux, "running", "q", (_, cancellationToken) =>
		{
			TaskCompletionSource canceled = new();
			cancellationToken.Register(() => canceled.TrySetCanceled(cancellationToken));
			started.SetResult();
			return canceled.Task;
		});
		Task<BackgroundTaskSnapshot> followUp = running.ContinueWith(_ => service.Enqueue(BackgroundTaskKind.Remux, "follow-up", "q", static (_, _) => Task.CompletedTask), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).Unwrap();

		await started.Task.WaitAsync(WaitTimeout);
		await Task.Run(service.CancelAll).WaitAsync(WaitTimeout);

		await Assert.That((await followUp.WaitAsync(WaitTimeout)).Status).IsEqualTo(BackgroundTaskStatus.Completed);
	}

	[Test]
	public async Task TasksQueuedFromTheUIThreadDoNotContinueOnItAsync()
	{
		BackgroundTaskAppService service = CreateService();
		TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
		StoppedSynchronizationContext ui = new();

		(Task<BackgroundTaskSnapshot> first, Task<BackgroundTaskSnapshot> second) = ui.Run(() => (service.Enqueue(BackgroundTaskKind.Remux, "first", "q", (_, cancellationToken) => release.Task.WaitAsync(cancellationToken)), service.Enqueue(BackgroundTaskKind.Remux, "second", "q", static (_, _) => Task.CompletedTask)));
		release.SetResult();
		BackgroundTaskSnapshot[] finished = await Task.WhenAll(first, second).WaitAsync(WaitTimeout);

		using (Assert.Multiple())
		{
			await Assert.That(finished.Select(static snapshot => snapshot.Status)).IsEquivalentTo([BackgroundTaskStatus.Completed, BackgroundTaskStatus.Completed]);
			await Assert.That(ui.Posted).IsEqualTo(0);
		}
	}

	[Test]
	public async Task MediaProgressUsesReportedDurationAndWeightAsync()
	{
		List<double?> values = [];
		BackgroundTaskContext context = new((progress, _) => values.Add(progress), TimeProvider.System);
		IProgress<MediaProgress> progress = context.CreateMediaProgress(start: 0.5, weight: 0.5);

		progress.Report(new MediaProgress(TimeSpan.FromSeconds(100), null));
		progress.Report(new MediaProgress(null, TimeSpan.FromSeconds(50)));
		progress.Report(new MediaProgress(null, TimeSpan.FromSeconds(200)));

		await Assert.That(values).IsEquivalentTo((double?[])[null, 0.75, 1], CollectionOrdering.Matching);
	}

	[Test]
	public async Task MediaProgressReportsMediaTimePerElapsedTimeAsSpeedAsync()
	{
		FakeTimeProvider time = new();
		List<double?> speeds = [];
		BackgroundTaskContext context = new((_, speed) => speeds.Add(speed), time);
		IProgress<MediaProgress> progress = context.CreateMediaProgress();

		progress.Report(new MediaProgress(TimeSpan.FromSeconds(100), null));
		time.Advance(TimeSpan.FromSeconds(2));
		progress.Report(new MediaProgress(null, TimeSpan.FromSeconds(50)));

		await Assert.That(speeds).IsEquivalentTo((double?[])[null, 25], CollectionOrdering.Matching);
	}

	private static BackgroundTaskAppService CreateService()
	{
		return new BackgroundTaskAppService(TimeProvider.System, NullLogger<BackgroundTaskAppService>.Instance);
	}

	private static (Guid Id, Task<BackgroundTaskSnapshot> Completion) Start(BackgroundTaskAppService service, string fileName, string queueKey, Func<BackgroundTaskContext, CancellationToken, Task> work)
	{
		Task<BackgroundTaskSnapshot> completion = service.Enqueue(BackgroundTaskKind.Remux, fileName, queueKey, work);
		return (service.GetTasks()[^1].Id, completion);
	}

	private static BackgroundTaskSnapshot Snapshot(BackgroundTaskAppService service, Guid id)
	{
		return service.GetTasks().Single(task => task.Id == id);
	}

	private static BackgroundTaskStatus Status(BackgroundTaskAppService service, Guid id)
	{
		return Snapshot(service, id).Status;
	}

	private sealed class ListLogger : ILogger<BackgroundTaskAppService>
	{
		private readonly ConcurrentQueue<(LogLevel Level, string Message, Exception? Exception)> _entries = new();

		public IReadOnlyCollection<(LogLevel Level, string Message, Exception? Exception)> Entries => _entries;

		public IDisposable? BeginScope<TState>(TState state) where TState : notnull
		{
			return null;
		}

		public bool IsEnabled(LogLevel logLevel)
		{
			return true;
		}

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
		{
			_entries.Enqueue((logLevel, formatter(state, exception), exception));
		}
	}
}
