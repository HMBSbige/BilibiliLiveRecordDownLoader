namespace BilibiliLiveRecordDownLoader.Application.Updates;

internal sealed partial class UpdateAppService(IUpdateChecker updateChecker, ILogger<UpdateAppService> logger) : IUpdateAppService
{
	public string CurrentVersion => AppVersion.Current;

	public async Task<UpdateCheckResult> CheckForUpdateAsync(bool includePreRelease, CancellationToken cancellationToken = default)
	{
		UpdateCheck check = await updateChecker.CheckAsync(AppVersion.Current, includePreRelease, cancellationToken);

		return new UpdateCheckResult(check.HasUpdate, check.LatestVersion);
	}

	public async Task<UpdateCheckResult?> TryCheckForUpdateAsync(bool includePreRelease, CancellationToken cancellationToken = default)
	{
		try
		{
			return await CheckForUpdateAsync(includePreRelease, cancellationToken);
		}
		catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
		{
			LogCheckFailed(logger, exception);
			return null;
		}
	}

	[LoggerMessage(Level = LogLevel.Warning, Message = "Failed to check for updates")]
	private static partial void LogCheckFailed(ILogger logger, Exception exception);
}
