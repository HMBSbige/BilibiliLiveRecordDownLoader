namespace BilibiliLiveRecordDownLoader.Domain.Configuration;

public interface IAppConfigReader
{
	// 当前快照，与 GetAsync 相同，加载之前为 null；给不能等待的同步调用方，以及不能排在保存后面的请求热路径用
	AppConfig? LoadedConfig { get; }

	// 返回当前快照：之后的更新换上新的实例，不改动已经返回的这一份；要读最新值就重新取
	ValueTask<AppConfig> GetAsync(CancellationToken cancellationToken = default);
}
