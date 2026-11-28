namespace BilibiliLiveRecordDownLoader.Application.Contracts.Common;

/// <summary>预期内的失败，<see cref="Exception.Message"/> 是给用户看的本地化文案；界面只把这类异常显示在原地，其余异常当作程序错误交给全局处理</summary>
public class UserFriendlyException(string message, Exception? innerException = null) : Exception(message, innerException);
