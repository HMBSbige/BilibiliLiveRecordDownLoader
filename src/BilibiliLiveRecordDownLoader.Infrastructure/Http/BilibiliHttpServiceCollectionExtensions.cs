using BilibiliLive;
using BilibiliLive.Danmu;
using BilibiliLive.Http;
using System.Net;
using System.Net.Http.Headers;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Http;

internal static class BilibiliHttpServiceCollectionExtensions
{
	private static readonly TimeSpan ApiRequestTimeout = TimeSpan.FromSeconds(15);

	public static IServiceCollection AddBilibiliHttpClients(this IServiceCollection services)
	{
		services.TryAddSingleton(static provider => new SwitchableWebProxy(HttpClient.DefaultProxy, provider.GetRequiredService<IAppConfigManager>()));
		services.TryAddSingleton(CreateIdentity);

		// GitHub API 拒绝不带 User-Agent 的请求
		AddClient(services, HttpClientNames.GitHub, ApiRequestTimeout, allowAutoRedirect: true)
			.ConfigureHttpClient(static client => client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(AppConsts.Name, null)));

		// 接口不需要跟随重定向；自动跟随时登录 Cookie 会被带到跳转后的主机
		AddClient(services, HttpClientNames.BilibiliApi, ApiRequestTimeout, allowAutoRedirect: false)
			.AddHttpMessageHandler(static provider => new BilibiliRequestHandler(provider.GetRequiredService<BilibiliIdentity>()));

		// 直播流持续数小时，超时由录制流程按连接和空闲分别控制；CDN 会把请求重定向到其他节点，这条管道不带 Cookie
		AddClient(services, HttpClientNames.BilibiliStream, Timeout.InfiniteTimeSpan, allowAutoRedirect: true)
			.AddHttpMessageHandler(static provider => new BilibiliRequestHandler(provider.GetRequiredService<BilibiliIdentity>()) { IncludeCookie = false });

		services.TryAddSingleton(static provider => new BilibiliApiClient(provider.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientNames.BilibiliApi), provider.GetRequiredService<TimeProvider>()));
		services.TryAddSingleton(static provider => new DanmuClient(provider.GetRequiredService<BilibiliApiClient>(), provider.GetRequiredService<BilibiliIdentity>(), provider.GetRequiredService<ILogger<DanmuClient>>()));

		return services;
	}

	private static IHttpClientBuilder AddClient(IServiceCollection services, string name, TimeSpan timeout, bool allowAutoRedirect)
	{
		return services.AddHttpClient(name, client => client.Timeout = timeout)
			.ConfigurePrimaryHttpMessageHandler(provider => new SocketsHttpHandler
			{
				Proxy = provider.GetRequiredService<SwitchableWebProxy>(),
				UseCookies = false,
				AllowAutoRedirect = allowAutoRedirect,
				AutomaticDecompression = DecompressionMethods.All,
				PooledConnectionLifetime = TimeSpan.FromMinutes(10)
			})
			.SetHandlerLifetime(Timeout.InfiniteTimeSpan);
	}

	private static BilibiliIdentity CreateIdentity(IServiceProvider provider)
	{
		IAppConfigManager configManager = provider.GetRequiredService<IAppConfigManager>();

		// 接口和直播流的每个请求都要取一次，而保存在配置锁里同步写盘；加载之后直接读当前快照，不排在保存后面
		// 快照发布之后不再修改，UA 和 Cookie 总是来自同一份配置
		return new BilibiliIdentity(cancellationToken => configManager.LoadedConfig is { } loaded ? ValueTask.FromResult(CreateOptions(loaded)) : LoadAsync(cancellationToken));

		async ValueTask<BilibiliRequestOptions> LoadAsync(CancellationToken cancellationToken)
		{
			return CreateOptions(await configManager.GetAsync(cancellationToken));
		}
	}

	private static BilibiliRequestOptions CreateOptions(AppConfig config)
	{
		return new BilibiliRequestOptions(config.UserAgent, config.Cookie);
	}
}
