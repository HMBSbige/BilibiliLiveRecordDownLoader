using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using System.Globalization;

namespace BilibiliLiveRecordDownLoader.Application.Tests;

// 语言和默认区域性是进程级的：用它的测试要标 [NotInParallel]，否则并行的测试会读到切换后的语言
internal sealed class AppLanguageScope : IDisposable
{
	private readonly CultureInfo _uiCulture = AppLanguage.UICulture;
	private readonly CultureInfo _formatCulture = AppLanguage.FormatCulture;
	private readonly CultureInfo? _defaultUICulture = CultureInfo.DefaultThreadCurrentUICulture;
	private readonly CultureInfo? _defaultCulture = CultureInfo.DefaultThreadCurrentCulture;
	private readonly CultureInfo _currentUICulture = CultureInfo.CurrentUICulture;
	private readonly CultureInfo _currentCulture = CultureInfo.CurrentCulture;

	public AppLanguageScope(CultureInfo uiCulture, CultureInfo formatCulture)
	{
		AppLanguage.SetCurrent(uiCulture, formatCulture);
	}

	public void Dispose()
	{
		AppLanguage.SetCurrent(_uiCulture, _formatCulture);
		CultureInfo.DefaultThreadCurrentUICulture = _defaultUICulture;
		CultureInfo.DefaultThreadCurrentCulture = _defaultCulture;
		CultureInfo.CurrentUICulture = _currentUICulture;
		CultureInfo.CurrentCulture = _currentCulture;
	}
}
