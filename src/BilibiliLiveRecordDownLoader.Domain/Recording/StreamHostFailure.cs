namespace BilibiliLiveRecordDownLoader.Domain.Recording;

public sealed record StreamHostFailure(Exception Exception, StreamHostFailureKind Kind);

public enum StreamHostFailureKind
{
	Other,

	// HTTP 403
	Rejected,

	// HTTP 404
	NotFound
}
