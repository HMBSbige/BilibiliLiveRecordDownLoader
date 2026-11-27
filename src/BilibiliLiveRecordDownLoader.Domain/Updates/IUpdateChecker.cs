namespace BilibiliLiveRecordDownLoader.Domain.Updates;

public interface IUpdateChecker
{
	Task<UpdateCheck> CheckAsync(string currentVersion, bool includePreRelease, CancellationToken cancellationToken);
}
