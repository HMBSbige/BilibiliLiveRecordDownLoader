namespace BilibiliLiveRecordDownLoader.Domain.Configuration;

// 改配置的地方大多也要读当前值，所以带上读接口
public interface IAppConfigWriter : IAppConfigReader
{
	// 加载配置之后才有效
	bool IsLegacyConfigImported { get; }

	// update 由当前快照得出新的配置，经 AppConfig.Normalize 之后才换上；各次 update 逐个执行，update 抛出时配置不变
	ValueTask UpdateAsync(Func<AppConfig, AppConfig> update, CancellationToken cancellationToken = default);

	// 同 UpdateAsync，但立即写盘，写不成时抛出，用于确认存下之后才能继续的操作；抛出时修改仍留在内存里
	ValueTask UpdateAndSaveAsync(Func<AppConfig, AppConfig> update, CancellationToken cancellationToken = default);
}
