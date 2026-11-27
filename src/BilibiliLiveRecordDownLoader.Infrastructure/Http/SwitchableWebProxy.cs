using System.Net;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Http;

// 读的是配置管理器里共享的实例，运行中改了设置不用重建 HttpClient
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
