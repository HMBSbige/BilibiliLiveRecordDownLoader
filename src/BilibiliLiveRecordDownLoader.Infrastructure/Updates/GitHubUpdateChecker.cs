using UpdateChecker;
using IUpdateChecker = BilibiliLiveRecordDownLoader.Domain.Updates.IUpdateChecker;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Updates;

internal sealed class GitHubUpdateChecker(IHttpClientFactory httpClientFactory) : IUpdateChecker
{
	public async Task<UpdateCheck> CheckAsync(string currentVersion, bool includePreRelease, CancellationToken cancellationToken)
	{
		HttpClient httpClient = httpClientFactory.CreateClient(HttpClientNames.GitHub);

		GitHubReleasesUpdateChecker checker = new
		(
			new GitHubReleasesUpdateCheckerOptions
			{
				Owner = AppConsts.Author,
				Repo = AppConsts.Repository,
				IsPreRelease = includePreRelease,
				CurrentVersion = currentVersion
			}
		);

		bool hasUpdate = await RequestTimeout.ReportAsync(checker.CheckAsync(httpClient, cancellationToken));

		return new UpdateCheck(hasUpdate, checker.LatestVersion);
	}
}
