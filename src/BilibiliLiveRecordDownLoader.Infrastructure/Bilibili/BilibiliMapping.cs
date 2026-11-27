using System.Net;
using Bili = BilibiliLive.Enums;
using BiliDanmu = BilibiliLive.Danmu;
using BiliModels = BilibiliLive.Models;

namespace BilibiliLiveRecordDownLoader.Infrastructure.Bilibili;

// 按名字逐个对应而不强转：两边的数值相同只是约定，强转在一边新增成员时不会报错
internal static class BilibiliMapping
{
	extension(StreamHostSelection selection)
	{
		public Bili.StreamHostSelection ToBilibili()
		{
			return selection switch
			{
				StreamHostSelection.FirstResponse => Bili.StreamHostSelection.FirstResponse,
				StreamHostSelection.FastestResponse => Bili.StreamHostSelection.FastestResponse,
				StreamHostSelection.Random => Bili.StreamHostSelection.Random
			};
		}
	}

	extension(StreamCandidate candidate)
	{
		public BiliModels.LiveStreamCandidate ToBilibili()
		{
			return candidate switch
			{
				StreamCandidate.Listed listed => new BiliModels.LiveStreamCandidate.Listed(listed.Protocol.ToBilibili(), listed.Format.ToBilibili(), listed.Codec.ToBilibili(), listed.Qn, listed.AcceptQualities, listed.Urls) { StreamName = listed.StreamName },
				StreamCandidate.Variant variant => new BiliModels.LiveStreamCandidate.Variant(variant.Codec.ToBilibili(), variant.Qn, variant.QualityName, variant.Urls) { StreamName = variant.StreamName }
			};
		}
	}

	extension(StreamProtocol protocol)
	{
		public Bili.StreamProtocol ToBilibili()
		{
			return protocol switch
			{
				StreamProtocol.HttpStream => Bili.StreamProtocol.HttpStream,
				StreamProtocol.HttpHls => Bili.StreamProtocol.HttpHls
			};
		}
	}

	extension(StreamFormat format)
	{
		public Bili.StreamFormat ToBilibili()
		{
			return format switch
			{
				StreamFormat.Flv => Bili.StreamFormat.Flv,
				StreamFormat.Ts => Bili.StreamFormat.Ts,
				StreamFormat.Fmp4 => Bili.StreamFormat.Fmp4
			};
		}
	}

	extension(StreamCodec codec)
	{
		public Bili.StreamCodec ToBilibili()
		{
			return codec switch
			{
				StreamCodec.Avc => Bili.StreamCodec.Avc,
				StreamCodec.Hevc => Bili.StreamCodec.Hevc,
				StreamCodec.Av1 => Bili.StreamCodec.Av1
			};
		}
	}

	extension(CookieRefreshInfo info)
	{
		public BiliModels.CookieRefreshInfo ToBilibili()
		{
			return new BiliModels.CookieRefreshInfo(info.IsRefreshNeeded, info.Timestamp);
		}
	}

	extension(Bili.StreamEndReason reason)
	{
		public StreamEndReason ToDomain()
		{
			return reason switch
			{
				Bili.StreamEndReason.EndOfStream => StreamEndReason.EndOfStream,
				Bili.StreamEndReason.Discontinuity => StreamEndReason.Discontinuity
			};
		}
	}

	extension(Bili.LiveStatus status)
	{
		public LiveStatus ToDomain()
		{
			return status switch
			{
				Bili.LiveStatus.Unknown => LiveStatus.Unknown,
				Bili.LiveStatus.Idle => LiveStatus.Idle,
				Bili.LiveStatus.Live => LiveStatus.Live,
				Bili.LiveStatus.Round => LiveStatus.Round
			};
		}
	}

	extension(BiliModels.LiveRoomInfo info)
	{
		public LiveRoomInfo ToDomain()
		{
			return new LiveRoomInfo(info.RoomId, info.ShortId, info.UserId, info.UserName, info.Title, info.LiveStatus.ToDomain())
			{
				AreaName = info.AreaName,
				ParentAreaName = info.ParentAreaName,
				LiveStartTime = info.LiveStartTime,
				LiveId = info.LiveId
			};
		}
	}

