using BilibiliLiveRecordDownLoader.Application.Contracts.Common;
using BilibiliLiveRecordDownLoader.Domain.Shared.Localization;
using BilibiliLiveRecordDownLoader.Domain.Shared.Media;

namespace BilibiliLiveRecordDownLoader.Application.Contracts.Media;

/// <summary>消息按 <see cref="Failure"/> 在抛出时生成；界面常驻显示时要按它重新生成，切换语言后才会跟着变</summary>
public sealed class MediaFailureException(MediaFailure failure, Exception? innerException = null) : UserFriendlyException(failure.DisplayText, innerException)
{
	public MediaFailure Failure { get; } = failure;
}
