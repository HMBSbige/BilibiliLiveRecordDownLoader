using Microsoft.Extensions.DependencyInjection;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Fakes;

// 和真实的管理器一样每次更新换上新的快照：拿着旧快照的地方读不到之后的修改，测试才能发现
internal sealed class FakeConfigManager(AppConfig? config = null) : IAppConfigWriter
{
	private readonly Lock _lock = new();
	private volatile AppConfig _config = config ?? AppConfig.CreateDefault();
	private int _updateCount;
	private int _saveCount;
	private Func<ValueTask>? _beforeNextUpdate;

	public int UpdateCount => Volatile.Read(ref _updateCount);

	public int SaveCount => Volatile.Read(ref _saveCount);

	public Exception? SaveFailure { get; set; }

	public bool IsLegacyConfigImported { get; init; }

	public AppConfig LoadedConfig => _config;

	public ValueTask<AppConfig> GetAsync(CancellationToken cancellationToken = default)
	{
		return ValueTask.FromResult(LoadedConfig);
	}

	// 下一次更新先等 wait 完成，测试借此让别的操作插到这次更新前面
	public void HoldNextUpdate(Func<ValueTask> wait)
	{
		Volatile.Write(ref _beforeNextUpdate, wait);
	}

	// 逐个执行：设置服务整体读出再写回，同时执行会丢掉别处的修改
	public async ValueTask UpdateAsync(Func<AppConfig, AppConfig> update, CancellationToken cancellationToken = default)
	{
		if (Interlocked.Exchange(ref _beforeNextUpdate, null) is { } wait)
		{
			await wait();
		}

		lock (_lock)
		{
			_config = update(_config).Normalize();
		}

		Interlocked.Increment(ref _updateCount);
	}

	public async ValueTask UpdateAndSaveAsync(Func<AppConfig, AppConfig> update, CancellationToken cancellationToken = default)
	{
		await UpdateAsync(update, cancellationToken);

		if (SaveFailure is { } failure)
		{
			throw failure;
		}

		Interlocked.Increment(ref _saveCount);
	}
}

internal static class FakeConfigServiceCollectionExtensions
{
	// 读写两个端口要指向同一份配置
	public static IServiceCollection AddFakeConfig(this IServiceCollection services, FakeConfigManager? config = null)
	{
		config ??= new FakeConfigManager();
		return services.AddSingleton<IAppConfigReader>(config).AddSingleton<IAppConfigWriter>(config);
	}
}
