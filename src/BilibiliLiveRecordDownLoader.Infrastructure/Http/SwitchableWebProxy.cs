using System.Net;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Http;

// 每次都读配置管理器的当前快照，运行中改了设置不用重建 HttpClient
internal sealed class SwitchableWebProxy(IWebProxy systemProxy, IAppConfigManager configManager) : IWebProxy
{
	public ICredentials? Credentials
	{
		get => systemProxy.Credentials;
		set => systemProxy.Credentials = value;
	}

	// 配置加载之前不走代理
	private bool Enabled => configManager.LoadedConfig?.UseSystemProxy is true;

	public Uri? GetProxy(Uri destination)
	{
		return Enabled ? systemProxy.GetProxy(destination) : null;
	}

	public bool IsBypassed(Uri host)
	{
		return !Enabled || systemProxy.IsBypassed(host);
	}
}
