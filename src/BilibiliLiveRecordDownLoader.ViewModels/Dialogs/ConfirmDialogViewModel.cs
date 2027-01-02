namespace BilibiliLiveRecordDownLoader.ViewModels.Dialogs;

public abstract partial class ConfirmDialogViewModel : DialogViewModel<bool>
{
	protected ConfirmDialogViewModel()
	{
		ConfirmCommand.DisposeWith(Disposables);
	}

	public abstract string Message { get; }

	public abstract string ConfirmText { get; }

	protected override void RefreshLanguage()
	{
		base.RefreshLanguage();
		this.RaisePropertyChanged(nameof(Message));
		this.RaisePropertyChanged(nameof(ConfirmText));
	}

	[ReactiveCommand]
	private void Confirm()
	{
		Close(true);
	}
}
