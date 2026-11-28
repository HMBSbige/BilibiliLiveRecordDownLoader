using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.ViewModels.Settings;
using System.Windows.Input;

namespace BilibiliLiveRecordDownLoader.Application.Tests.ViewModels;

public sealed class RecordingSettingsViewModelTest
{
	[Test]
	public async Task SplitAndFileNameSettingsAreRestoredFromAndSavedToTheConfigAsync(CancellationToken cancellationToken)
	{
		AppConfig config = AppConfig.CreateDefault() with
		{
			SplitMode = RecordingSplitMode.Size,
			SplitDuration = TimeSpan.FromMinutes(30),
			SplitSizeMebibytes = 2000,
			SplitOnTitleChange = true,
			IncludeTitleInFileName = false
		};
		FakeConfigManager configManager = new(config);
		using RecordingSettingsViewModel viewModel = new(new SettingsAppService(configManager));

		viewModel.ApplySettings(config.ToSettingsDto());
		(RecordingSplitMode mode, decimal minutes, decimal mebibytes, bool onTitle, bool titleInName, bool isBySize, bool isByDuration) = (viewModel.SplitMode, viewModel.SplitDurationMinutes, viewModel.SplitSizeMebibytes, viewModel.SplitOnTitleChange, viewModel.IncludeTitleInFileName, viewModel.IsSplitBySize, viewModel.IsSplitByDuration);
		int updates = configManager.UpdateCount;
		viewModel.SplitMode = RecordingSplitMode.Duration;
		viewModel.SplitDurationMinutes = 90;
		viewModel.SplitSizeMebibytes = 512;
		viewModel.SplitOnTitleChange = false;
		viewModel.IncludeTitleInFileName = true;

		await TestWait.UntilAsync(() => configManager.UpdateCount >= 5, "all five changes are saved", cancellationToken);
		AppConfig saved = configManager.LoadedConfig;

		using (Assert.Multiple())
		{
			await Assert.That(mode).IsEqualTo(RecordingSplitMode.Size);
			await Assert.That((minutes, mebibytes, onTitle, titleInName)).IsEqualTo((30m, 2000m, true, false));
			await Assert.That((isBySize, isByDuration)).IsEqualTo((true, false));
			await Assert.That(updates).IsEqualTo(0);
			await Assert.That((viewModel.IsSplitBySize, viewModel.IsSplitByDuration)).IsEqualTo((false, true));
			await Assert.That(saved.SplitMode).IsEqualTo(RecordingSplitMode.Duration);
			await Assert.That(saved.SplitDuration).IsEqualTo(TimeSpan.FromMinutes(90));
			await Assert.That(saved.SplitSizeMebibytes).IsEqualTo(512);
			await Assert.That((saved.SplitOnTitleChange, saved.IncludeTitleInFileName)).IsEqualTo((false, true));
		}
	}

	[Test]
	public async Task NumberBeingTypedIsSavedOnceItStopsChangingAsync(CancellationToken cancellationToken)
	{
		AppConfig config = AppConfig.CreateDefault() with
		{
			SplitMode = RecordingSplitMode.Duration,
			SplitDuration = TimeSpan.FromMinutes(60)
		};
		FakeConfigManager configManager = new(config);
		using RecordingSettingsViewModel viewModel = new(new SettingsAppService(configManager));
		viewModel.ApplySettings(config.ToSettingsDto());

		viewModel.SplitDurationMinutes = 6;
		viewModel.SplitDurationMinutes = 9;
		viewModel.SplitDurationMinutes = 90;
		TimeSpan whileTyping = configManager.LoadedConfig.SplitDuration;

		await TestWait.UntilAsync(() => configManager.UpdateCount >= 1, "the change is saved", cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That(whileTyping).IsEqualTo(TimeSpan.FromMinutes(60));
			await Assert.That(configManager.LoadedConfig.SplitDuration).IsEqualTo(TimeSpan.FromMinutes(90));
			await Assert.That(configManager.UpdateCount).IsEqualTo(1);
		}
	}

	[Test]
	public async Task PriorityIsSavedAsItWasWhenItChangedAsync(CancellationToken cancellationToken)
	{
		AppConfig config = AppConfig.CreateDefault();
		GatedConfigManager configManager = new(config);
		using RecordingSettingsViewModel viewModel = new(new SettingsAppService(configManager));
		viewModel.ApplySettings(config.ToSettingsDto());

		((ICommand)viewModel.CodecPriority.MoveUpCommand).Execute(viewModel.CodecPriority.Items[1]);
		StreamCodec[] changed = [.. viewModel.CodecPriority.Values.OfType<StreamCodec>()];
		await configManager.Entered.Task.WaitAsync(cancellationToken);
		viewModel.CodecPriority.Items.Move(0, viewModel.CodecPriority.Items.Count - 1);
		configManager.Gate.SetResult();
		await configManager.Updated.Task.WaitAsync(cancellationToken);

		await Assert.That(configManager.LoadedConfig.CodecPriority).IsEquivalentTo(changed, CollectionOrdering.Matching);
	}

	private sealed class GatedConfigManager(AppConfig config) : IAppConfigManager
	{
		private volatile AppConfig _config = config;

		public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public TaskCompletionSource Updated { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public bool IsLegacyConfigImported => false;

		public AppConfig LoadedConfig => _config;

		public ValueTask<AppConfig> GetAsync(CancellationToken cancellationToken = default)
		{
			return ValueTask.FromResult(_config);
		}

		public async ValueTask UpdateAsync(Func<AppConfig, AppConfig> update, CancellationToken cancellationToken = default)
		{
			Entered.TrySetResult();
			await Gate.Task.WaitAsync(cancellationToken);
			_config = update(_config);
			Updated.TrySetResult();
		}

		public ValueTask UpdateAndSaveAsync(Func<AppConfig, AppConfig> update, CancellationToken cancellationToken = default)
		{
			return UpdateAsync(update, cancellationToken);
		}
	}
}
