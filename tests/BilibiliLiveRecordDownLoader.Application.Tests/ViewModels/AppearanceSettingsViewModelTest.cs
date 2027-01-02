using BilibiliLiveRecordDownLoader.Application.Tests.Fakes;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using BilibiliLiveRecordDownLoader.ViewModels.Platform;
using BilibiliLiveRecordDownLoader.ViewModels.Settings;
using ReactiveUI.Primitives.Signals;
using System.Collections.Concurrent;
using System.Globalization;

namespace BilibiliLiveRecordDownLoader.Application.Tests.ViewModels;

public sealed class AppearanceSettingsViewModelTest
{
	[Test]
	[Arguments("EN", "en")]
	[Arguments("zh-CN", "")]
	public async Task ConfiguredLanguageIsMatchedIgnoringCaseAsync(string? configured, string expected)
	{
		using SystemStub system = new();
		using AppearanceSettingsViewModel viewModel = new(new SettingsAppService(new FakeConfigManager()), system, system);

		await Assert.That(viewModel.FindLanguage(configured).CultureName).IsEqualTo(expected);
	}

	[Test]
	public async Task ChosenLanguageAlsoFormatsNumbersAndDatesAsync()
	{
		using SystemStub system = new("zh-CN");
		using AppearanceSettingsViewModel viewModel = Create(system, "en");

		await Assert.That(system.Applied).IsEquivalentTo([(CultureInfo.GetCultureInfo("en"), CultureInfo.GetCultureInfo("en"))]);
	}

	[Test]
	public async Task FollowingTheSystemOnlyChangesTheDisplayLanguageAsync()
	{
		using SystemStub system = new("en");
		using AppearanceSettingsViewModel viewModel = Create(system, null);

		await Assert.That(system.Applied).IsEquivalentTo([(CultureInfo.GetCultureInfo("en"), AppLanguage.SystemCulture)]);
	}

	[Test]
	[Arguments("")]
	[Arguments("not a language tag")]
	public async Task SystemLanguageThatIsNotACultureFallsBackToTheSystemCultureAsync(string languageTag)
	{
		using SystemStub system = new(languageTag);
		using AppearanceSettingsViewModel viewModel = Create(system, null);

		await Assert.That(system.Applied).IsEquivalentTo([(AppLanguage.SystemCulture, AppLanguage.SystemCulture)]);
	}

	[Test]
	public async Task ExplicitLanguageIgnoresSystemChangesUntilFollowingResumesAsync()
	{
		using SystemStub system = new("en");
		using AppearanceSettingsViewModel viewModel = Create(system, null);
		CultureInfo english = CultureInfo.GetCultureInfo("en");

		viewModel.SelectedLanguage = viewModel.FindLanguage("en");
		system.ChangeLanguage("zh-CN");
		viewModel.SelectedLanguage = viewModel.FindLanguage(null);

		await Assert.That(system.Applied).IsEquivalentTo([(english, AppLanguage.SystemCulture), (english, english), (CultureInfo.GetCultureInfo("zh-CN"), AppLanguage.SystemCulture)], CollectionOrdering.Matching);
	}

	[Test]
	public async Task SystemLanguageChangeIsAppliedAgainAsync()
	{
		using SystemStub system = new("en");
		using AppearanceSettingsViewModel viewModel = Create(system, null);

		system.ChangeLanguage("zh-CN");

		await Assert.That(system.Applied).IsEquivalentTo([(CultureInfo.GetCultureInfo("en"), AppLanguage.SystemCulture), (CultureInfo.GetCultureInfo("zh-CN"), AppLanguage.SystemCulture)], CollectionOrdering.Matching);
	}

	private static AppearanceSettingsViewModel Create(SystemStub system, string? language)
	{
		AppConfig config = AppConfig.CreateDefault() with { Language = language };
		AppearanceSettingsViewModel viewModel = new(new SettingsAppService(new FakeConfigManager(config)), system, system);
		viewModel.ApplySettings(config.ToSettingsDto());
		return viewModel;
	}

	// 只记录要应用的区域性：测试并行运行，不能改动全局的当前语言
	private sealed class SystemStub(string languageTag = "") : IThemeService, ILanguageService, IDisposable
	{
		private readonly BehaviorSignal<string> _preferredLanguage = new(languageTag);

		public IObservable<string> PreferredLanguage => _preferredLanguage;

		public ConcurrentQueue<(CultureInfo Ui, CultureInfo Format)> Applied { get; } = new();

		public void ChangeLanguage(string tag)
		{
			_preferredLanguage.OnNext(tag);
		}

		public void Apply(AppTheme theme)
		{
		}

		public void Apply(CultureInfo uiCulture, CultureInfo formatCulture)
		{
			Applied.Enqueue((uiCulture, formatCulture));
		}

		public void Dispose()
		{
			_preferredLanguage.Dispose();
		}
	}
}