	extension(BiliModels.FollowedLiveRoom room)
	{
		public FollowedRoom ToDomain()
		{
			return new FollowedRoom(room.RoomId, room.UserName, room.Title, room.LiveStatus.ToDomain());
		}
	}

	extension(BiliModels.LiveStreamListing listing)
	{
		public StreamListing ToDomain()
		{
			return new StreamListing([.. listing.Candidates.Select(static candidate => candidate.ToDomain())], listing.QualityNames);
		}
	}

	extension(BiliModels.LiveStreamCandidate.Listed candidate)
	{
		public StreamCandidate.Listed ToDomain()
		{
			return new StreamCandidate.Listed(candidate.Protocol.ToDomain(), candidate.Format.ToDomain(), candidate.Codec.ToDomain(), candidate.Qn, candidate.AcceptQualities, candidate.Urls) { StreamName = candidate.StreamName };
		}
	}

	extension(BiliModels.LiveStreamCandidate.Variant candidate)
	{
		public StreamCandidate.Variant ToDomain()
		{
			return new StreamCandidate.Variant(candidate.Codec.ToDomain(), candidate.Qn, candidate.QualityName, candidate.Urls) { StreamName = candidate.StreamName };
		}
	}

	extension(Bili.StreamProtocol protocol)
	{
		public StreamProtocol ToDomain()
		{
			return protocol switch
			{
				Bili.StreamProtocol.HttpStream => StreamProtocol.HttpStream,
				Bili.StreamProtocol.HttpHls => StreamProtocol.HttpHls
			};
		}
	}

	extension(Bili.StreamFormat format)
	{
		public StreamFormat ToDomain()
		{
			return format switch
			{
				Bili.StreamFormat.Flv => StreamFormat.Flv,
				Bili.StreamFormat.Ts => StreamFormat.Ts,
				Bili.StreamFormat.Fmp4 => StreamFormat.Fmp4
			};
		}
	}

	extension(Bili.StreamCodec codec)
	{
		public StreamCodec ToDomain()
		{
			return codec switch
			{
				Bili.StreamCodec.Avc => StreamCodec.Avc,
				Bili.StreamCodec.Hevc => StreamCodec.Hevc,
				Bili.StreamCodec.Av1 => StreamCodec.Av1
			};
		}
	}

	extension(BiliModels.CurrentUser user)
	{
		public LiveAccount ToDomain()
		{
			return new LiveAccount(user.UserId, user.UserName);
		}
	}

	extension(BiliModels.QrCodeLoginTicket ticket)
	{
		public QrCodeLoginTicket ToDomain()
		{
			return new QrCodeLoginTicket(ticket.Url, ticket.Key);
		}
	}

	extension(BiliModels.QrCodeLoginResult result)
	{
		public QrCodeLoginResult ToDomain()
		{
			return result switch
			{
				BiliModels.QrCodeLoginResult.WaitingForScan => new QrCodeLoginResult.WaitingForScan(),
				BiliModels.QrCodeLoginResult.WaitingForConfirm => new QrCodeLoginResult.WaitingForConfirm(),
				BiliModels.QrCodeLoginResult.Expired => new QrCodeLoginResult.Expired(),
				BiliModels.QrCodeLoginResult.Succeeded succeeded => new QrCodeLoginResult.Succeeded(succeeded.Credentials.ToDomain())
			};
		}
	}

	extension(BiliModels.LoginCredentials credentials)
	{
		public LoginCredentials ToDomain()
		{
			return new LoginCredentials(credentials.Cookie, credentials.RefreshToken, credentials.ExpiresAt);
		}
	}

	extension(BiliModels.CookieRefreshInfo info)
	{
		public CookieRefreshInfo ToDomain()
		{
			return new CookieRefreshInfo(info.IsRefreshNeeded, info.Timestamp);
		}
	}

