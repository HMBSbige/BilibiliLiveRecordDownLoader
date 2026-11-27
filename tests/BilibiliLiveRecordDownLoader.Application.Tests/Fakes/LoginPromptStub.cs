using BilibiliLiveRecordDownLoader.ViewModels;

namespace BilibiliLiveRecordDownLoader.Application.Tests.Fakes;

internal sealed class LoginPromptStub(Func<CancellationToken, Task>? show = null) : ILoginPrompt
{
	public Task ShowQrCodeLoginAsync(CancellationToken cancellationToken)
	{
		return show is null ? throw new InvalidOperationException("The test does not expect a login prompt.") : show(cancellationToken);
	}
}
