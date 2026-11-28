using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.ViewModels.Settings;

namespace BilibiliLiveRecordDownLoader.Application.Tests.ViewModels;

public sealed class ExperimentalSettingsViewModelTest
{
	[Test]
	public async Task RemoveFillerDataIsRestoredFromAndSavedToTheConfigAsync(CancellationToken cancellationToken)
	{
		bool configured = !AppConfig.CreateDefault().RemoveFillerData;
		AppConfig config = AppConfig.CreateDefault() with { RemoveFillerData = configured };
		FakeConfigManager configManager = new(config);
		using ExperimentalSettingsViewModel viewModel = new(new SettingsAppService(configManager));

		viewModel.ApplySettings(config.ToSettingsDto());
		(bool restored, int updates) = (viewModel.RemoveFillerData, configManager.UpdateCount);
		viewModel.RemoveFillerData = !configured;

		await TestWait.UntilAsync(() => configManager.UpdateCount >= 1, "the change is saved", cancellationToken);

		using (Assert.Multiple())
		{
			await Assert.That((restored, updates)).IsEqualTo((configured, 0));
			await Assert.That(configManager.LoadedConfig.RemoveFillerData).IsEqualTo(!configured);
		}
	}
}
