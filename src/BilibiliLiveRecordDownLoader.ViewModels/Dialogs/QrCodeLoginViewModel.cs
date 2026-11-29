namespace BilibiliLiveRecordDownLoader.ViewModels.Dialogs;

public sealed partial class QrCodeLoginViewModel : DialogViewModel<bool>
{
	private readonly IAccountAppService _accountAppService;

	// 切换语言后按它重新生成 ErrorMessage
	private ILocalizedFailure? _error;

	public QrCodeLoginViewModel(IAccountAppService accountAppService)
	{
		_accountAppService = accountAppService;
		RefreshCommand.DisposeWith(Disposables);
		OnLanguageChanged(() => ErrorMessage = _error?.DisplayText);
	}

	public override string Title => AppLanguage.Current.QrCodeLogin;

	[Reactive]
	public partial string? QrCodeUrl { get; private set; }

	[Reactive]
	public partial bool IsLoadingQrCode { get; private set; }

	[Reactive]
	public partial QrCodeLoginState State { get; private set; }

	[Reactive]
	public partial string? ErrorMessage { get; private set; }

	public override void OnOpened()
	{
		Forget(RunAsync);
	}

	[ReactiveCommand]
	private void Refresh()
	{
		Forget(RunAsync);
	}

	private async Task RunAsync(CancellationToken cancellationToken)
	{
		try
		{
			await LoginAsync(cancellationToken);
		}
		catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			// 借用过期状态的刷新按钮重试
			ShowError(ExceptionFailure.Of(exception));
			State = QrCodeLoginState.Expired;
		}
	}

	private void ShowError(ILocalizedFailure? failure)
	{
		(_error, ErrorMessage) = (failure, failure?.DisplayText);
	}

	private async Task LoginAsync(CancellationToken cancellationToken)
	{
		QrCodeUrl = null;
		ShowError(null);
		State = QrCodeLoginState.WaitingForScan;
		IsLoadingQrCode = true;
		QrCodeLoginTicketDto ticket;

		try
		{
			ticket = await _accountAppService.CreateQrCodeLoginAsync(cancellationToken);
		}
		finally
		{
			IsLoadingQrCode = false;
		}

		QrCodeUrl = ticket.Url;

		await foreach (QrCodeLoginState state in _accountAppService.WatchQrCodeLoginAsync(ticket.Key, cancellationToken))
		{
			State = state;

			switch (state)
			{
				case QrCodeLoginState.Succeeded:
				{
					Close(true);
					return;
				}
				case QrCodeLoginState.Expired:
				{
					return;
				}
			}
		}
	}
}
