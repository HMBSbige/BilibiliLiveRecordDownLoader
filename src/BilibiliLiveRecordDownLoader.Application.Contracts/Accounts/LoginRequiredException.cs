using BilibiliLiveRecordDownLoader.Application.Contracts.Common;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Accounts;

public sealed class LoginRequiredException(Exception? innerException = null) : UserFriendlyException(AppLanguage.Current.LoginRequired, innerException);
