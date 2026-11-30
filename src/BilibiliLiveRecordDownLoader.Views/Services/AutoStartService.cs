using RunAtStartup;
using System.Runtime.Versioning;
using System.Security;

namespace BilibiliLiveRecordDownLoader.Views.Services;

internal sealed partial class AutoStartService(ILogger<AutoStartService> logger) : IAutoStartService
{
	private const string MacLaunchAgentLabel = "io.github.hmbsbige.bilibililiverecorddownloader";

	[SupportedOSPlatformGuard(@"windows")]
	[SupportedOSPlatformGuard(@"linux")]
	[SupportedOSPlatformGuard(@"macos")]
	public bool IsSupported => StartupService.IsSupported && Environment.ProcessPath is not null;

	private static string ExecutablePath => Environment.ProcessPath ?? throw new PlatformNotSupportedException();

	// 启动时就要读，不能让启动失败
	public bool IsEnabled()
	{
		if (!IsSupported)
		{
			return false;
		}

		try
		{
			// 程序换了目录后旧的登记已经失效
			StartupService startup = new(AppConsts.Name, MacLaunchAgentLabel);
			return startup.Check(ExecutablePath, AppStartupOptions.MinimizedArgument) || startup.Check(ExecutablePath, AppStartupOptions.LegacySilentArgument);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
		{
			LogReadFailed(exception);
			return false;
		}
	}

	public void SetEnabled(bool enabled)
	{
		if (!IsSupported)
		{
			throw new PlatformNotSupportedException();
		}

		StartupService startup = new(AppConsts.Name, MacLaunchAgentLabel);

		if (enabled)
		{
			startup.Set(ExecutablePath, AppStartupOptions.MinimizedArgument);
		}
		else
		{
			startup.Delete();
		}
	}

	public void TakeOverExisting()
	{
		if (!IsSupported)
		{
			return;
		}

		try
		{
			if (new StartupService(AppConsts.Name, MacLaunchAgentLabel).Exists() && !IsEnabled())
			{
				SetEnabled(true);
				LogTakenOver();
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
		{
			LogTakeOverFailed(exception);
		}
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read the auto start registration")]
	private partial void LogReadFailed(Exception exception);

	[LoggerMessage(Level = LogLevel.Information, Message = "The existing auto start registration now starts this program")]
	private partial void LogTakenOver();

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to take over the auto start registration")]
	private partial void LogTakeOverFailed(Exception exception);
}
