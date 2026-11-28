using BilibiliLiveRecordDownLoader.Infrastructure.Http;
using System.Net;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Application;

public sealed class SwitchableWebProxyTest
{
	private static readonly Uri Destination = new("https://api.live.bilibili.com/");

	[Test]
	public async Task ProxyFollowsTheSettingWhileRunningAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await using AppConfigManager configManager = CreateConfigManager(directory);
		WebProxy systemProxy = new("http://proxy.test:8080/");
		SwitchableWebProxy proxy = new(systemProxy, configManager);
		await configManager.GetAsync(cancellationToken);

		await configManager.UpdateAsync(static config => config with { UseSystemProxy = true }, cancellationToken);
		(Uri? on, bool bypassedWhenOn) = (proxy.GetProxy(Destination), proxy.IsBypassed(Destination));
		await configManager.UpdateAsync(static config => config with { UseSystemProxy = false }, cancellationToken);

		await Assert.That((on, bypassedWhenOn, proxy.GetProxy(Destination), proxy.IsBypassed(Destination))).IsEqualTo((systemProxy.Address, false, null, true));
	}

	[Test]
	public async Task ProxyIsNotUsedBeforeTheConfigIsLoadedAsync(CancellationToken cancellationToken)
	{
		using TestDirectory directory = new();
		await File.WriteAllTextAsync(directory.Combine("config.json"), """{ "UseSystemProxy": true }""", cancellationToken);
		await using AppConfigManager configManager = CreateConfigManager(directory);
		WebProxy systemProxy = new("http://proxy.test:8080/");
		SwitchableWebProxy proxy = new(systemProxy, configManager);

		(Uri? beforeLoad, bool bypassedBeforeLoad) = (proxy.GetProxy(Destination), proxy.IsBypassed(Destination));
		await configManager.GetAsync(cancellationToken);

		await Assert.That((beforeLoad, bypassedBeforeLoad, proxy.GetProxy(Destination), proxy.IsBypassed(Destination))).IsEqualTo((null, true, systemProxy.Address, false));
	}

	private static AppConfigManager CreateConfigManager(TestDirectory directory)
	{
		AppConfigStorageOptions options = new() { FilePath = directory.Combine("config.json"), LegacyFilePath = null, SaveDelay = TimeSpan.Zero };
		return new AppConfigManager(Options.Create(options), TimeProvider.System, NullLogger<AppConfigManager>.Instance);
	}
}
