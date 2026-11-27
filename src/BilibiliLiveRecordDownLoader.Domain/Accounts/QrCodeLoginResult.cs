namespace BilibiliLiveRecordDownLoader.Domain.Accounts;

public closed record QrCodeLoginResult
{
	public sealed record WaitingForScan : QrCodeLoginResult;

	public sealed record WaitingForConfirm : QrCodeLoginResult;

	public sealed record Expired : QrCodeLoginResult;

	public sealed record Succeeded(LoginCredentials Credentials) : QrCodeLoginResult;
}