	extension(BiliDanmu.DanmuMessage message)
	{
		public DanmakuMessage ToDomain()
		{
			DanmakuReceiveTime receivedAt = new(message.ReceivedAt.Timestamp, message.ReceivedAt.UtcTime);

			return message switch
			{
				BiliDanmu.DanmuMessage.LiveStarted => new DanmakuMessage.LiveStarted { ReceivedAt = receivedAt },
				BiliDanmu.DanmuMessage.LiveStopped stopped => new DanmakuMessage.LiveStopped(stopped.IsRound) { ReceivedAt = receivedAt },
				BiliDanmu.DanmuMessage.RoomChanged changed => new DanmakuMessage.RoomChanged(changed.Title, changed.AreaName, changed.ParentAreaName) { ReceivedAt = receivedAt },
				BiliDanmu.DanmuMessage.Connected connected => new DanmakuMessage.Connected(connected.UserId) { ReceivedAt = receivedAt },
				BiliDanmu.DanmuMessage.LoginNotice => new DanmakuMessage.LoginNotice { ReceivedAt = receivedAt },
				BiliDanmu.DanmuMessage.Comment comment => new DanmakuMessage.Comment(comment.Sender.ToDomain(), comment.Text, comment.Mode, comment.FontSize, comment.Color, comment.SentAt, comment.UserHash, comment.IsStorm) { ReceivedAt = receivedAt },
				BiliDanmu.DanmuMessage.SuperChat superChat => new DanmakuMessage.SuperChat(superChat.Id, superChat.Sender.ToDomain(), superChat.Message, superChat.Price, superChat.Duration) { ReceivedAt = receivedAt },
				BiliDanmu.DanmuMessage.Gift gift => new DanmakuMessage.Gift(gift.Sender.ToDomain(), gift.GiftName, gift.Count, gift.PaidPrice) { ReceivedAt = receivedAt },
				BiliDanmu.DanmuMessage.SuperChatDeleted deleted => new DanmakuMessage.SuperChatDeleted(deleted.Ids) { ReceivedAt = receivedAt },
				BiliDanmu.DanmuMessage.GuardBought guard => new DanmakuMessage.GuardBought(guard.Sender.ToDomain(), guard.Level.ToDomain(), guard.Count, guard.Price, guard.IsRenewal) { ReceivedAt = receivedAt },
				BiliDanmu.DanmuMessage.Raw raw => new DanmakuMessage.Raw(raw.Command, raw.Json) { ReceivedAt = receivedAt }
			};
		}
	}

	extension(BiliDanmu.DanmuSender sender)
	{
		public DanmakuSender ToDomain()
		{
			return new DanmakuSender(sender.UserId, sender.Name, sender.GuardLevel.ToDomain(), sender.Medal is { } medal ? new DanmakuMedal(medal.Level, medal.Name, medal.Color, medal.IsLit) : null);
		}
	}

	extension(BiliDanmu.GuardLevel level)
	{
		public GuardLevel ToDomain()
		{
			return level switch
			{
				BiliDanmu.GuardLevel.None => GuardLevel.None,
				BiliDanmu.GuardLevel.Governor => GuardLevel.Governor,
				BiliDanmu.GuardLevel.Admiral => GuardLevel.Admiral,
				BiliDanmu.GuardLevel.Captain => GuardLevel.Captain
			};
		}
	}

	extension(Exception exception)
	{
		public StreamHostFailure ToStreamHostFailure()
		{
			StreamHostFailureKind kind = exception switch
			{
				HttpRequestException { StatusCode: HttpStatusCode.Forbidden } => StreamHostFailureKind.Rejected,
				HttpRequestException { StatusCode: HttpStatusCode.NotFound } => StreamHostFailureKind.NotFound,
				_ => StreamHostFailureKind.Other
			};

			return new StreamHostFailure(exception, kind);
		}
	}
}
