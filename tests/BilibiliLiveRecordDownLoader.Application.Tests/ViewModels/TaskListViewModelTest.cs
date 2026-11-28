using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using BilibiliLiveRecordDownLoader.Domain.Shared.Media;
using BilibiliLiveRecordDownLoader.ViewModels.Dialogs;
using BilibiliLiveRecordDownLoader.ViewModels.Tasks;
using ReactiveUI.Primitives;
using System.Globalization;
using System.Windows.Input;

namespace BilibiliLiveRecordDownLoader.Application.Tests.ViewModels;

public sealed class TaskListViewModelTest
{
	private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
	private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");

	[Test]
	public async Task TasksFollowTheSnapshotsAsync()
	{
		BackgroundTaskSnapshot running = Snapshot("a", BackgroundTaskStatus.Running);
		BackgroundTaskSnapshot queued = Snapshot("b", BackgroundTaskStatus.Queued);
		BackgroundTaskSnapshot added = Snapshot("c", BackgroundTaskStatus.Queued);
		FakeTasks tasks = new([running, queued]);
		using TaskListViewModel viewModel = new(tasks, new DialogHostViewModel(), new PlatformStub());
		viewModel.Refresh();
		TaskItemViewModel first = viewModel.Tasks[0];
		bool wasActive = viewModel.HasActiveTasks;

		tasks.Set([running with { Status = BackgroundTaskStatus.Completed, Progress = 1 }, added]);
		viewModel.Refresh();

		using (Assert.Multiple())
		{
			await Assert.That(wasActive).IsTrue();
			await Assert.That(viewModel.Tasks.Select(static task => task.Title)).IsEquivalentTo([AppLanguage.Current.TaskRemux.ToString("a"), AppLanguage.Current.TaskRemux.ToString("c")], CollectionOrdering.Matching);
			await Assert.That(viewModel.Tasks[0]).IsSameReferenceAs(first);
			await Assert.That(first.Status).IsEqualTo(BackgroundTaskStatus.Completed);
			await Assert.That((viewModel.HasTasks, viewModel.HasActiveTasks, viewModel.HasFinishedTasks)).IsEqualTo((true, true, true));
		}
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task CancellingAllTasksWaitsForTheConfirmationAsync(bool confirmed, CancellationToken cancellationToken)
	{
		FakeTasks tasks = new([Snapshot("a", BackgroundTaskStatus.Running)]) { HasActiveTasks = true };
		using DialogHostViewModel dialogs = new();
		using TaskListViewModel viewModel = new(tasks, dialogs, new PlatformStub());
		viewModel.Refresh();
		Task<DialogViewModel?> confirmation = dialogs.WhenChanged(static dialogs => dialogs.Current).Keep(static dialog => dialog is ConfirmDialogViewModel).FirstAsync(cancellationToken);

		Task cancelling = viewModel.CancelAllTasksCommand.Execute().ToTask(cancellationToken);
		DialogViewModel? dialog = await confirmation;
		int cancelledBeforeAnswer = tasks.CancelAllCount;

		if (confirmed && dialog is ConfirmDialogViewModel confirm)
		{
			((ICommand)confirm.ConfirmCommand).Execute(null);
		}
		else
		{
			dialog?.Dismiss();
		}

		await cancelling;

		await Assert.That((cancelledBeforeAnswer, tasks.CancelAllCount)).IsEqualTo((0, confirmed ? 1 : 0));
	}

	[Test]
	public async Task OpeningTheTargetFolderUsesTheDirectoryOfTheTargetAsync(CancellationToken cancellationToken)
	{
		string target = Path.Combine("downloads", "video.mp4");
		FakeTasks tasks = new([Snapshot("a", BackgroundTaskStatus.Completed) with { TargetPath = target }]);
		PlatformStub platform = new();
		using TaskListViewModel viewModel = new(tasks, new DialogHostViewModel(), platform);
		viewModel.Refresh();

		await viewModel.OpenTargetFolderCommand.Execute(viewModel.Tasks[0]).ToTask(cancellationToken);

		await Assert.That(platform.OpenedFolders).IsEquivalentTo(["downloads"]);
	}

	// 每种任务用的资源键，参数是源文件名
	public static IEnumerable<Func<(BackgroundTaskKind Kind, string Expected)>> TitleCases()
	{
		yield return static () => (BackgroundTaskKind.Remux, AppLanguage.Current.TaskRemux.ToString("live.flv"));
		yield return static () => (BackgroundTaskKind.RepairRemux, AppLanguage.Current.TaskRepairRemux.ToString("live.flv"));
		yield return static () => (BackgroundTaskKind.Cut, AppLanguage.Current.TaskCut.ToString("live.flv"));
	}

	[Test]
	[MethodDataSource(nameof(TitleCases))]
	public async Task TitleNamesTheKindAndTheSourceFileAsync(BackgroundTaskKind kind, string expected)
	{
		TaskItemViewModel task = new(Snapshot("live.flv", BackgroundTaskStatus.Queued) with { Kind = kind });

		await Assert.That(task.Title).IsEqualTo(expected);
	}

	// 语言是进程级的；期望文本要在切换之后再取
	[Test]
	[NotInParallel]
	public async Task TitleFollowsALanguageSwitchAsync()
	{
		using AppLanguageScope language = new(English, English);
		FakeTasks tasks = new([Snapshot("live.flv", BackgroundTaskStatus.Running) with { Kind = BackgroundTaskKind.Cut }]);
		using TaskListViewModel viewModel = new(tasks, new DialogHostViewModel(), new PlatformStub());
		viewModel.StartMonitoring();
		string before = viewModel.Tasks.Single().Title;
		string expectedBefore = AppLanguage.Current.TaskCut.ToString("live.flv");

		AppLanguage.SetCurrent(Chinese, Chinese);

		using (Assert.Multiple())
		{
			await Assert.That(before).IsEqualTo(expectedBefore);
			await Assert.That(viewModel.Tasks.Single().Title).IsEqualTo(AppLanguage.Current.TaskCut.ToString("live.flv"));
		}
	}

	// 语言是进程级的；期望文本要在切换之后再取
	[Test]
	[NotInParallel]
	public async Task FailureFollowsALanguageSwitchAsync()
	{
		using AppLanguageScope language = new(English, English);
		FakeTasks tasks = new([Snapshot("live.flv", BackgroundTaskStatus.Failed) with { Failure = new BackgroundTaskFailure.Media(new MediaFailure.NotFlvFile("live.flv")) }]);
		using TaskListViewModel viewModel = new(tasks, new DialogHostViewModel(), new PlatformStub());
		viewModel.StartMonitoring();
		string? before = viewModel.Tasks.Single().Message;
		string expectedBefore = AppLanguage.Current.NotFlvFile.ToString("live.flv");

		AppLanguage.SetCurrent(Chinese, Chinese);

		using (Assert.Multiple())
		{
			await Assert.That(before).IsEqualTo(expectedBefore);
			await Assert.That(viewModel.Tasks.Single().Message).IsEqualTo(AppLanguage.Current.NotFlvFile.ToString("live.flv")).And.IsNotEqualTo(expectedBefore);
		}
	}

	private static BackgroundTaskSnapshot Snapshot(string fileName, BackgroundTaskStatus status)
	{
		return new BackgroundTaskSnapshot(Guid.NewGuid(), BackgroundTaskKind.Remux, fileName, null, null, status, null, null, null);
	}

	private sealed class FakeTasks(IReadOnlyList<BackgroundTaskSnapshot> initial) : IBackgroundTaskAppService
	{
		private IReadOnlyList<BackgroundTaskSnapshot> _tasks = initial;
		private long _version;
		private int _cancelAllCount;

		public long Version => Volatile.Read(ref _version);

		public bool HasActiveTasks { get; init; }

		public int CancelAllCount => Volatile.Read(ref _cancelAllCount);

		public void Set(IReadOnlyList<BackgroundTaskSnapshot> tasks)
		{
			Volatile.Write(ref _tasks, tasks);
			Interlocked.Increment(ref _version);
		}

		public IReadOnlyList<BackgroundTaskSnapshot> GetTasks()
		{
			return Volatile.Read(ref _tasks);
		}

		public void Cancel(Guid id)
		{
		}

		public void CancelAll()
		{
			Interlocked.Increment(ref _cancelAllCount);
		}

		public void RemoveFinished()
		{
		}
	}
}
