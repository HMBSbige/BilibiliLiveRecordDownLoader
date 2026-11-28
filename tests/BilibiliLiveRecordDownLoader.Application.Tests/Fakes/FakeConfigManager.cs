namespace BilibiliLiveRecordDownLoader.Application.Tests.Fakes;

// 和真实的管理器一样每次更新换上新的快照：拿着旧快照的地方读不到之后的修改，测试才能发现
internal sealed class FakeConfigManager(AppConfig? config = null) : IAppConfigManager
{
	private readonly Lock _lock = new();
	private volatile AppConfig _config = config ?? AppConfig.CreateDefault();
	private int _updateCount;
	private int _saveCount;

	public int UpdateCount => Volatile.Read(ref _updateCount);

	public int SaveCount => Volatile.Read(ref _saveCount);

	public Exception? SaveFailure { get; set; }

	public bool IsLegacyConfigImported { get; init; }

	public AppConfig LoadedConfig => _config;

	public ValueTask<AppConfig> GetAsync(CancellationToken cancellationToken = default)
	{
		return ValueTask.FromResult(LoadedConfig);
	}

	// 逐个执行：设置服务整体读出再写回，同时执行会丢掉别处的修改
	public ValueTask UpdateAsync(Func<AppConfig, AppConfig> update, CancellationToken cancellationToken = default)
	{
		lock (_lock)
		{
			_config = update(_config).Normalize();
		}

		Interlocked.Increment(ref _updateCount);
		return ValueTask.CompletedTask;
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
