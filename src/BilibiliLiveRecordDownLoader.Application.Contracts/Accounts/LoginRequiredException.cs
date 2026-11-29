using BilibiliLiveRecordDownLoader.Application.Contracts.Common;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Accounts;

public sealed class LoginRequiredException(Exception? innerException = null) : UserFriendlyException(new AccountFailure.LoginRequired(), innerException);
