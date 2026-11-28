namespace BilibiliLiveRecordDownLoader.Application.Settings;

internal static class SettingsMapper
{
	extension(AppConfig config)
	{
		public AppSettingsDto ToSettingsDto()
		{
			return new AppSettingsDto
			{
				Language = config.Language,
				Theme = config.Theme,
				AutoCheckUpdate = config.AutoCheckUpdate,
				IncludePreRelease = config.IncludePreRelease,
				WindowWidth = config.WindowWidth,
				WindowHeight = config.WindowHeight,
				RoomSortOrder = config.RoomSortOrder,
				RecordDirectory = config.RecordDirectory,
				FFmpegPath = config.FFmpegPath,
				UserAgent = config.UserAgent,
				AutoRenewCookie = config.AutoRenewCookie,
				UseSystemProxy = config.UseSystemProxy,
				CodecPriority = config.CodecPriority,
				FormatPriority = config.FormatPriority,
				StreamHostSelection = config.StreamHostSelection,
				ConvertToMp4 = config.ConvertToMp4,
				DeleteAfterConvert = config.DeleteAfterConvert,
				SplitMode = config.SplitMode,
				SplitDuration = config.SplitDuration,
				SplitSizeMebibytes = config.SplitSizeMebibytes,
				SplitOnTitleChange = config.SplitOnTitleChange,
				IncludeTitleInFileName = config.IncludeTitleInFileName,
				NotifyOnRecordingError = config.NotifyOnRecordingError,
				NotifyOnTitleChange = config.NotifyOnTitleChange,
				RemoveFillerData = config.RemoveFillerData,
				RecordSuperChats = config.RecordSuperChats,
				GiftMode = config.GiftMode,
				RecordGuards = config.RecordGuards,
				DanmakuOffset = config.DanmakuOffset,
				GenerateDanmakuSubtitle = config.GenerateDanmakuSubtitle,
				ShowPaidMessagesInSubtitle = config.ShowPaidMessagesInSubtitle,
				SaveRawDanmaku = config.SaveRawDanmaku,
				WriteChaptersOnConvert = config.WriteChaptersOnConvert
			};
		}

		// 编译器只检查 ToSettingsDto 有没有漏掉属性，这个方向由往返测试检查
		public AppConfig With(AppSettingsDto settings)
		{
			return config with
			{
				Language = settings.Language,
				Theme = settings.Theme,
				AutoCheckUpdate = settings.AutoCheckUpdate,
				IncludePreRelease = settings.IncludePreRelease,
				WindowWidth = settings.WindowWidth,
				WindowHeight = settings.WindowHeight,
				RoomSortOrder = settings.RoomSortOrder,
				RecordDirectory = settings.RecordDirectory,
				FFmpegPath = settings.FFmpegPath,
				UserAgent = settings.UserAgent,
				AutoRenewCookie = settings.AutoRenewCookie,
				UseSystemProxy = settings.UseSystemProxy,
				CodecPriority = settings.CodecPriority,
				FormatPriority = settings.FormatPriority,
				StreamHostSelection = settings.StreamHostSelection,
				ConvertToMp4 = settings.ConvertToMp4,
				DeleteAfterConvert = settings.DeleteAfterConvert,
				SplitMode = settings.SplitMode,
				SplitDuration = settings.SplitDuration,
				SplitSizeMebibytes = settings.SplitSizeMebibytes,
				SplitOnTitleChange = settings.SplitOnTitleChange,
				IncludeTitleInFileName = settings.IncludeTitleInFileName,
				NotifyOnRecordingError = settings.NotifyOnRecordingError,
				NotifyOnTitleChange = settings.NotifyOnTitleChange,
				RemoveFillerData = settings.RemoveFillerData,
				RecordSuperChats = settings.RecordSuperChats,
				GiftMode = settings.GiftMode,
				RecordGuards = settings.RecordGuards,
				DanmakuOffset = settings.DanmakuOffset,
				GenerateDanmakuSubtitle = settings.GenerateDanmakuSubtitle,
				ShowPaidMessagesInSubtitle = settings.ShowPaidMessagesInSubtitle,
				SaveRawDanmaku = settings.SaveRawDanmaku,
				WriteChaptersOnConvert = settings.WriteChaptersOnConvert
			};
		}
	}
}
