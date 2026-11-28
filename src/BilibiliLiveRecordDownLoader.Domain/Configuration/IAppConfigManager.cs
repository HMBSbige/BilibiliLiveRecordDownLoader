namespace BilibiliLiveRecordDownLoader.Domain.Configuration;

public interface IAppConfigManager
{
	// 加载配置之后才有效
	bool IsLegacyConfigImported { get; }

	// 当前快照，与 GetAsync 相同，加载之前为 null；给不能等待的同步调用方，以及不能排在保存后面的请求热路径用
	AppConfig? LoadedConfig { get; }

	// 返回当前快照：之后的更新换上新的实例，不改动已经返回的这一份；要读最新值就重新取
	ValueTask<AppConfig> GetAsync(CancellationToken cancellationToken = default);

	// update 由当前快照得出新的配置，经 AppConfig.Normalize 之后才换上；各次 update 逐个执行，update 抛出时配置不变
	ValueTask UpdateAsync(Func<AppConfig, AppConfig> update, CancellationToken cancellationToken = default);

	// 同 UpdateAsync，但立即写盘，写不成时抛出，用于确认存下之后才能继续的操作；抛出时修改仍留在内存里
	ValueTask UpdateAndSaveAsync(Func<AppConfig, AppConfig> update, CancellationToken cancellationToken = default);
}
